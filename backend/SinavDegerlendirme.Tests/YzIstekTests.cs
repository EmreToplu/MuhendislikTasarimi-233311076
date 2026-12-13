using System.IO.Compression;
using System.Net;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

/// <summary>
/// [YZ] 13.12.2026: bir iş en fazla 5 istek (anahtarın dakikalık sınırı 5), anahtar başına dakikalık sıra, eşleştirme güveni,
/// şekilli soruların Word'den okunması; [ROLLER] bölüm başkanı başkasının ders sayfasını açamaz.
/// </summary>
public class YzIstekTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly Func<int, HttpResponseMessage> _f;
        public int Count;
        public readonly List<string> Bodies = new();
        public CountingHandler(Func<int, HttpResponseMessage> f) => _f = f;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Bodies.Add(r.Content == null ? "" : await r.Content.ReadAsStringAsync(ct));
            return _f(Interlocked.Increment(ref Count));
        }
    }

    private static GeminiService Svc(CountingHandler h, string models = "m2,m3,m4", string key = "k", int rpm = 0)
        => new(new HttpClient(h), new GeminiOptions { ApiKey = key, Model = "m1", FallbackModels = models, RetryDelaySeconds = 0, RequestsPerMinute = rpm },
            NullLogger<GeminiService>.Instance);

    private static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static readonly JsonObject Schema = new() { ["type"] = "ARRAY" };
    private const string Ok = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[]"}]}}]}""";

    [Fact]
    public void Butce_en_fazla_bes_istek_verir()
    {
        var b = new AiRequestBudget();
        Assert.Equal(5, b.Max);
        Assert.Equal(5, Enumerable.Range(0, 9).Count(_ => b.TryTake()));
        Assert.Equal(0, b.Remaining);
    }

    [Fact]
    public async Task Hicbir_model_yanit_vermezse_bes_istekten_fazlasi_gonderilmez()
    {
        // 4 model × (yeniden deneme) = 8 istek olurdu; bütçe 5'te keser
        var h = new CountingHandler(_ => Json(HttpStatusCode.ServiceUnavailable, """{"error":{"code":503,"message":"overloaded","status":"UNAVAILABLE"}}"""));
        var ex = await Assert.ThrowsAsync<ApiException>(() => Svc(h).GenerateJsonAsync("x", Schema));
        Assert.Equal(5, h.Count);
        Assert.Equal("AI_REQUEST_LIMIT", ex.Code);
        Assert.Contains("en fazla 5", ex.Message);
    }

    [Fact]
    public async Task Ayni_isin_cagrilari_butceyi_paylasir()
    {
        var h = new CountingHandler(_ => Json(HttpStatusCode.OK, Ok));
        var svc = Svc(h);
        var job = new AiRequestBudget();
        for (int i = 0; i < 5; i++) await svc.GenerateJsonAsync("x", Schema, requests: job);
        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.GenerateJsonAsync("x", Schema, requests: job));
        Assert.Equal("AI_REQUEST_LIMIT", ex.Code);
        Assert.Equal(5, h.Count);
    }

    [Fact]
    public async Task Dakikalik_sira_dolunca_bekletir()
    {
        AiRateGate.Reset();
        var win = TimeSpan.FromMilliseconds(400);
        Assert.True(await AiRateGate.ReserveAsync("t1", 2, TimeSpan.FromSeconds(5), window: win));
        Assert.True(await AiRateGate.ReserveAsync("t1", 2, TimeSpan.FromSeconds(5), window: win));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(await AiRateGate.ReserveAsync("t1", 2, TimeSpan.FromSeconds(5), window: win));
        Assert.True(sw.ElapsedMilliseconds >= 300, $"beklemedi: {sw.ElapsedMilliseconds} ms");
        // başka anahtar etkilenmez
        sw.Restart();
        Assert.True(await AiRateGate.ReserveAsync("t2", 2, TimeSpan.FromSeconds(5), window: win));
        Assert.True(sw.ElapsedMilliseconds < 200);
        // bekleme sınırı aşılacaksa yer ayrılmaz
        Assert.True(await AiRateGate.ReserveAsync("t3", 1, TimeSpan.Zero, window: TimeSpan.FromMinutes(1)));
        Assert.False(await AiRateGate.ReserveAsync("t3", 1, TimeSpan.FromMilliseconds(50), window: TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Dakikalik_sinir_429_kisa_beklemede_ayni_model_yeniden_denenir()
    {
        var h = new CountingHandler(n => n == 1
            ? Json(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"Quota exceeded. Please retry in 1s.","status":"RESOURCE_EXHAUSTED"}}""")
            : Json(HttpStatusCode.OK, Ok));
        var res = await Svc(h).GenerateJsonAsync("x", Schema);
        Assert.Equal("m1", res.Model);   // yedek modele geçmedi
        Assert.Equal(2, h.Count);
        Assert.Contains(res.Notes, n => n.Contains("beklenip yeniden denendi"));
    }

    [Fact]
    public async Task Etiketli_ek_gorselin_hemen_onune_yazilir()
    {
        var h = new CountingHandler(_ => Json(HttpStatusCode.OK, Ok));
        await Svc(h).GenerateJsonAsync("istem", Schema, attachments: new[] { new GeminiAttachment("image/png", new byte[] { 1, 2, 3 }, "Şekil 1: master_question_id=7") });
        var body = h.Bodies[0];
        var label = body.IndexOf("master_question_id=7", StringComparison.Ordinal);
        var data = body.IndexOf("inline_data", StringComparison.Ordinal);
        var prompt = body.IndexOf("istem", StringComparison.Ordinal);
        Assert.True(label >= 0 && label < data && data < prompt);
    }

    // ------------------------------------------------------------------ güven

    [Fact]
    public void Guven_okunur_ve_sinirlanir()
    {
        var o = new LearningOutcome { Id = 3, Code = "ÖÇ1" };
        var byCode = new Dictionary<string, LearningOutcome>(StringComparer.OrdinalIgnoreCase) { ["ÖÇ1"] = o };
        int? Conf(string json) => AutoMatchService.ReadItem(JsonNode.Parse(json), byCode).Confidence;
        Assert.Equal(85, Conf("""{"master_question_id":1,"matched_lo_codes":["ÖÇ1"],"rationale":"r","confidence":85}"""));
        Assert.Equal(100, Conf("""{"master_question_id":1,"matched_lo_codes":["ÖÇ1"],"confidence":140}"""));
        Assert.Equal(62, Conf("""{"master_question_id":1,"matched_lo_codes":["ÖÇ1"],"confidence":0.62}"""));
        Assert.Equal(55, Conf("""{"master_question_id":1,"matched_lo_codes":["ÖÇ1"],"confidence":"%55"}"""));
        Assert.Null(Conf("""{"master_question_id":1,"matched_lo_codes":["ÖÇ1"]}"""));
    }

    // ------------------------------------------------------------------ şekilli sorular (Word)

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private static string Img(string rid) =>
        "<w:r><w:drawing><wp:inline><a:graphic><a:graphicData><pic:pic><pic:blipFill>" +
        $"<a:blip r:embed=\"{rid}\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";

    private static byte[] DocxWithImages(params string[] paras)
    {
        var body = new StringBuilder();
        foreach (var p in paras)
        {
            if (p.StartsWith("@img ")) body.Append($"<w:p>{Img(p[5..])}</w:p>");
            else if (p.StartsWith("@math ")) body.Append($"<w:p><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(p[6..p.IndexOf('|')])}</w:t></w:r><m:oMath><m:r><m:t>{SecurityElement.Escape(p[(p.IndexOf('|') + 1)..])}</m:t></m:r></m:oMath></w:p>");
            else body.Append($"<w:p><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(p)}</w:t></w:r></w:p>");
        }
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
                          "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
                          "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
                          "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
                          "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" " +
                          "xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            void AddBytes(string name, byte[] data) { using var s = zip.CreateEntry(name).Open(); s.Write(data); }
            Add("word/document.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document {ns}><w:body>{body}</w:body></w:document>");
            Add("word/_rels/document.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId5\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image1.png\"/>" +
                "<Relationship Id=\"rId6\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image2.emf\"/>" +
                "</Relationships>");
            AddBytes("word/media/image1.png", Png);
            AddBytes("word/media/image2.emf", new byte[] { 1, 0, 0, 0 });
        }
        return ms.ToArray();
    }

    [Fact]
    public void Word_sekilleri_ait_oldugu_soruya_baglanir()
    {
        var docx = DocxWithImages(
            "1. Aşağıdaki devrede akım kaçtır?",
            "@img rId5",
            "A) 1 A", "B) 2 A", "C) 3 A",
            // şıklar bittikten sonra gelen resim sonraki sorunun şeklidir
            "@img rId6",
            "2. Yukarıdaki grafiğe göre hangisi doğrudur?",
            "A) x", "B) y",
            "@math 3. Türevini bulun: |x^2+1",
            "A) 2x", "B) x");
        var b = DocxQuestionParser.Parse(docx, "Vize_A.docx");
        Assert.Equal(3, b.Questions.Count);
        var q1 = b.Questions[0]; var q2 = b.Questions[1]; var q3 = b.Questions[2];
        Assert.Single(q1.Figures);
        Assert.Equal("image/png", q1.Figures[0].MimeType);
        Assert.True(q1.Figures[0].Supported);
        Assert.Single(q2.Figures);
        Assert.False(q2.Figures[0].Supported);   // EMF gönderilemez
        Assert.Empty(q3.Figures);
        Assert.Contains("x^2+1", q3.Stem);       // denklem metni soruya girer
        Assert.Equal(3, q1.Options.Count);
    }

    [Fact]
    public void Sekil_deposu_kitapcik_ve_soru_no_ile_dondurur()
    {
        var store = new QuestionFileStore();
        var b = DocxQuestionParser.Parse(DocxWithImages("1. Şekle göre?", "@img rId5", "A) a", "B) b", "2. Metin sorusu", "A) a", "B) b"), "S_A.docx");
        store.PutFigures(9, "A", b.Questions);
        Assert.Single(store.Figures(9, "A", 1));
        Assert.Empty(store.Figures(9, "A", 2));
        Assert.Empty(store.Figures(9, "B", 1));
        store.Clear(9);
        Assert.Empty(store.Figures(9, "A", 1));
    }

    // ------------------------------------------------------------------ [ROLLER] ders sayfası

    private static Subject Head(int id, int dept) => new(UserRole.DepartmentHead, id, dept, 1);
    private static CourseScope Course(CourseRole? my, int dept) => new(dept, 1, my);

    [Fact]
    public void Bolum_baskani_baskasinin_ders_sayfasini_acamaz_raporunu_gorur()
    {
        var h = Head(5, 10);
        var other = Course(null, 10);
        Assert.True(AccessRules.CanView(h, other));            // gönderilen raporlar
        Assert.False(AccessRules.CanOpenCoursePage(h, other));  // ders sayfası
        Assert.True(AccessRules.CanOpenCoursePage(h, Course(CourseRole.Responsible, 10)));   // kendi dersi
        Assert.True(AccessRules.CanOpenCoursePage(new Subject(UserRole.Dean, 7, null, 1), other));
        Assert.False(AccessRules.CanOpenCoursePage(new Subject(UserRole.Dean, 8, null, 2), other));
    }
}
