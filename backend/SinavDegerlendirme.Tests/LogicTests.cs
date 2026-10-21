using System.Text;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Tests;

public class OpticalParserTests
{
    private static readonly OpticalLayout Layout = new();

    /// <summary>Varsayılan düzende satır üretir: no(9) + tür(1) + isim(30) + kitapçık(1) + cevaplar.</summary>
    private static string Line(string no, string type, string name, string booklet, string answers)
        => no.PadRight(9) + type + name.PadRight(30) + booklet + answers;

    [Fact]
    public void Ornek_satir_dogru_alanlara_ayrilir()
    {
        var line = "211100011FEMRE TOPLU                    AABCDAABBBACBEDABCEDDAEBCDDAACB";
        var p = OpticalParser.ParseLine(line, 1, Layout);

        Assert.Equal("211100011", p.StudentNo);
        Assert.Equal("F", p.ExamTypeCode);
        Assert.Equal("EMRE TOPLU", p.Name);
        Assert.Equal("A", p.Booklet);
        Assert.Equal("ABCDAABBBACBEDABCEDDAEBCDDAACB", p.Answers);
        Assert.Equal(30, p.Answers.Length);
        Assert.False(p.IsAnswerKey);
    }

    [Theory]
    [InlineData("XXXXXXXXXFCEVAPANAHTARIA                AABCDA", "A")]
    [InlineData("XXXXXXXXXFCEVAPANAHTARIB                BDCBAE", "B")]
    public void Cevap_anahtari_satiri_taninir(string line, string booklet)
    {
        var p = OpticalParser.ParseLine(line, 1, Layout);
        Assert.True(p.IsAnswerKey);
        Assert.Equal(booklet, p.Booklet);
    }

    [Fact]
    public void Soru_sayisi_dosyaya_gore_degisir_ve_anahtar_ogrenciden_ayrilir()
    {
        var text = string.Join("\n",
            Line("XXXXXXXXX", "V", "CEVAPANAHTARIA", "A", "ABCDABCDEABCDEABCDEA"), // 20 soru
            Line("211100011", "V", "EMRE TOPLU", "A", "ABCDABCDEABCDEABCDEA"),
            Line("211100012", "V", "AYŞE KAYA", "A", "ABCD    EABCDEABC"),     // boşluklu ve kısa satır
            "");
        var r = OpticalParser.Parse(Encoding.UTF8.GetBytes(text), Layout);

        Assert.Single(r.AnswerKeys);
        Assert.Equal(2, r.Students.Count);
        Assert.Equal(20, r.DetectedQuestionCount);
        Assert.Equal("AYŞE KAYA", r.Students[1].Name);
    }

    [Fact]
    public void Windows1254_kodlamali_dosya_turkce_karakterleri_korur()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var line = Line("211100013", "V", "ŞÜKRÜ ÇİĞDEM", "A", "ABCDE");
        var bytes = Encoding.GetEncoding(1254).GetBytes(line);
        var r = OpticalParser.Parse(bytes, Layout);

        Assert.Contains("1254", r.EncodingName);
        Assert.Equal("ŞÜKRÜ ÇİĞDEM", r.Students[0].Name);
    }

    [Fact]
    public void Sinav_turu_uyusmazsa_aciklayici_uyari_verir()
    {
        var students = new[] { OpticalParser.ParseLine("211100011FEMRE TOPLU                    AAB", 1, Layout) };
        var warning = OpticalParser.CheckExamType(students, ExamType.Vize, Layout);

        Assert.NotNull(warning);
        Assert.Contains("Vize sınavını seçtiniz", warning);
        Assert.Contains("10. sütunda \"F\"", warning);
        Assert.Contains("Final sınavının çıktısı", warning);
        Assert.Null(OpticalParser.CheckExamType(students, ExamType.Final, Layout));
    }

    [Fact]
    public void Farkli_sutun_duzeni_ayardan_okunur()
    {
        var layout = new OpticalLayout { StudentNoStart = 1, StudentNoEnd = 11, ExamTypePos = 12, NameStart = 13, NameEnd = 22, BookletPos = 23, AnswersStart = 24 };
        var p = OpticalParser.ParseLine("12345678901VALI VELI  BABCD", 1, layout);
        Assert.Equal("12345678901", p.StudentNo);
        Assert.Equal("ALI VELI", p.Name);
        Assert.Equal("B", p.Booklet);
        Assert.Equal("ABCD", p.Answers);
    }
}

public class ScoringTests
{
    [Fact]
    public void Dogru_yanlis_bos_sayilir_iptal_ve_coklu_dogru_desteklenir()
    {
        var key = new[] { "A", "B", "AC", "*", "E" };
        var ev = Scoring.Evaluate("AXC E", key); // 1 doğru, 2 geçersiz (yanlış), 3 doğru (çoklu), 4 boş ama iptal → doğru, 5 doğru
        Assert.Equal(4, ev.Correct);
        Assert.Equal(1, ev.Wrong);
        Assert.Equal(0, ev.Blank);
    }

    [Fact]
    public void Sekiz_sika_kadar_desteklenir()
    {
        var ev = Scoring.Evaluate("FGHI", new[] { "F", "G", "A", "A" }); // F, G doğru; H yanlış; I geçersiz → yanlış
        Assert.Equal(2, ev.Correct);
        Assert.Equal(2, ev.Wrong);
    }

    [Fact]
    public void Sik_sayisi_verideki_en_buyuk_siktan_bulunur()
    {
        Assert.Equal(4, Scoring.DetectChoiceCount(new[] { "ABCD  DCBA", "AB" }));   // hiç E yok → A–D
        Assert.Equal(8, Scoring.DetectChoiceCount(new[] { "ABH" }));
        Assert.Equal(0, Scoring.DetectChoiceCount(new[] { "   " }));
        Assert.Equal("ABCD", Scoring.ChoiceLetters(4));
        Assert.Equal("ABCDE", Scoring.ChoiceLetters(0));                        // bilinmiyorsa A–E
    }

    [Fact]
    public void Kisa_cevap_dizisi_bos_sayilir()
    {
        var ev = Scoring.Evaluate("AB", new[] { "A", "B", "C", "D" });
        Assert.Equal(2, ev.Correct);
        Assert.Equal(2, ev.Blank);
    }

    [Fact]
    public void Ham_puan_soru_sayisina_gore_hesaplanir()
    {
        Assert.Equal(75, Scoring.RawScore(30, 100, 40));
        Assert.Equal(60, Scoring.RawScore(12, 100, 20));
    }

    [Fact]
    public void Proje_notu_uzerine_eklenir()
    {
        // 60 + 80 × 30/100 = 84
        Assert.Equal(84, Scoring.FinalScore(60, ProjectMode.AddOnTop, 30, 80, 0));
    }

    [Fact]
    public void Proje_notu_sinava_dahil_edilir()
    {
        // 60 × 70/100 + 80 × 30/100 = 42 + 24 = 66
        Assert.Equal(66, Scoring.FinalScore(60, ProjectMode.Include, 30, 80, 0));
    }

    [Fact]
    public void Birden_fazla_proje_kendi_ayariyla_uygulanir()
    {
        // 60×0,80 + 80×0,20 (dahil) + 90×0,10 (üzerine) + 2 bonus = 48 + 16 + 9 + 2 = 75
        var projects = new[]
        {
            new ProjectInput(ProjectMode.Include, 20, 80),
            new ProjectInput(ProjectMode.AddOnTop, 10, 90),
        };
        Assert.Equal(75, Scoring.FinalScore(60, projects, 2));
    }

    [Fact]
    public void Otomatik_eslestirme_aciklamasi()
    {
        Assert.Equal("1. hane farklı (optikte 3, listede 2); başka benzer numara yok.", StudentMatcher.Explain("211100014", "311100014"));
        Assert.Contains("eksik", StudentMatcher.Explain("211100014", "21110014"));
    }

    [Fact]
    public void Bonus_eklenir_ve_100_ile_sinirlanir()
    {
        Assert.Equal(65, Scoring.FinalScore(60, ProjectMode.None, 0, null, 5));
        Assert.Equal(100, Scoring.FinalScore(98, ProjectMode.None, 0, null, 5));
    }
}

public class StudentMatcherTests
{
    [Fact]
    public void Birebir_ve_tek_hane_farkli_numaralar_eslesir()
    {
        var students = new List<MatchStudent>
        {
            new(1, "211100011", "EMRE TOPLU"),
            new(2, "211100012", "AYŞE KAYA"),
            new(3, "211100099", "MEHMET DEMİR"),
        };
        var records = new List<MatchRecord>
        {
            new(10, "211100011", "EMRE TOPLU"),
            new(11, "311100012", "AYSE KAYA"),   // baştaki hane farklı
            new(12, "123456789", "MEHMET DEMIR"), // numara tamamen farklı ama isim aynı
        };

        var pairs = StudentMatcher.Match(students, records);

        Assert.Contains(pairs, p => p.StudentId == 1 && p.RecordId == 10 && p.Type == MatchStatus.Exact);
        Assert.Contains(pairs, p => p.StudentId == 2 && p.RecordId == 11 && p.Type == MatchStatus.Fuzzy);
        Assert.Contains(pairs, p => p.StudentId == 3 && p.RecordId == 12 && p.Type == MatchStatus.Fuzzy);
    }

    [Fact]
    public void Belirsiz_durumda_otomatik_eslestirme_yapilmaz()
    {
        var students = new List<MatchStudent> { new(1, "211100011", "ALİ"), new(2, "211100012", "VELİ") };
        var records = new List<MatchRecord> { new(10, "211100013", "HASAN") }; // iki öğrenciye de 1 hane uzak
        Assert.Empty(StudentMatcher.Match(students, records));
    }

    [Fact]
    public void Okunamayan_hane_joker_sayilir()
    {
        Assert.Equal(0, StudentMatcher.NumberDistance("211100011", "2111 0011"));
        Assert.Equal(1, StudentMatcher.NumberDistance("211100011", "21110001"));
    }
}

public class GradeAndTermTests
{
    private static List<GradeRange> Selcuk() => new()
    {
        new() { Letter = "AA", Min = 88, Max = 100 },
        new() { Letter = "BA", Min = 80, Max = 87 },
        new() { Letter = "BB", Min = 73, Max = 79 },
        new() { Letter = "CB", Min = 66, Max = 72 },
        new() { Letter = "CC", Min = 60, Max = 65 },
        new() { Letter = "DC", Min = 50, Max = 59 },
        new() { Letter = "FF", Min = 0, Max = 49 },
    };

    [Theory]
    [InlineData(100, "AA")]
    [InlineData(88, "AA")]
    [InlineData(87, "BA")]
    [InlineData(73, "BB")]
    [InlineData(66, "CB")]
    [InlineData(60, "CC")]
    [InlineData(50, "DC")]
    [InlineData(49, "FF")]
    [InlineData(0, "FF")]
    public void Harf_notu_aralik_sinirlarinda_dogru(int score, string letter)
        => Assert.Equal(letter, GradeCalculator.Letter(score, Selcuk()));

    [Fact]
    public void Varsayilan_sema_gecerli_bosluk_ve_cakisma_yakalanir()
    {
        Assert.Null(GradeCalculator.Validate(Selcuk()));

        var gap = Selcuk();
        gap[1].Min = 81; // 80 boşta kalır
        Assert.Contains("boşluk", GradeCalculator.Validate(gap));

        var overlap = Selcuk();
        overlap[1].Max = 90;
        Assert.Contains("çakışıyor", GradeCalculator.Validate(overlap));
    }

    [Fact]
    public void Agirlik_toplami_100_olmali()
    {
        Assert.Null(GradeCalculator.ValidateWeights(40, 60));
        Assert.NotNull(GradeCalculator.ValidateWeights(40, 50));
    }

    [Fact]
    public void Butunleme_esas_alinir_dusuk_olsa_bile()
    {
        var mid = new List<TermExamScore> { new("1", "A", 50, false) };
        var fin = new List<TermExamScore> { new("1", "A", 80, false) };
        var mak = new List<TermExamScore> { new("1", "A", 60, false) };

        var row = TermCalculator.Calculate(mid, fin, mak, 40, 60, MakeupRule.MakeupReplacesFinal, Selcuk()).Single();
        Assert.Equal(56, row.TermScore); // 50×0,4 + 60×0,6 = 56
        Assert.Equal("DC", row.Letter);
        Assert.True(row.UsedMakeup);

        var higher = TermCalculator.Calculate(mid, fin, mak, 40, 60, MakeupRule.HigherOfBoth, Selcuk()).Single();
        Assert.Equal(68, higher.TermScore); // 50×0,4 + 80×0,6 = 68
        Assert.Equal("CB", higher.Letter);
    }

    [Fact]
    public void Final_girilmeden_harf_hesaplanmaz_girmeyen_sifir_sayilir()
    {
        var mid = new List<TermExamScore> { new("1", "A", 70, false), new("2", "B", 90, false) };
        var fin = new List<TermExamScore> { new("2", "B", 0, true) };

        var rows = TermCalculator.Calculate(mid, null, null, 40, 60, MakeupRule.MakeupReplacesFinal, Selcuk());
        Assert.All(rows, r => Assert.Null(r.Letter));

        rows = TermCalculator.Calculate(mid, fin, null, 40, 60, MakeupRule.MakeupReplacesFinal, Selcuk());
        var b = rows.Single(r => r.StudentNo == "2");
        Assert.True(b.FinalAbsent);
        Assert.Equal(36, b.TermScore); // 90×0,4 + 0
    }
}

public class PasswordAndStatsTests
{
    [Fact]
    public void Varsayilan_sifre_kurali()
        => Assert.Equal("ali12345*", PasswordRules.DefaultPassword("ali@selcuk.edu.tr", "12345"));

    [Fact]
    public void Istatistikler_dogru_hesaplanir()
    {
        var s = Statistics.Summarize(new List<double> { 40, 60, 80, 100 });
        Assert.Equal(70, s.Mean);
        Assert.Equal(70, s.Median);
        Assert.Equal(40, s.Min);
        Assert.Equal(100, s.Max);
        Assert.Equal(25.82, s.StdDev);

        var h = Statistics.Histogram(new[] { 0.0, 9.99, 10, 95, 100 });
        Assert.Equal(2, h[0].Count);
        Assert.Equal(1, h[1].Count);
        Assert.Equal(2, h[9].Count);
    }
}
