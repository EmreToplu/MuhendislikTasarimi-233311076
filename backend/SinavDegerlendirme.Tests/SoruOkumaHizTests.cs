using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [YZ] "Sınav ile Otomatik Eşleştir" > Soruları Oku: PDF kitapçıkları eşzamanlı okunur ve okunan sorular bellekte tutulur
// (13.12.2026). Önceden 4 kitapçık sırayla okunuyordu; Gemini yoğunken yeniden denemelerle 5 isteklik hak bitiyordu.
public class SoruOkumaHizTests
{
    private sealed class FakeGemini : HttpMessageHandler
    {
        public int Calls, Active, MaxActive;
        public Func<int, bool> Fail = _ => false;   // çağrı sırasına göre 503
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref Calls);
            var a = Interlocked.Increment(ref Active);
            lock (this) MaxActive = Math.Max(MaxActive, a);
            try
            {
                await Task.Delay(60, ct);
                if (Fail(n))
                    return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
                        { Content = new StringContent("""{"error":{"code":503,"message":"overloaded","status":"UNAVAILABLE"}}""", Encoding.UTF8, "application/json") };
                var qs = new JsonArray(Enumerable.Range(1, 3).Select(i => (JsonNode)new JsonObject
                {
                    ["no"] = i, ["text"] = $"Soru {i} metni", ["options"] = new JsonArray("a", "b", "c", "d"),
                    ["correct"] = null, ["points"] = null, ["unreadable"] = false,
                }).ToArray());
                var env = new JsonObject
                {
                    ["candidates"] = new JsonArray(new JsonObject
                    {
                        ["finishReason"] = "STOP",
                        ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = new JsonObject { ["sorular"] = qs }.ToJsonString() }) },
                    }),
                };
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(env.ToJsonString(), Encoding.UTF8, "application/json") };
            }
            finally { Interlocked.Decrement(ref Active); }
        }
    }

    /// <summary>Metin içeren PDF kitapçık; soruların sırası <paramref name="order"/> ile karışık.</summary>
    private static byte[] TextPdf(params int[] order)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(c => c.Page(p =>
        {
            p.Margin(40);
            p.Content().Column(col =>
            {
                for (int i = 0; i < order.Length; i++)
                {
                    var k = order[i];
                    col.Item().PaddingTop(8).Text($"{i + 1}. Konu {k} ile ilgili hangisi {k * 7} değerine eşittir?");
                    col.Item().Text($"A) {k * 7} B) {k * 7 + 1} C) {k * 7 + 2} D) {k * 7 + 3}");
                }
            });
        })).GeneratePdf();
    }

    private static (AutoMatchService, Exam) Make(FakeGemini h)
    {
        var gemini = new GeminiService(new HttpClient(h),
            new GeminiOptions { ApiKey = "soru-okuma-testi-anahtari", FallbackModels = "", RetryDelaySeconds = 0, RequestsPerMinute = 100 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance);
        var store = new QuestionFileStore();
        var keyAi = new AnswerKeyAiService(null!, gemini, Microsoft.Extensions.Logging.Abstractions.NullLogger<AnswerKeyAiService>.Instance, store);
        var auto = new AutoMatchService(null!, gemini, Microsoft.Extensions.Logging.Abstractions.NullLogger<AutoMatchService>.Instance, keyAi, store);
        var exam = new Exam { Id = 7001, Method = ExamMethod.MultipleChoice, QuestionCount = 3, BookletCount = 4, CompletedStep = 4 };
        foreach (var b in new[] { "A", "B", "C", "D" }) exam.AnswerKeys.Add(new AnswerKey { Booklet = b });
        store.Put(exam.Id, new[] { "A", "B", "C", "D" }.Select(b => new ExamQuestionFile
        {
            ExamId = exam.Id, Booklet = b, FileName = $"Sinav_{b}.pdf", ContentType = "application/pdf",
            Data = Encoding.ASCII.GetBytes($"%PDF-1.4 kitapcik {b}"),
        }), replaceAll: true);
        return (auto, exam);
    }

    [Fact]
    public async Task Dort_PDF_kitapcik_eszamanli_okunur_ikinci_okumada_istek_gitmez()
    {
        var h = new FakeGemini();
        var (auto, exam) = Make(h);

        var res = await auto.ParseStoredAsync(exam);
        Assert.Equal(4, res.Booklets.Count);
        Assert.Equal(4, h.Calls);
        Assert.True(h.MaxActive > 1, $"kitapçıklar sırayla okundu (aynı anda en çok {h.MaxActive})");

        await auto.ParseStoredAsync(exam);   // pencere yeniden açılıp "Soruları Oku" denendi
        Assert.Equal(4, h.Calls);
    }

    [Fact]
    public async Task Metin_iceren_PDF_yapay_zekasiz_okunur_ve_kitapciklar_sistemde_eslesir()
    {
        var h = new FakeGemini();
        var (auto, exam) = Make(h);
        var store = (QuestionFileStore)typeof(AutoMatchService).GetField("_store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(auto)!;
        var orders = new Dictionary<string, int[]> { ["A"] = new[] { 1, 2, 3 }, ["B"] = new[] { 3, 1, 2 }, ["C"] = new[] { 2, 3, 1 } };
        store.Put(exam.Id, orders.Select(kv => new ExamQuestionFile
            { ExamId = exam.Id, Booklet = kv.Key, FileName = $"Sinav_{kv.Key}.pdf", ContentType = "application/pdf", Data = TextPdf(kv.Value) }), replaceAll: false);

        var res = await auto.ParseStoredAsync(exam);

        // A, B, C metinden okunur; yalnızca metni olmayan D (sahte PDF) yapay zekâya gider
        Assert.Equal(1, h.Calls);
        Assert.Equal(4, res.Booklets.Count);
        // B'nin 1. sorusu A'nın 3. sorusudur (aynı metin): eşleştirme sistemde yapılır
        var b = res.Booklets.Single(x => x.Letter == "B");
        Assert.Contains(res.Matched, p => p.OtherKey == b.Key && p.OtherNo == 1 && p.RefNo == 3);
    }

    [Fact]
    public async Task Pencereden_PDF_kitapcik_yuklenebilir_ve_sistemde_okunur()
    {
        var h = new FakeGemini();
        var (auto, exam) = Make(h);
        exam.AnswerKeys.RemoveAll(k => k.Booklet is "C" or "D");
        IFormFile Form(string name, byte[] data) =>
            new Microsoft.AspNetCore.Http.FormFile(new MemoryStream(data), 0, data.Length, "files", name);

        var res = await auto.ParseAsync(exam, new[] { Form("Lineer_Cebir_A.pdf", TextPdf(1, 2, 3)), Form("Lineer_Cebir_B.pdf", TextPdf(2, 3, 1)) });

        Assert.Equal(0, h.Calls);
        Assert.Equal(new[] { "A", "B" }, res.Booklets.Select(b => b.Letter));
        Assert.Contains(res.Matched, p => p.OtherNo == 3 && p.RefNo == 1);
        // Yanlış uzantı hâlâ reddedilir
        var ex = await Assert.ThrowsAsync<ApiException>(() => auto.ParseAsync(exam, new[] { Form("Sinav_A.txt", new byte[] { 1 }) }));
        Assert.Equal("DOCX_WRONG_TYPE", ex.Code);
    }

    [Fact]
    public async Task Okunamayan_kitapcik_yeniden_denemede_yalnizca_kendisi_gonderilir()
    {
        var h = new FakeGemini();
        var (auto, exam) = Make(h);
        // İlk denemede 5 isteğin 2'si (ilk iki çağrı) yoğunluk hatası: 2 kitapçık okunur, 2'si yeniden dener; biri hakkı bulamaz
        h.Fail = n => n <= 3;
        await Assert.ThrowsAsync<ApiException>(() => auto.ParseStoredAsync(exam));
        var first = h.Calls;
        Assert.True(first <= 5, $"5 isteklik sınır aşıldı ({first})");

        h.Fail = _ => false;
        var res = await auto.ParseStoredAsync(exam);
        Assert.Equal(4, res.Booklets.Count);
        // Okunan kitapçıklar yeniden gönderilmez
        Assert.True(h.Calls - first < 4, $"yeniden denemede {h.Calls - first} istek gitti");
    }
}
