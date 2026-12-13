using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using SinavDegerlendirme.Api.Services.Reports;
using UglyToad.PdfPig;
using DocumentFormat.OpenXml.Packaging;
using F = SinavDegerlendirme.Api.Logic.ReportFormat;

namespace SinavDegerlendirme.Tests;

/// <summary>[RAPOR] Sınıf/madde analizi, örnek kâğıtlar, maskeleme, biçimlendirme, PDF/Word çıktı tutarlılığı, soru bankası parmak izi.</summary>
public class RaporTests
{
    // ------------------------------------------------------------ madde analizi (elle hesaplanmış örnek)

    /// <summary>
    /// 20 öğrenci, 5 madde (her biri 1 puan). Madde j, 1..cutoff_j numaralı öğrenciler tarafından doğru yapılmış:
    /// kesimler 18, 14, 10, 6, 2. Öğrenci i'nin toplamı = kesimi i'den büyük/eşit olan madde sayısı:
    /// i=1–2 → 5; 3–6 → 4; 7–10 → 3; 11–14 → 2; 15–18 → 1; 19–20 → 0 (toplam 50 puan, ortalama 2,5; Σt² = 170 → popülasyon varyansı 8,5 − 6,25 = 2,25, s = 1,5).
    /// Üst/alt grup = round(0,27×20) = 5 kişi: üst 1–5, alt (eşitlikte sıra korunur) 16–20.
    /// Madde 1 (kesim 18): p = 18/20 = 0,90; üst p = 5/5 = 1,0; alt p = 3/5 (16,17,18) = 0,6 → D = 0,40;
    ///   r_pbis = (M1 − M0)/s × √(pq) = (50/18 − 0)/1,5 × √(0,9×0,1) = 1,85185 × 0,3 = 0,5556 → 0,56.
    /// Madde 3 (kesim 10): p = 0,50; üst 1,0; alt 0 → D = 1,00; r = (M1 = (10+16+12)/10... = 3,8?) hesap: M1 = (5+5+4×4+3×4)/10 = 3,8; M0 = (2×4+1×4)/10 = 1,2 → (3,8−1,2)/1,5 × 0,5 = 0,8667 → 0,87.
    /// Madde 5 (kesim 2): p = 0,10; üst p = 2/5 = 0,4; alt 0 → D = 0,40; r = (M1 = 5 − M0 = 50−10 = 40/18 = 2,2222)/1,5 × 0,3 ... = (5 − 2,2222)/1,5 × 0,3 = 0,5556 → 0,56.
    /// </summary>
    private static (List<double[]> Scores, double[] Max, bool[] Cancelled) HandExample(bool addCancelled = true)
    {
        int[] cut = { 18, 14, 10, 6, 2 };
        var scores = Enumerable.Range(1, 20).Select(i =>
        {
            var row = cut.Select(c => i <= c ? 1.0 : 0.0).ToList();
            if (addCancelled) row.Add(1.0); // 6. madde iptal: herkese doğru
            return row.ToArray();
        }).ToList();
        var k = addCancelled ? 6 : 5;
        return (scores, Enumerable.Repeat(1.0, k).ToArray(), Enumerable.Range(0, k).Select(i => i == 5).ToArray());
    }

    [Fact]
    public void ItemAnalysis_HandComputedExample()
    {
        var (s, max, can) = HandExample();
        var r = ItemAnalysis.Analyze(s, max, can);

        Assert.Equal(0.90, r[0].P); Assert.Equal(0.40, r[0].D); Assert.Equal(0.56, r[0].RPbis);
        Assert.Equal("Çok kolay", r[0].PLabel); Assert.Equal("Çok iyi", r[0].DLabel);

        Assert.Equal(0.70, r[1].P); Assert.Equal(1.00, r[1].D); Assert.Equal(0.80, r[1].RPbis);
        Assert.Equal("Kolay", r[1].PLabel);

        Assert.Equal(0.50, r[2].P); Assert.Equal(1.00, r[2].D); Assert.Equal(0.87, r[2].RPbis);
        Assert.Equal("Orta", r[2].PLabel);

        Assert.Equal(0.30, r[3].P); Assert.Equal("Zor", r[3].PLabel);
        Assert.Equal(0.10, r[4].P); Assert.Equal(0.40, r[4].D); Assert.Equal(0.56, r[4].RPbis); Assert.Equal("Çok zor", r[4].PLabel);
    }

    [Fact]
    public void ItemAnalysis_CancelledItemExcluded_AndNotCountedInTotals()
    {
        var (s, max, can) = HandExample(addCancelled: true);
        var r = ItemAnalysis.Analyze(s, max, can);
        Assert.True(r[5].Cancelled);
        Assert.Null(r[5].P); Assert.Null(r[5].D); Assert.Null(r[5].RPbis);
        // İptal soru toplamı değiştirmez: iptalsiz örnekle aynı sonuç
        var (s2, max2, can2) = HandExample(addCancelled: false);
        var r2 = ItemAnalysis.Analyze(s2, max2, can2);
        for (int i = 0; i < 5; i++) { Assert.Equal(r2[i].P, r[i].P); Assert.Equal(r2[i].D, r[i].D); Assert.Equal(r2[i].RPbis, r[i].RPbis); }
    }

    [Fact]
    public void ItemAnalysis_FewerThan20Participants_IsInsufficient()
    {
        var (s, max, can) = HandExample(false);
        var r = ItemAnalysis.Analyze(s.Take(19).ToList(), max, can);
        Assert.All(r, x => { Assert.True(x.Insufficient); Assert.Null(x.P); Assert.Null(x.D); Assert.Null(x.RPbis); });
        Assert.All(ItemAnalysis.Analyze(s, max, can), x => Assert.False(x.Insufficient));
    }

    [Theory]
    [InlineData(0.80, "Çok kolay")] [InlineData(0.79, "Kolay")] [InlineData(0.60, "Kolay")] [InlineData(0.59, "Orta")]
    [InlineData(0.40, "Orta")] [InlineData(0.39, "Zor")] [InlineData(0.20, "Zor")] [InlineData(0.19, "Çok zor")]
    public void DifficultyLabels(double p, string label) => Assert.Equal(label, ItemAnalysis.DifficultyLabel(p));

    [Theory]
    [InlineData(0.40, "Çok iyi")] [InlineData(0.39, "İyi")] [InlineData(0.30, "İyi")] [InlineData(0.29, "Düzeltilmeli")]
    [InlineData(0.20, "Düzeltilmeli")] [InlineData(0.19, "Zayıf")] [InlineData(-0.1, "Zayıf")]
    public void DiscriminationLabels(double d, string label) => Assert.Equal(label, ItemAnalysis.DiscriminationLabel(d));

    [Fact]
    public void ItemAnalysis_OpenEnded_PIsMeanOverMax()
    {
        // 20 öğrenci, soru puanı 10; toplam = soru puanı (tek madde) → r = 1, D = (üst ort − alt ort)/10
        var scores = Enumerable.Range(0, 20).Select(i => new[] { (double)(i % 11) }).ToList(); // 0..10,0..8
        var r = ItemAnalysis.Analyze(scores, new[] { 10.0 }, new[] { false })[0];
        double mean = scores.Sum(x => x[0]) / 20; // 91 / 20
        Assert.Equal(0.46, r.P); // 91 / (20 × 10) = 0,455 → 0,46
        Assert.Equal(1.0, r.RPbis);
    }

    // ------------------------------------------------------------ sınıf analizi

    private static List<GradeRange> Ranges() => new()
    {
        new() { Letter = "AA", Min = 88, Max = 100, Coefficient = 4 }, new() { Letter = "BA", Min = 80, Max = 87, Coefficient = 3.5 },
        new() { Letter = "BB", Min = 73, Max = 79, Coefficient = 3 }, new() { Letter = "CB", Min = 66, Max = 72, Coefficient = 2.5 },
        new() { Letter = "CC", Min = 60, Max = 65, Coefficient = 2 }, new() { Letter = "DC", Min = 50, Max = 59, Coefficient = 1.5 },
        new() { Letter = "FF", Min = 0, Max = 49, Coefficient = 0 },
    };

    [Fact]
    public void PassThreshold_IsLowestMinOfPositiveCoefficient()
    {
        Assert.Equal(50, ClassAnalysis.PassThreshold(Ranges()));
        var custom = Ranges(); custom.First(r => r.Letter == "DC").Coefficient = 0; // DC kalır → eşik 60
        Assert.Equal(60, ClassAnalysis.PassThreshold(custom));
        Assert.Null(ClassAnalysis.PassThreshold(new[] { new GradeRange { Letter = "FF", Min = 0, Max = 100, Coefficient = 0 } }));
    }

    [Fact]
    public void ClassAnalysis_ParticipationPassRateAndLetters()
    {
        // 10 giren, 12 kayıtlı: 95, 85, 75, 70, 62, 55, 50, 49.6 (→50 DC), 40, 10
        var scores = new double[] { 95, 85, 75, 70, 62, 55, 50, 49.6, 40, 10 };
        var c = ClassAnalysis.Analyze(scores, 12, Ranges());
        Assert.Equal(12, c.Total); Assert.Equal(10, c.Present); Assert.Equal(2, c.Absent);
        Assert.Equal(83.3, c.ParticipationRate);
        Assert.Equal(8, c.PassCount); Assert.Equal(2, c.FailCount); Assert.Equal(80.0, c.PassRate);
        Assert.Equal(50, c.PassThreshold);
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 3, 2 }, c.Letters.Select(l => l.Count));
        Assert.Equal(new[] { "AA", "BA", "BB", "CB", "CC", "DC", "FF" }, c.Letters.Select(l => l.Letter));
        Assert.True(c.Letters.First(l => l.Letter == "DC").Passing);
        Assert.False(c.Letters.First(l => l.Letter == "FF").Passing);
    }

    [Fact]
    public void ClassAnalysis_NoStudents_DoesNotDivideByZero()
    {
        var c = ClassAnalysis.Analyze(Array.Empty<double>(), 0, Ranges());
        Assert.Equal(0, c.PassRate); Assert.Equal(0, c.ParticipationRate);
    }

    // ------------------------------------------------------------ örnek kâğıtlar

    [Fact]
    public void Exemplars_ClosestToUpperMedianOverallMedianLowerMedian()
    {
        // 20 öğrenci: puanlar 5,10,...,100. Üst %27 = 5 kişi (100..80) medyan 90; genel medyan 52,5; alt 5 kişi (25..5) medyan 15.
        var students = Enumerable.Range(1, 20).Select(i => ($"S{i:00}", i * 5.0)).ToList();
        var ex = ExemplarPicker.Pick(students);
        Assert.Equal("S18", ex.High);  // 90
        Assert.Equal("S10", ex.Mid);   // 50 ve 55 eşit uzaklıkta (52,5) → numarası küçük olan
        Assert.Equal("S03", ex.Low);   // 15
    }

    [Fact]
    public void Exemplars_DistinctStudents_AndSmallClass()
    {
        var one = ExemplarPicker.Pick(new[] { ("A", 50.0) });
        Assert.Equal("A", one.Mid); Assert.Null(one.High); Assert.Null(one.Low);
        var none = ExemplarPicker.Pick(Array.Empty<(string, double)>());
        Assert.Null(none.High);
        var three = ExemplarPicker.Pick(new[] { ("A", 90.0), ("B", 50.0), ("C", 10.0) });
        Assert.Equal(("A", "B", "C"), (three.High, three.Mid, three.Low));
    }

    // ------------------------------------------------------------ öğrenci çıktı başarısı

    [Fact]
    public void StudentOutcomes_SumOfEarnedOverMax_AndMultipleOutcomesPerQuestion()
    {
        var answers = new Dictionary<int, (double, double)> { [1] = (5, 5), [2] = (0, 5), [3] = (2.5, 5), [4] = (5, 5) };
        var map = new[] { (1, "ÖÇ1"), (2, "ÖÇ1"), (3, "ÖÇ2"), (2, "ÖÇ2"), (9, "ÖÇ3") }; // 9. soru yok → ÖÇ3 çıkmaz
        var r = StudentOutcomes.Compute(answers, map);
        Assert.Equal(2, r.Count);
        Assert.Equal(("ÖÇ1", 5.0, 10.0, 50.0), (r[0].Code, r[0].Earned, r[0].Max, r[0].Rate));
        Assert.Equal(("ÖÇ2", 2.5, 10.0, 25.0), (r[1].Code, r[1].Earned, r[1].Max, r[1].Rate));
    }

    [Fact]
    public void StudentOutcomes_WeightHook()
    {
        var answers = new Dictionary<int, (double, double)> { [1] = (5, 5), [2] = (0, 5) };
        var r = StudentOutcomes.Compute(answers, new[] { (1, "ÖÇ1"), (2, "ÖÇ1") }, (_, q) => q == 1 ? 3.0 : 1.0);
        Assert.Equal(75.0, r[0].Rate); // (3×5 + 0) / (3×5 + 1×5)
    }

    // ------------------------------------------------------------ maskeleme

    [Theory]
    [InlineData("211234576", "21*****76")]
    [InlineData("201112233", "20*****33")]
    [InlineData("12345", "12*45")]
    [InlineData("123", "1**")]
    [InlineData("", "")]
    public void MasksStudentNo(string no, string expected) => Assert.Equal(expected, Masking.StudentNo(no));

    [Theory]
    [InlineData("Emre Toplu", "E. T.")]
    [InlineData("EMRE", "E.")]
    [InlineData("ayşe nur  İpek", "A. N. İ.")]
    [InlineData("ışık Öztürk", "I. Ö.")]
    [InlineData("", "")]
    public void MasksName(string name, string expected) => Assert.Equal(expected, Masking.Name(name));

    // ------------------------------------------------------------ biçimlendirme (ekrandaki fmt ile aynı)

    [Fact]
    public void ReportFormat_MatchesFrontendFmt()
    {
        Assert.Equal("72,5", F.Num(72.5));
        Assert.Equal("70", F.Num(70));
        Assert.Equal("12,35", F.Num(12.345)); // 2 hane, yarı yukarı
        Assert.Equal("12,3", F.Num(12.34, 1));
        Assert.Equal("33", F.Num(33.3, 0));
        Assert.Equal("0", F.Num(-0.0001));
        Assert.Equal("—", F.Num(null));
        Assert.Equal("%83,3", F.Percent(83.3));
        Assert.Equal("%80", F.Percent(80.0));
        Assert.Equal("0,40", F.Fixed2(0.4));
        Assert.Equal("1,00", F.Fixed2(1));
    }

    // ------------------------------------------------------------ PDF / Word çıktısı DTO ile aynı

    private static ReportDto SampleReport()
    {
        var exam = new ExamDto(7, 1, "BLM101", "Programlamaya Giriş", "2026-2027", ExamType.Vize, ExamMethod.MultipleChoice, 5, 100, 4, 1,
            Array.Empty<double>(), 0, null, null, null);
        var scores = new double[] { 95, 85, 75, 70, 62, 55, 50, 49.6, 40, 10 };
        var summary = Statistics.Summarize(scores);
        var cls = ClassAnalysis.Analyze(scores, 12, Ranges());
        var qs = new List<QuestionStatDto>
        {
            new(1, "A", 72.5, new() { ["A"] = 29, ["B"] = 5, ["C"] = 3, ["D"] = 2, ["E"] = 0, ["Boş"] = 1, ["Geçersiz"] = 0 }, 25, 18.13),
            new(2, "C", 33.3, new() { ["A"] = 10, ["B"] = 8, ["C"] = 13, ["D"] = 4, ["E"] = 0, ["Boş"] = 5, ["Geçersiz"] = 0 }, 25, 8.33),
        };
        var items = new List<ItemStatDto>
        {
            new(1, 40, 72.5, 20, 7.5, 0.73, 0.45, 0.38, "Kolay", "İyi", "Tamam"),
            new(2, 40, 33.3, 50, 16.7, 0.33, 0.12, 0.05, "Zor", "Zayıf", "Tamam"),
        };
        var booklet = new BookletStatsDto("A", 40, qs, items);
        var outcomes = new List<OutcomeStatDto> { new("ÖÇ1", "Temel kavramlar", new[] { 1 }, 72.5, new() { ["A"] = new[] { 1 } }), new("ÖÇ2", "Uygulama", new[] { 2 }, 33.3, new() { ["A"] = new[] { 2 } }) };
        var students = new List<ReportStudentDto>
        {
            new("211234576", "Emre Toplu", false, "A", 3, 1, 0, 95, new(), new() { new("ÖÇ1", 25, 25, 100), new("ÖÇ2", 12.5, 25, 50) }),
            new("201112233", "Ayşe Nur Yılmaz", false, "A", 1, 3, 0, 10, new(), new() { new("ÖÇ1", 0, 25, 0), new("ÖÇ2", 25, 25, 100) }),
            new("199998877", "Mehmet Kaya", true, null, 0, 0, 0, 0, new()),
        };
        return new ReportDto(exam, summary, 2, Statistics.Histogram(scores), new() { booklet }, outcomes, students, "ABCDE",
            Class: cls, Exemplars: new ExemplarsDto("211234576", null, "201112233"),
            OutcomeExtras: new() { new("ÖÇ1", 1, 25, 40, "Ölçüldü"), new("ÖÇ2", 1, 25, 40, "Ölçüldü") });
    }

    private static ReportHeader Header(string title = "Sınav Raporu") => new(title, "2026-2027", "Güz", "Bilgisayar Mühendisliği",
        "BLM101 — Programlamaya Giriş", "Prof. Dr. Emre Toplu", "Vize", "18.11.2026");

    private static string PdfText(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.GetPages().Select(p => p.Text));
    }

    private static string WordText(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var wd = WordprocessingDocument.Open(ms, false);
        return string.Join("\n", wd.MainDocumentPart!.Document.Body!.Descendants<DocumentFormat.OpenXml.Wordprocessing.Text>().Select(t => t.Text));
    }

    /// <summary>Ekranda gösterilen kritik değerler (DTO'dan, ReportFormat ile) PDF ve Word metninde aynı biçimde geçer.</summary>
    [Fact]
    public void PdfAndWord_ContainSameCriticalValuesAsDto()
    {
        var r = SampleReport();
        var doc = ReportBuilders.Exam(r, Header());
        var pdf = PdfText(PdfReportWriter.Write(doc));
        var word = WordText(WordReportWriter.Write(doc));

        var s = r.Summary;
        var expected = new List<string>
        {
            F.Num(s.Mean), F.Num(s.Median), F.Num(s.StdDev), F.Num(s.Min), F.Num(s.Max),
            F.Percent(r.Class!.PassRate), F.Percent(r.Class.ParticipationRate), $"≥ {r.Class.PassThreshold}",
            "Programlamaya Giriş", "Prof. Dr. Emre Toplu", "2026-2027", "Bilgisayar Mühendisliği", "18.11.2026",
            F.Percent(r.Outcomes[0].SuccessRate), F.Percent(r.Outcomes[1].SuccessRate),
            F.Fixed2(0.73), F.Fixed2(0.45), "Zayıf", "Kolay", "Zor",
        };
        foreach (var e in expected)
        {
            Assert.Contains(e, word);
            Assert.Contains(e, pdf);
        }
        // Türkçe karakterler PDF'te bozulmaz
        Assert.Contains("Öğretim elemanı", pdf);
        Assert.Contains("Güz", pdf);
    }

    [Fact]
    public void StudentsReport_MasksIdentity_InAllFormats_AndShowsOutcomeScores()
    {
        var r = SampleReport();
        var doc = ReportBuilders.Students(r, Header("Öğrenci Performans Raporu"));
        var pdf = PdfText(PdfReportWriter.Write(doc));
        var word = WordText(WordReportWriter.Write(doc));
        foreach (var text in new[] { pdf, word, string.Join("\n", doc.AllText()) })
        {
            Assert.Contains("21*****76", text);
            Assert.Contains("E. T.", text);
            Assert.DoesNotContain("211234576", text);
            Assert.DoesNotContain("Ayşe", text);
            Assert.DoesNotContain("Mehmet", text);
            Assert.DoesNotContain("199998877", text);
            Assert.DoesNotContain("Yılmaz", text);
        }
        // öğrencinin çıktı başarısı DTO'daki ile aynı biçimde
        Assert.Contains(F.Num(50.0, 1), pdf);
        Assert.Contains("ÖÇ1 %", word);
        Assert.Contains("Örnek kâğıtlar", pdf);
    }

    [Fact]
    public void ExcelWriter_ProducesWorkbookWithHeaderAndNumbers()
    {
        var doc = ReportBuilders.Outcomes(SampleReport(), Header("Ders Öğrenme Çıktısı Raporu"));
        var bytes = ExcelTableReportWriter.Write(doc);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var text = string.Join("\n", wb.Worksheet(1).CellsUsed().Select(c => c.GetString()));
        Assert.Contains("Ders Öğrenme Çıktısı Raporu", text);
        Assert.Contains("Prof. Dr. Emre Toplu", text);
        Assert.Contains("ÖÇ1", text);
        Assert.Contains(wb.Worksheet(1).CellsUsed(), c => c.Value.IsNumber && Math.Abs(c.GetDouble() - 72.5) < 1e-9);   // ham veri sayı olarak
    }

    [Fact]
    public void ReportHeader_HasAllRequiredFields()
    {
        var keys = Header().Fields.Select(f => f.Key).ToList();
        foreach (var k in new[] { "Akademik yıl", "Dönem", "Bölüm", "Ders", "Öğretim elemanı", "Sınav türü", "Rapor tarihi" })
            Assert.Contains(k, keys);
    }

    [Fact]
    public void ImprovementReport_ListsActionsAndAiText()
    {
        var actions = new List<ImprovementActionDto>
        {
            new(1, "BLM101", "2025-2026", Semester.Guz, null, null, "ÖÇ2", "Döngüler zayıf", "Ek örnek çözümü", "Prof. Dr. Emre Toplu",
                new DateTime(2026, 1, 20), ImprovementStatus.Applied, "", 33.3, null, 41.5, false),
        };
        var exam = SampleReport() with { Analysis = new ExamAnalysisDto("Genel iyi.", "Konular tekrar edilecek.", DateTime.UtcNow, false, false, "Gemini 3.8 Flash") };
        var doc = ReportBuilders.Improvement(new[] { new ReportBuilders.ImprovementExam("Vize", exam) }, actions, Header("İyileştirme Raporu"), "2026-2027", Semester.Guz);
        var pdf = PdfText(PdfReportWriter.Write(doc));
        Assert.Contains("Döngüler", pdf);
        Assert.Contains("33,3", pdf);
        Assert.Contains("Önceki dönemlerin önlemleri ve etkisi", pdf);
        Assert.Contains("Tespitler", pdf);
        var word = WordText(WordReportWriter.Write(doc));
        Assert.Contains("Konular tekrar edilecek.", word);
        Assert.Contains("İmza", word);
    }

    /// <summary>Kimlikli biçim (yalnız öğretim elemanı) adları ve numaraları açık yazar; hata listesi yalnızca Excel'dedir.</summary>
    [Fact]
    public void StudentsReport_IdentifiedVariant_AndExcelOnlyErrorList()
    {
        var doc = ReportBuilders.Students(SampleReport(), Header("Öğrenci Performans Raporu"), identified: true);
        var pdf = PdfText(PdfReportWriter.Write(doc));
        Assert.Contains("211234576", pdf);
        Assert.DoesNotContain("Hata listesi", pdf);
        Assert.DoesNotContain("Hata listesi", WordText(WordReportWriter.Write(doc)));
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(ExcelTableReportWriter.Write(doc)));
        Assert.Contains("Hata listesi", string.Join("\n", wb.Worksheet(1).CellsUsed().Select(c => c.GetString())));
        Assert.Contains("Yüzdelik dilim", pdf);
    }

    [Fact]
    public void Percentile_CountsLowerAndHalfOfEqual()
    {
        var s = new List<double> { 10, 20, 20, 40 };
        Assert.Equal(12.0, ReportBuilders.Percentile(s, 10), 0);   // (0 + 0,5) / 4
        Assert.Equal(50.0, ReportBuilders.Percentile(s, 20), 0);   // (1 + 1) / 4
    }

    /// <summary>[RAPOR] Sayfa bölme kuralı: küçük tablolar bölünmez; büyük tablolarda sayfa sonunda en az %10 kalmalı.</summary>
    [Fact]
    public void TablePaging_MinLeadRows()
    {
        Assert.Equal(5, TablePaging.MinLeadRows(5));
        Assert.Equal(8, TablePaging.MinLeadRows(8));
        Assert.Equal(12, TablePaging.MinLeadRows(12));   // 15 satıra kadar bölünmez
        Assert.Equal(3, TablePaging.MinLeadRows(16));
        Assert.Equal(4, TablePaging.MinLeadRows(31));
        Assert.Equal(10, TablePaging.MinLeadRows(100));
    }

    [Fact]
    public void ExamReport_HasSummaryFirst_AppendixLast_AndSignature()
    {
        var doc = ReportBuilders.Exam(SampleReport(), Header());
        var titles = doc.Sections.Select(s => s.Title).ToList();
        Assert.Equal("Sınav bilgileri", titles[0]);
        Assert.Equal("Yönetici özeti", titles[1]);
        Assert.StartsWith("Ek-1", titles.First(t => t.StartsWith("Ek")));
        Assert.True(doc.Sections.SkipWhile(s => !s.Appendix).All(s => s.Appendix));
        Assert.NotNull(doc.Signature);
        var pdf = PdfText(PdfReportWriter.Write(doc));
        Assert.True(pdf.IndexOf("İmza", StringComparison.Ordinal) < pdf.IndexOf("Ek-1", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------ sürekli iyileştirme

    [Fact]
    public void TermKey_OrdersTerms()
    {
        Assert.True(ImprovementService.TermKey("2025-2026", Semester.Bahar) < ImprovementService.TermKey("2026-2027", Semester.Guz));
        Assert.True(ImprovementService.TermKey("2026-2027", Semester.Guz) < ImprovementService.TermKey("2026-2027", Semester.Bahar));
    }

    [Fact]
    public void ReportAnalytics_CancelledKeys()
    {
        Assert.True(ReportAnalytics.IsCancelledKey("*"));
        Assert.True(ReportAnalytics.IsCancelledKey("AC"));
        Assert.False(ReportAnalytics.IsCancelledKey("B"));
    }
}
