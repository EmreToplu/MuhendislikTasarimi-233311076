using System.Text;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

// [YZ] Anahtar sırası ve yedek anahtara geçiş; panelde seçilen modelin istekte kullanılması (13.12.2026).
public class AnahtarYedekTests
{
    private const string Ok = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"ok\":true}"}]}}],"modelVersion":"v1"}""";
    private const string KeyInvalid = """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""";
    private const string Quota = """{"error":{"code":429,"message":"Resource has been exhausted (e.g. check quota).","status":"RESOURCE_EXHAUSTED"}}""";

    /// <summary>Anahtara ve modele göre yanıt veren sahte Gemini; her isteğin (anahtar, model) çiftini kaydeder.</summary>
    private sealed class FakeGemini : HttpMessageHandler
    {
        public readonly List<(string Key, string Model)> Calls = new();
        public Func<string, string, (int, string)> Respond = (_, _) => (200, Ok);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var key = r.Headers.GetValues("x-goog-api-key").Single();
            var path = r.RequestUri!.AbsolutePath;
            var model = path[(path.LastIndexOf('/') + 1)..].Replace(":generateContent", "");
            Calls.Add((key, model));
            var (status, body) = Respond(key, model);
            return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)status)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Keys : IAiKeySource
    {
        private readonly AiKeyEntry[] _k;
        public Keys(params AiKeyEntry[] k) => _k = k;
        public Task<IReadOnlyList<AiKeyEntry>> GetKeysAsync() => Task.FromResult<IReadOnlyList<AiKeyEntry>>(_k);
    }

    private sealed class Models : IAiModelSource
    {
        private readonly string[] _m;
        public Models(params string[] m) => _m = m;
        public Task<IReadOnlyList<string>?> GetModelOrderAsync() => Task.FromResult<IReadOnlyList<string>?>(_m);
        public Task<int?> GetRetryDelayAsync() => Task.FromResult<int?>(0);
    }

    private sealed class Support : AiSupport
    {
        public readonly List<(string Model, bool Ok, string? Code, string? Key)> Logs = new();
        public Support() : base(null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AiSupport>.Instance) { }
        public override Task<bool> IsEnabledAsync() => Task.FromResult(true);
        public override Task LogAsync(string feature, string model, string? modelVersion, int promptChars, int responseChars, bool success, string? errorCode,
            long durationMs = 0, string? errorMessage = null, string? apiKey = null)
        {
            Logs.Add((model, success, errorCode, apiKey));
            return Task.CompletedTask;
        }
    }

    private static readonly AiKeyEntry A = new("anahtar-birincil-0000000000AAAA", "Ana anahtar", "AAAA");
    private static readonly AiKeyEntry B = new("anahtar-yedek-111111111111BBBB", "Yedek anahtar", "BBBB");
    private static readonly AiKeyEntry C = new("anahtar-yedek-222222222222CCCC", "İkinci yedek", "CCCC");
    private static readonly JsonObject Schema = new() { ["type"] = "OBJECT" };

    private static (GeminiService, FakeGemini, Support) Make(IAiKeySource keys, params string[] models)
    {
        var h = new FakeGemini();
        var sup = new Support();
        var svc = new GeminiService(new HttpClient(h), new GeminiOptions { ApiKey = "", FallbackModels = "", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance, sup, keys, new Models(models));
        return (svc, h, sup);
    }

    [Fact]
    public async Task Birincil_anahtar_gecersizse_yedek_anahtarla_yanit_alinir()
    {
        var (svc, h, sup) = Make(new Keys(A, B), "gemini-4-hydrogen", "gemini-3.8-flash");
        h.Respond = (key, _) => key == A.Key ? (400, KeyInvalid) : (200, Ok);

        var res = await svc.GenerateJsonAsync("istem", Schema, feature: "genel_degerlendirme");

        Assert.True(res.Json["ok"]!.GetValue<bool>());
        Assert.Equal("Yedek anahtar …BBBB", res.ApiKey);
        // Geçersiz anahtarla diğer model denenmez; doğrudan yedek anahtara geçilir
        Assert.Equal(new[] { (A.Key, "gemini-4-hydrogen"), (B.Key, "gemini-4-hydrogen") }, h.Calls);
        Assert.Contains(res.Notes, n => n.Contains("geçersiz") && n.Contains("Yedek anahtar …BBBB"));
        Assert.Equal("GEMINI_KEY_INVALID", sup.Logs[0].Code);
        Assert.StartsWith("Birincil anahtar", sup.Logs[0].Key);
        Assert.True(sup.Logs[1].Ok);
        Assert.StartsWith("1. yedek anahtar", sup.Logs[1].Key);
    }

    [Fact]
    public async Task Birincil_anahtarin_kotasi_dolunca_butun_modeller_denenir_sonra_yedege_gecilir()
    {
        var (svc, h, _) = Make(new Keys(A, B, C), "gemini-4-hydrogen", "gemini-3.8-flash");
        h.Respond = (key, _) => key == A.Key || key == B.Key ? (429, Quota) : (200, Ok);

        var res = await svc.GenerateJsonAsync("istem", Schema);

        Assert.Equal("İkinci yedek …CCCC", res.ApiKey);
        Assert.Equal(new[]
        {
            (A.Key, "gemini-4-hydrogen"), (A.Key, "gemini-3.8-flash"),
            (B.Key, "gemini-4-hydrogen"), (B.Key, "gemini-3.8-flash"),
            (C.Key, "gemini-4-hydrogen"),
        }, h.Calls);
        Assert.Equal(2, res.Notes.Count(n => n.Contains("kotası dolmuş")));
    }

    [Fact]
    public async Task Model_hatasi_anahtar_degistirmez_butun_anahtarlar_bitince_hata_verilir()
    {
        // Sorun anahtarda değil modelde (sunucu hatası, model yok): anahtar değiştirmek işe yaramaz
        var (svc, h, _) = Make(new Keys(A, B), "gemini-4-hydrogen");
        h.Respond = (_, _) => (404, """{"error":{"code":404,"message":"models/x is not found","status":"NOT_FOUND"}}""");
        await Assert.ThrowsAsync<ApiException>(() => svc.GenerateJsonAsync("istem", Schema));
        Assert.All(h.Calls, c => Assert.Equal(A.Key, c.Key));

        // Bütün anahtarlar geçersiz: son anahtarın hatası döner
        var (svc2, h2, _) = Make(new Keys(A, B), "gemini-4-hydrogen");
        h2.Respond = (_, _) => (400, KeyInvalid);
        var ex = await Assert.ThrowsAsync<ApiException>(() => svc2.GenerateJsonAsync("istem", Schema));
        Assert.Equal("GEMINI_KEY_INVALID", ex.Code);
        Assert.Equal(2, h2.Calls.Count);
    }

    [Fact]
    public async Task Panelde_secilen_model_istek_adresinde_kullanilir_ve_gemini4_ayari_gecerli()
    {
        foreach (var model in new[] { "gemini-4-hydrogen", "gemini-4-neon", "gemini-4-carbon", "gemini-3.5-flash-lite" })
        {
            var h = new FakeGemini();
            string? body = null;
            var handler = new Capture(h, b => body = b);
            var svc = new GeminiService(new HttpClient(handler), new GeminiOptions { ApiKey = "", FallbackModels = "", RetryDelaySeconds = 0 },
                Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance, new Support(), new Keys(A), new Models(model));
            var res = await svc.GenerateJsonAsync("istem", Schema);
            Assert.Equal(model, h.Calls.Single().Model);
            Assert.Equal(model, res.Model);
            // Gemini 3 ve 4: thinkingLevel "low" (Gemini 4 MINIMAL'ı desteklemiyor); temperature gönderilmez
            Assert.Contains("\"thinkingLevel\":\"low\"", body);
            Assert.DoesNotContain("temperature", body);
        }
    }

    [Fact]
    public void Katalog_guncel_gemini_api_modellerini_icerir()
    {
        var ids = SinavDegerlendirme.Api.Logic.GeminiModelCatalog.All.Select(m => m.Id).ToList();
        Assert.Contains("gemini-4-hydrogen", ids);
        Assert.Contains("gemini-4-neon", ids);
        Assert.Contains("gemini-4-carbon", ids);
        Assert.DoesNotContain("gemini-3.7-flash", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    private sealed class Capture : DelegatingHandler
    {
        private readonly Action<string?> _body;
        public Capture(HttpMessageHandler inner, Action<string?> body) : base(inner) => _body = body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            _body(r.Content == null ? null : await r.Content.ReadAsStringAsync(ct));
            return await base.SendAsync(r, ct);
        }
    }
}
