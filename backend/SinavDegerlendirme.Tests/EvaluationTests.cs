using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Tests;

// [YZ] Sınav genel değerlendirmesi: beş bölüm, kaynak, geriye uyum, istem ve sahte Gemini ile kayıt.

public class ExamEvaluationTests
{
    private static readonly EvaluationSections Full = new("Genel iyi.", "S4, S11 zorlandı.", "ÖÇ1 (%80)", "ÖÇ3 ölçülmedi", "Konular tekrar edilecek.");

    [Fact]
    public void Json_gidis_donus()
    {
        var back = ExamEvaluation.Parse(ExamEvaluation.ToJson(Full));
        Assert.Equal(Full, back);
        Assert.Contains("\"genelBasari\"", ExamEvaluation.ToJson(Full));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{bozuk")]
    public void Bozuk_ya_da_bos_json_null_doner(string? json) => Assert.Null(ExamEvaluation.Parse(json));

    [Fact]
    public void Eski_sinavda_AiSummary_ve_AiAction_bolumlere_dolar()
    {
        var s = ExamEvaluation.Read(null, " Eski özet ", "Eski iyileştirme");
        Assert.Equal("Eski özet", s.GenelBasari);
        Assert.Equal("Eski iyileştirme", s.IyilestirmeOnerileri);
        Assert.Equal("", s.ZorlanilanKonular);
        Assert.Equal(Full, ExamEvaluation.Read(ExamEvaluation.ToJson(Full), "x", "y"));
    }

    [Theory]
    [InlineData(null, false, "ai")]
    [InlineData(null, true, "ai_edited")]
    [InlineData("manual", false, "manual")]
    [InlineData("ai_edited", false, "ai_edited")]
    public void Kayitli_kaynak_yoksa_eski_alanlardan_cikarilir(string? src, bool edited, string expected) =>
        Assert.Equal(expected, ExamEvaluation.SourceOf(src, edited, true));

    [Theory]
    [InlineData("ai", false, false, "ai")]          // değiştirilmeden kaydedildi
    [InlineData("ai", false, true, "ai_edited")]    // değiştirildi
    [InlineData("ai_edited", false, false, "ai_edited")]
    [InlineData("manual", false, true, "manual")]
    [InlineData("ai", true, true, "manual")]        // "Kendim yazacağım"
    public void Kaynak_kayitta_hesaplanir(string cur, bool manual, bool changed, string expected) =>
        Assert.Equal(expected, ExamEvaluation.SourceOnSave(cur, manual, changed));

    [Fact]
    public void Dogrulama_bos_ve_uzun_bolumu_reddeder()
    {
        Assert.NotNull(ExamEvaluation.Validate(new EvaluationSections()));
        Assert.NotNull(ExamEvaluation.Validate(new EvaluationSections(GenelBasari: new string('a', 2001))));
        Assert.Null(ExamEvaluation.Validate(new EvaluationSections(ZorlanilanKonular: "x")));
        Assert.Null(ExamEvaluation.Validate(new EvaluationSections(GenelBasari: new string('a', 2000))));
    }

    [Fact]
    public void Excel_satirlari_kisa_baslikli_ve_bos_bolumsuz()
    {
        var lines = ExamEvaluation.ExcelLines(new EvaluationSections("A.", "B.", "", "", "C."));
        Assert.Equal(new[] { "Genel başarı: A.", "Zorlanılan konular: B.", "İyileştirme önerileri: C." }, lines);
    }

    [Fact]
    public void Dto_ve_pdf_bloklari_bes_alt_baslik_icerir()
    {
        var exam = new Exam { AiGeneratedAt = DateTime.UtcNow, EvaluationJson = ExamEvaluation.ToJson(Full), EvaluationSource = "ai_edited", AiSummary = "x" };
        var dto = ReportService.AnalysisOf(exam)!;
        Assert.Equal("ai_edited", dto.Source);
        Assert.True(dto.Edited);
        Assert.Equal(Full, dto.Sections);
        var texts = ReportBuilders.EvaluationBlocks(dto).OfType<ParagraphBlock>().Select(p => p.Text).ToList();
        foreach (var t in new[] { "Genel başarı durumu", "Öğrencilerin zorlandığı konular", "Başarılı olunan öğrenme çıktıları", "Eksik kalan kazanımlar", "İyileştirme önerileri" })
            Assert.Contains(t, texts);
    }

    [Fact]
    public void Eski_sinav_dto_ya_da_bos_ise_null()
    {
        var old = new Exam { AiGeneratedAt = DateTime.UtcNow, AiSummary = "Özet", AiAction = "İyi" };
        var dto = ReportService.AnalysisOf(old)!;
        Assert.Equal("Özet", dto.Sections!.GenelBasari);
        Assert.Equal("ai", dto.Source);
        Assert.Null(ReportService.AnalysisOf(new Exam { AiGeneratedAt = DateTime.UtcNow }));
    }
}

public class ExamEvaluationPromptTests
{
    [Fact]
    public void Istem_hedef_ustu_altı_ve_olculmeyen_ciktilari_ayri_listeler()
    {
        var exam = new Exam { Course = new Course { Code = "BIL101", Name = "Programlama" }, Type = ExamType.Vize };
        var bk = new BookletStatsDto("A", 10, new() { new(1, "A", 30, new() { ["A"] = 3, ["B"] = 7 }, 5, 1.5), new(2, "A", 90, new() { ["A"] = 9, ["B"] = 1 }, 5, 4.5) });
        var outcomes = new List<OutcomeStatDto>
        {
            new("ÖÇ1", "Döngüleri kullanır", new[] { 1 }, 30, new()),
            new("ÖÇ2", "Dizileri tanır", new[] { 2 }, 90, new()),
            new("ÖÇ4", "Kayıt ölçülmedi", Array.Empty<int>(), 0, new(), Status: "NotMeasured"),
        };
        var report = new ReportDto(null!, new(10, 60, 60, 10, 40, 90), 0, new(), new() { bk }, outcomes, new(), "AB",
            Unmeasured: new() { new("ÖÇ5", "Hiç eşleşmemiş") }, OutcomeThreshold: 60);
        var p = ExamAnalysisService.BuildPrompt(exam, report);
        foreach (var k in new[] { "genel_basari", "zorlanilan_konular", "basarili_ciktilar", "eksik_kazanimlar", "iyilestirme_onerileri" }) Assert.Contains(k, p);
        var good = p[p.IndexOf("### HEDEFİ AŞAN", StringComparison.Ordinal)..p.IndexOf("### HEDEFİN ALTINDAKİ", StringComparison.Ordinal)];
        var weak = p[p.IndexOf("### HEDEFİN ALTINDAKİ", StringComparison.Ordinal)..];
        Assert.Contains("ÖÇ2 (%90)", good);
        Assert.DoesNotContain("ÖÇ1", good);
        Assert.Contains("ÖÇ1 (%30, hedefin altında)", weak);
        Assert.Contains("ÖÇ4 (bu sınavda ölçülmedi)", weak);
        Assert.Contains("ÖÇ5 (bu sınavda ölçülmedi)", weak);
        Assert.DoesNotContain("ÖÇ2", weak);
    }
}

public class ExamEvaluationGeminiTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<string, string> _f;
        public List<string> Models = new();
        public FakeHandler(Func<string, string> f) => _f = f;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var model = System.Text.RegularExpressions.Regex.Match(r.RequestUri!.ToString(), @"models/([^:]+):").Groups[1].Value;
            Models.Add(model);
            var body = JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text = _f(model) } } } } } });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private const string Five = """{"genel_basari":"Ortalama 62.","zorlanilan_konular":"S4 (%30) döngüler.","basarili_ciktilar":"ÖÇ2 (%90).","eksik_kazanimlar":"ÖÇ1 (%30).","iyilestirme_onerileri":"Döngüler tekrar edilecek.","oneriler":[]}""";
    private const string NoAction = """{"genel_basari":"Ortalama 62.","zorlanilan_konular":"","basarili_ciktilar":"","eksik_kazanimlar":"","iyilestirme_onerileri":" ","oneriler":[]}""";

    private static (GeminiService, FakeHandler) Make(Func<string, string> f)
    {
        var h = new FakeHandler(f);
        return (new GeminiService(new HttpClient(h), new GeminiOptions { ApiKey = "k", Model = "m1", FallbackModels = "m2", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance), h);
    }

    [Fact]
    public async Task Bes_bolum_sinava_ve_eski_alanlara_kaydedilir()
    {
        var (svc, _) = Make(_ => Five);
        var res = await svc.GenerateJsonAsync("x", new JsonObject { ["type"] = "OBJECT" }, ExamAnalysisService.ValidateShape);
        var exam = new Exam { AiModel = "eski" };
        ExamAnalysisService.ApplySections(exam, ExamAnalysisService.SectionsFrom(res.Json), ExamEvaluation.SourceAi);
        exam.AiModel = res.ModelName;
        exam.AiGeneratedAt = DateTime.UtcNow;
        var s = ExamEvaluation.Parse(exam.EvaluationJson)!;
        Assert.Equal("Ortalama 62.", s.GenelBasari);
        Assert.Equal("S4 (%30) döngüler.", s.ZorlanilanKonular);
        Assert.Equal("ÖÇ2 (%90).", s.BasariliCiktilar);
        Assert.Equal("ÖÇ1 (%30).", s.EksikKazanimlar);
        Assert.Equal("Döngüler tekrar edilecek.", s.IyilestirmeOnerileri);
        Assert.Equal("ai", exam.EvaluationSource);
        Assert.Equal(s.GenelBasari, exam.AiSummary);
        Assert.Equal(s.IyilestirmeOnerileri, exam.AiAction);
        Assert.False(exam.AiEdited);
        Assert.Equal("ai", ReportService.AnalysisOf(exam)!.Source);
    }

    [Fact]
    public async Task Iyilestirme_bos_gelirse_siradaki_modele_gecilir()
    {
        var (svc, h) = Make(m => m == "m1" ? NoAction : Five);
        var res = await svc.GenerateJsonAsync("x", new JsonObject { ["type"] = "OBJECT" }, ExamAnalysisService.ValidateShape);
        Assert.Equal(new[] { "m1", "m2" }, h.Models);
        Assert.Equal("m2", res.Model);
        Assert.Equal("Döngüler tekrar edilecek.", ExamAnalysisService.SectionsFrom(res.Json).IyilestirmeOnerileri);
    }

    [Fact]
    public void Elle_yazilan_metin_manual_olur_ve_model_silinir()
    {
        var exam = new Exam { AiModel = "Gemini" };
        ExamAnalysisService.ApplySections(exam, new EvaluationSections(ZorlanilanKonular: "Kendi notum"), ExamEvaluation.SourceManual);
        Assert.Equal("manual", exam.EvaluationSource);
        Assert.Null(exam.AiModel);
        Assert.True(exam.AiEdited);
        Assert.Equal("", exam.AiSummary);
    }
}
