using System.Text;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

// [YZ] Bir iş birden çok Gemini isteğini aynı anda başlattığında (kitapçık başına bir istek) anahtar ve model kaynakları
// isteğin tek DbContext'ini kullandığı için eşzamanlı okunmamalıdır. Hata: "A second operation was started on this context
// instance before a previous operation completed" (sınav kitapçığından cevap anahtarı ayrıştırma, 13.12.2026).
public class YzEszamanliTests
{
    private const string Ok = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"ok\":true}"}]}}],"modelVersion":"v1"}""";

    /// <summary>DbContext gibi davranır: aynı anda ikinci okuma gelirse hata verir.</summary>
    private sealed class TekBaglanti
    {
        private int _inUse;
        public int Overlaps;
        public async Task<T> Read<T>(T value)
        {
            if (Interlocked.Exchange(ref _inUse, 1) == 1)
            {
                Interlocked.Increment(ref Overlaps);
                throw new InvalidOperationException("A second operation was started on this context instance before a previous operation completed.");
            }
            try { await Task.Delay(30); return value; }
            finally { Volatile.Write(ref _inUse, 0); }
        }
    }

    private sealed class Keys : IAiKeySource
    {
        private readonly TekBaglanti _db;
        public Keys(TekBaglanti db) => _db = db;
        public Task<IReadOnlyList<AiKeyEntry>> GetKeysAsync() =>
            _db.Read<IReadOnlyList<AiKeyEntry>>(new[] { new AiKeyEntry("anahtar-0000000000AAAA", "Ana anahtar", "AAAA") });
    }

    private sealed class Models : IAiModelSource
    {
        private readonly TekBaglanti _db;
        public Models(TekBaglanti db) => _db = db;
        public Task<IReadOnlyList<string>?> GetModelOrderAsync() => _db.Read<IReadOnlyList<string>?>(new[] { "gemini-3.8-flash" });
        public Task<int?> GetRetryDelayAsync() => _db.Read<int?>(0);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(10, ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Ok, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Eszamanli_isteklerde_anahtar_ve_model_okumalari_siraya_girer()
    {
        var db = new TekBaglanti();
        var h = new Handler();
        var svc = new GeminiService(new HttpClient(h), new GeminiOptions { ApiKey = "", FallbackModels = "", RetryDelaySeconds = 0, RequestsPerMinute = 100 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance, null, new Keys(db), new Models(db));
        var requests = new AiRequestBudget();

        // Üç kitapçık aynı anda (AnswerKeyAiService.ExtractMarkedKeyAsync gibi), tek iş bütçesiyle
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            svc.GenerateJsonAsync("istem", new JsonObject { ["type"] = "OBJECT" }, feature: "anahtar_ayristirma", requests: requests)));

        Assert.Equal(0, db.Overlaps);
        Assert.All(results, r => Assert.True(r.Json["ok"]!.GetValue<bool>()));
        Assert.All(results, r => Assert.Equal("Ana anahtar …AAAA", r.ApiKey));
        Assert.Equal(3, h.Calls);
    }
}
