using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

/// <summary>Soru dosyalarının yerelde okunması ve kitapçıklar arası cevap aktarımı (anahtar ayrıştırmada kitapçık tamamlama için).</summary>
public class AnahtarCozmeTests
{
    [Fact]
    public void Satirlardan_sorular_ve_siklar_okunur()
    {
        var lines = new[]
        {
            "BİL101 Vize Sınavı A Kitapçığı",
            "1. Türkiye'nin başkenti neresidir?",
            "A) İstanbul B) Ankara C) İzmir D) Bursa",
            "2. Selçuk Üniversitesi hangi ildedir?",
            "A) Konya",
            "B) Karaman",
            "C) Aksaray",
            "D) Niğde",
            "3. 2 + 2 kaçtır?",
            "A) 3 B) 4 C) 5 D) 6",
        };
        var b = DocxQuestionParser.ParseLines(lines, "Vize_A.pdf", "A");
        Assert.Equal(3, b.Questions.Count);
        Assert.Equal(new[] { 1, 2, 3 }, b.Questions.Select(q => q.No));
        Assert.Equal(4, b.Questions[0].Options.Count);
        Assert.Equal("Ankara", b.Questions[0].Options[1].Trim());
        Assert.Equal("Konya", b.Questions[1].Options[0].Trim());
    }

    [Fact]
    public void Pdf_dosyasindaki_sorular_yapay_zekasiz_okunur()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var pdf = Document.Create(c => c.Page(p =>
        {
            p.Margin(40);
            p.Content().Column(col =>
            {
                col.Item().Text("Vize Sınavı");
                for (int i = 1; i <= 12; i++)
                {
                    col.Item().PaddingTop(8).Text($"{i}. Soru {i}: hangisi {i * 3} sayısına eşittir?");
                    col.Item().Text($"A) {i * 3} B) {i * 3 + 1} C) {i * 3 + 2} D) {i * 3 + 3}");
                }
            });
        })).GeneratePdf();
        var b = DocxQuestionParser.ParseLines(PdfQuestionText.ReadLines(pdf), "Vize_A.pdf", "A");
        Assert.Equal(12, b.Questions.Count);
        Assert.Equal(4, b.Questions[11].Options.Count);
        Assert.Contains("36", b.Questions[11].Stem);
    }

    [Fact]
    public void Diger_kitapcikta_dogru_sik_metninden_bulunur()
    {
        var a = new ParsedQuestion(1, "Başkent?", new() { "İstanbul", "Ankara", "İzmir", "Bursa" });
        var shuffled = new ParsedQuestion(7, "Başkent?", new() { "Bursa", "İzmir", "Ankara", "İstanbul" });
        Assert.Equal("C", AnswerKeyAiService.MapLetter("B", a, shuffled));
        // şıkları okunamayan kitapçıkta aynı harf kullanılır
        Assert.Equal("B", AnswerKeyAiService.MapLetter("B", a, new ParsedQuestion(7, "Başkent?", new())));
        // çok şıklı cevap
        Assert.Equal("CD", AnswerKeyAiService.MapLetter("AB", a, shuffled));
    }

    [Fact]
    public void Kitapciklar_soru_metniyle_eslesir()
    {
        var a = new List<ParsedQuestion>
        {
            new(1, "Türkiye'nin başkenti neresidir?", new() { "İstanbul", "Ankara", "İzmir", "Bursa" }),
            new(2, "Selçuk Üniversitesi hangi ildedir?", new() { "Konya", "Karaman", "Aksaray", "Niğde" }),
            new(3, "Suyun kaynama noktası kaç derecedir?", new() { "90", "100", "110", "120" }),
        };
        var b = new List<ParsedQuestion> { a[2] with { No = 1 }, a[0] with { No = 2 }, a[1] with { No = 3 } };
        var (matched, _) = QuestionMatcher.Match(a, b);
        Assert.Equal(3, matched.Count);
        Assert.Contains(matched, p => p.RefNo == 3 && p.OtherNo == 1);
        Assert.Contains(matched, p => p.RefNo == 1 && p.OtherNo == 2);
    }

    [Fact]
    public void Otomatik_eslestirme_sonucu_saklanir_ve_aynen_okunur()
    {
        var exam = new SinavDegerlendirme.Api.Domain.Exam();
        var item = new SinavDegerlendirme.Api.Dtos.AutoOutcomeItemDto(1, new() { ["A"] = 1, ["B"] = 3 }, new() { "ÖÇ1", "ÖÇ2" }, "gerekçe", new() { 4, 5 });
        var saved = new SinavDegerlendirme.Api.Dtos.SavedAutoMatchDto(
            new SinavDegerlendirme.Api.Dtos.AutoOutcomeResultDto(new() { item }, new(), "Gemini 3.8 Flash", new()),
            new() { ["B"] = new() { [3] = "BA" } }, new DateTime(2026, 12, 9, 14, 0, 0, DateTimeKind.Utc), false);
        ExamService.WriteAutoMatch(exam, saved);
        var back = ExamService.ReadAutoMatch(exam)!;
        Assert.False(back.Applied);
        Assert.Equal(3, back.Result.Items[0].BookletMappings["B"]);
        Assert.Equal(new[] { "ÖÇ1", "ÖÇ2" }, back.Result.Items[0].MatchedLoCodes);
        Assert.Equal("BA", back.OptionMaps!["B"][3]);
        Assert.Contains("\"booklet_mappings\"", exam.AutoMatchResultJson); // arayüzün beklediği alan adları
        exam.AutoMatchResultJson = "bozuk";
        Assert.Null(ExamService.ReadAutoMatch(exam));
    }
}
