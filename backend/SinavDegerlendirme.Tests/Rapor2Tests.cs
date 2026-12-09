using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using SinavDegerlendirme.Api.Services.Reports;
using UglyToad.PdfPig;
using DocumentFormat.OpenXml.Packaging;
using F = SinavDegerlendirme.Api.Logic.ReportFormat;

namespace SinavDegerlendirme.Tests;

/// <summary>[RAPOR2] Dönem raporu, çıktı birleştirme, tanım değişimi, karşılaştırma, bölüm/fakülte toplamları ve PDF/Word tutarlılığı.</summary>
public class Rapor2Tests
{
    private static List<GradeRange> Ranges() => new()
    {
        new() { Letter = "AA", Min = 88, Max = 100, Coefficient = 4 }, new() { Letter = "BB", Min = 73, Max = 87, Coefficient = 3 },
        new() { Letter = "CC", Min = 50, Max = 72, Coefficient = 2 }, new() { Letter = "FF", Min = 0, Max = 49, Coefficient = 0 },
    };

    private static TermRow Row(string no, string name, double? mid, double? fin, int? term, string? letter) =>
        new(no, name, mid, false, fin, false, null, false, false, term, letter);

    // ------------------------------------------------------------ dönem özeti

    [Fact]
    public void Summarize_MatchesScreenRules()
    {
        var rows = new List<TermRow>
        {
            Row("211234576", "Emre Toplu", 90, 95, 93, "AA"),
            Row("201112233", "Ayşe Nur Yılmaz", 70, 75, 73, "BB"),
            Row("199998877", "Mehmet Kaya", 20, 30, 26, "FF"),
            Row("188887766", "Ali Veli", null, null, null, null), // harf notu yok: sayılmaz
        };
        var s = Rapor2Logic.Summarize(rows, Ranges());
        Assert.Equal(4, s.Total); Assert.Equal(3, s.Graded);
        Assert.Equal((93 + 73 + 26) / 3.0, s.Average!.Value, 6);
        Assert.Equal(26, s.Min); Assert.Equal(93, s.Max);
        Assert.Equal(2, s.Passed); Assert.Equal(1, s.Failed);
        Assert.Equal(66.7, s.PassRate); Assert.Equal(33.3, s.FailRate);
        Assert.Null(Rapor2Logic.Summarize(new List<TermRow>(), Ranges()).Average);
    }

    [Fact]
    public void Summarize_CoefficientZeroLetterFails()
    {
        var r = Ranges(); r.First(x => x.Letter == "CC").Coefficient = 0; // CC de kalır
        var s = Rapor2Logic.Summarize(new List<TermRow> { Row("1", "A", 60, 60, 60, "CC"), Row("2", "B", 90, 90, 90, "AA") }, r);
        Assert.Equal(1, s.Passed); Assert.Equal(1, s.Failed); Assert.Equal(50, s.PassRate);
    }

    [Fact]
    public void LetterDistribution_FollowsRangesAndRates()
    {
        var rows = new List<TermRow> { Row("1", "A", 0, 0, 93, "AA"), Row("2", "B", 0, 0, 90, "AA"), Row("3", "C", 0, 0, 20, "FF"), Row("4", "D", 0, 0, 55, "CC") };
        var d = Rapor2Logic.LetterDistribution(rows, Ranges());
        Assert.Equal(new[] { "AA", "BB", "CC", "FF" }, d.Select(x => x.Letter));
        Assert.Equal(2, d[0].Count); Assert.Equal(50, d[0].Rate);
        Assert.Equal(0, d[1].Count);
        Assert.True(d[3].Failing); Assert.False(d[0].Failing);
    }

    // ------------------------------------------------------------ çıktı birleştirme

    private static ExamOutcomeInput In(string code, string desc, int ver, string status, double rate, double pts, int students, int qs = 4)
        => new(code, desc, ver, true, null, status, rate, pts, students, qs);

    [Fact]
    public void CombineOutcomes_IsPointWeighted()
    {
        // Vize: ÖÇ1 20 puan %80; Final: ÖÇ1 60 puan %50 → (20×80 + 60×50) / 80 = 57,5
        var res = Rapor2Logic.CombineOutcomes(new[]
        {
            In("ÖÇ1", "Temel", 1, "Ok", 80, 20, 40), In("ÖÇ1", "Temel", 1, "Ok", 50, 60, 38),
            In("ÖÇ2", "Uygulama", 1, "Ok", 70, 30, 40),
        });
        var o1 = res.Single(x => x.Code == "ÖÇ1");
        Assert.Equal(57.5, o1.Rate); Assert.Equal(2, o1.ExamCount); Assert.Equal(80, o1.TotalPoints); Assert.Equal(40, o1.RelatedStudents);
        Assert.Equal("Ok", o1.Status);
        Assert.Equal(70, res.Single(x => x.Code == "ÖÇ2").Rate);
    }

    [Fact]
    public void CombineOutcomes_NotMeasuredInsufficientAndUnmeasuredExamsSkipped()
    {
        var res = Rapor2Logic.CombineOutcomes(new[]
        {
            In("ÖÇ1", "A", 1, "NotMeasured", 0, 0, 0, 0), In("ÖÇ1", "A", 1, "Ok", 90, 10, 40),   // ölçülmeyen sınav katılmaz
            In("ÖÇ2", "B", 1, "NotMeasured", 0, 0, 0, 0),
            In("ÖÇ3", "C", 1, "InsufficientData", 30, 10, 3),
        });
        Assert.Equal(90, res.Single(x => x.Code == "ÖÇ1").Rate);
        Assert.Equal(1, res.Single(x => x.Code == "ÖÇ1").ExamCount);
        var o2 = res.Single(x => x.Code == "ÖÇ2");
        Assert.Null(o2.Rate); Assert.Equal("NotMeasured", o2.Status);
        Assert.Equal("InsufficientData", res.Single(x => x.Code == "ÖÇ3").Status);
        // eşik altı sayımı yalnızca yeterli veriyle ölçülenleri sayar
        Assert.Equal(0, Rapor2Logic.BelowThreshold(res, 60));
        Assert.Equal(1, Rapor2Logic.BelowThreshold(Rapor2Logic.CombineOutcomes(new[] { In("ÖÇ4", "D", 1, "Ok", 55, 10, 40) }), 60));
        Assert.Equal(60.0, Rapor2Logic.OutcomeAverage(res)); // (90 + 30) / 2
    }

    [Fact]
    public void CombineOutcomes_UsesLatestVersionDefinition()
    {
        var res = Rapor2Logic.CombineOutcomes(new[] { In("ÖÇ1", "Eski tanım", 1, "Ok", 60, 10, 40), In("ÖÇ1", "Yeni tanım", 2, "Ok", 80, 10, 40) });
        Assert.Equal("Yeni tanım", res[0].Description); Assert.Equal(2, res[0].Version); Assert.Equal(70, res[0].Rate);
    }

    [Fact]
    public void CombineOutcomes_DefinitionComesFromMeasuredVersion()
    {
        // Sınav eski sürüme (s1) bağlı; yeni sürüm (s2) etkin ama hiçbir sınavda ölçülmedi → tanım s1
        var res = Rapor2Logic.CombineOutcomes(new[] { In("ÖÇ2", "Eski tanım", 1, "Ok", 60, 10, 40), In("ÖÇ2", "Yeni tanım", 2, "NotMeasured", 0, 0, 0, 0) });
        Assert.Equal("Eski tanım", res[0].Description); Assert.Equal(1, res[0].Version); Assert.Equal(60, res[0].Rate);
    }

    // ------------------------------------------------------------ çıktı tanımı değişimi

    [Fact]
    public void DetectChanges_FlagsDifferentDescriptionsOnly()
    {
        var defs = new[]
        {
            new TermOutcomeDefinition(0, "2024-2025 Güz", "ÖÇ1", 1, "Temel kavramlar", null),
            new TermOutcomeDefinition(1, "2025-2026 Güz", "ÖÇ1", 1, "  temel   KAVRAMLAR ", null),      // yalnızca boşluk/harf farkı: değişim değil
            new TermOutcomeDefinition(0, "2024-2025 Güz", "ÖÇ2", 1, "Algoritma tasarlar", null),
            new TermOutcomeDefinition(1, "2025-2026 Güz", "ÖÇ2", 2, "Algoritma tasarlar ve analiz eder", new DateTime(2025, 9, 1)),
            new TermOutcomeDefinition(2, "2026-2027 Güz", "ÖÇ2", 2, "Algoritma tasarlar ve analiz eder", null),
        };
        var ch = Rapor2Logic.DetectChanges(defs);
        var c = Assert.Single(ch);
        Assert.Equal("ÖÇ2 tanımı değişti (s1 → s2)", c.Note);
        Assert.Equal("2024-2025 Güz", c.FromTerm); Assert.Equal("2025-2026 Güz", c.ToTerm);
    }

    [Fact]
    public void DetectChanges_ComparesAdjacentTermsWhereOutcomePresent()
    {
        var defs = new[]
        {
            new TermOutcomeDefinition(0, "T1", "ÖÇ3", 1, "A", null),
            new TermOutcomeDefinition(2, "T3", "ÖÇ3", 3, "B", null), // T2'de ölçülmedi/yok: T1 ile T3 kıyaslanır
        };
        Assert.Equal("ÖÇ3 tanımı değişti (s1 → s3)", Assert.Single(Rapor2Logic.DetectChanges(defs)).Note);
    }

    [Fact]
    public void TermOrder_IsChronological()
    {
        Assert.True(Rapor2Logic.TermOrder("2025-2026", Semester.Bahar) < Rapor2Logic.TermOrder("2026-2027", Semester.Guz));
        Assert.True(Rapor2Logic.TermOrder("2026-2027", Semester.Guz) < Rapor2Logic.TermOrder("2026-2027", Semester.Bahar));
    }

    // ------------------------------------------------------------ bölüm / fakülte toplamları

    [Fact]
    public void Totals_AreWeightedByStudents()
    {
        var t = Rapor2Logic.Totals(new List<OrgCourseFacts>
        {
            new(true, 40, 70.0, 30, 65.0, 1, 2),
            new(false, 10, 50.0, 4, 55.0, 2, 0),
            new(false, 0, null, 0, null, 0, 1),   // dönem değerlendirmesi yok
        });
        Assert.Equal(3, t.CourseCount); Assert.Equal(1, t.CompletedCourseCount); Assert.Equal(50, t.Students);
        Assert.Equal(66.0, t.Average);                // (40×70 + 10×50) / 50
        Assert.Equal(68.0, t.PassRate);               // 34 / 50
        Assert.Equal(60.0, t.OutcomeAverage);         // (65 + 55) / 2
        Assert.Equal(3, t.BelowThreshold); Assert.Equal(3, t.Improvements);
        var empty = Rapor2Logic.Totals(new List<OrgCourseFacts>());
        Assert.Null(empty.Average); Assert.Null(empty.PassRate); Assert.Equal(0, empty.CourseCount);
    }

    // ------------------------------------------------------------ PDF / Word çıktısı DTO ile aynı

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

    private static GradeRangeDto[] RangeDtos() => Ranges().Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, "", r.Coefficient)).ToArray();

    private static ComparisonDto SampleComparison()
    {
        var letters1 = new List<ComparisonLetterDto> { new("AA", 1, 33.3, false), new("FF", 2, 66.7, true) };
        var letters2 = new List<ComparisonLetterDto> { new("AA", 1, 33.3, false), new("BB", 1, 33.3, false), new("FF", 1, 33.3, true) };
        var terms = new List<ComparisonTermDto>
        {
            new(10, "2025-2026", Semester.Guz, "2025-2026 Güz", false, true, 30, 58.37, 61.5, letters1),
            new(11, "2026-2027", Semester.Guz, "2026-2027 Güz", true, false, 3, 64.12, 66.7, letters2),
        };
        var outcomes = new List<ComparisonOutcomeDto>
        {
            new("ÖÇ1", "Temel kavramlar", false, new(), new() { new(10, 71.3, "Ok", 1, "Temel kavramlar"), new(11, 74.8, "Ok", 1, "Temel kavramlar") }),
            new("ÖÇ2", "Algoritma tasarlar ve analiz eder", true, new() { "ÖÇ2 tanımı değişti (s1 → s2)" },
                new() { new(10, 45.5, "Ok", 1, "Algoritma tasarlar"), new(11, 52.2, "Ok", 2, "Algoritma tasarlar ve analiz eder") }),
        };
        return new ComparisonDto("BLM101", "Programlamaya Giriş", terms, new() { "AA", "BB", "FF" }, outcomes,
            new() { new("ÖÇ2", 1, 2, "2025-2026 Güz", "2026-2027 Güz", new DateTime(2026, 9, 14), "ÖÇ2 tanımı değişti (s1 → s2)") }, 60);
    }

    private static TermReportDto SampleTermReport()
    {
        var rows = new List<TermRow>
        {
            Row("211234576", "Emre Toplu", 90, 95, 93, "AA"),
            Row("201112233", "Ayşe Nur Yılmaz", 70, 75, 73, "BB"),
            Row("199998877", "Mehmet Kaya", 20, 30, 26, "FF"),
        };
        var term = new TermDto(true, null, 40, 60, MakeupRule.MakeupReplacesFinal, false, RangeDtos().ToList(), rows,
            RangeDtos().Select(r => new LetterCountDto(r.Letter, rows.Count(x => x.Letter == r.Letter))).ToList(),
            new() { new("Vize", "Vize", 40), new("Final", "Final", 60) });
        var summary = TermReportService.ToDto(Rapor2Logic.Summarize(rows, Ranges()));
        var outcomes = new List<TermOutcomeDto>
        {
            new("ÖÇ1", "Temel kavramlar", 1, 74.8, "Ok", 2, 80, 40, 4, false),
            new("ÖÇ2", "Algoritma tasarlar ve analiz eder", 2, 52.2, "Ok", 2, 40, 40, 3, true),
            new("ÖÇ3", "Raporlar", 1, null, "NotMeasured", 0, 0, 0, 0, false),
        };
        return new TermReportDto(11, "BLM101", "Programlamaya Giriş", "2026-2027", Semester.Guz, "Bilgisayar Mühendisliği", "Prof. Dr. Emre Toplu",
            new DateTime(2026, 11, 18), term, summary, outcomes, 60, false, 2, 2, SampleComparison());
    }

    [Fact]
    public void TermReport_PdfAndWord_ContainSameValuesAsDto()
    {
        var r = SampleTermReport();
        var doc = Rapor2Builders.Term(r, Rapor2Builders.TermHeader(r));
        var pdf = PdfText(PdfReportWriter.Write(doc));
        var word = WordText(WordReportWriter.Write(doc));
        var s = r.Summary;
        var expected = new List<string>
        {
            F.Num(s.Average), F.Percent(s.PassRate), $"{s.Passed} (%67)", $"{s.Failed} (%33)", "26 / 93",
            "Bilgisayar Mühendisliği", "Prof. Dr. Emre Toplu", "2026-2027", "18.11.2026", "BLM101",
            F.Num(74.8, 1), F.Num(52.2, 1), "Ölçülmedi", "hedefin altında",
            // karşılaştırma
            F.Num(58.37), F.Num(64.12), F.Percent(61.5), "ÖÇ2 tanımı değişti (s1 → s2)", "14.09.2026", "2025-2026 Güz",
        };
        foreach (var e in expected)
        {
            Assert.Contains(e, word);
            Assert.Contains(e, pdf);
        }
        Assert.Contains("Önceki dönemlerle karşılaştırma", pdf);
    }

    [Fact]
    public void TermReport_MasksStudentIdentity_InAllFormats()
    {
        var r = SampleTermReport();
        var doc = Rapor2Builders.Term(r, Rapor2Builders.TermHeader(r));
        foreach (var text in new[] { PdfText(PdfReportWriter.Write(doc)), WordText(WordReportWriter.Write(doc)), string.Join("\n", doc.AllText()) })
        {
            Assert.Contains("21*****76", text);
            Assert.Contains("E. T.", text);
            foreach (var secret in new[] { "211234576", "201112233", "199998877", "Ayşe", "Mehmet", "Yılmaz", "Kaya" })
                Assert.DoesNotContain(secret, text);
        }
    }

    [Fact]
    public void TermReport_WithoutPreviousTerms_SaysSo()
    {
        var r = SampleTermReport();
        var cmp = r.Comparison with { Terms = r.Comparison.Terms.Where(t => t.IsCurrent).ToList(), Outcomes = new(), Changes = new() };
        var doc = Rapor2Builders.Term(r with { Comparison = cmp }, Rapor2Builders.TermHeader(r));
        Assert.Contains(doc.AllText(), t => t.Contains("önceki dönemi yoktur"));
    }

    [Fact]
    public void TermReport_ExcelWriterKeepsNumbers()
    {
        var doc = Rapor2Builders.Term(SampleTermReport(), Rapor2Builders.TermHeader(SampleTermReport()));
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(ExcelTableReportWriter.Write(doc)));
        var text = string.Join("\n", wb.Worksheet(1).CellsUsed().Select(c => c.GetString()));
        Assert.Contains("Dönem Değerlendirme Raporu", text);
        Assert.Contains("ÖÇ2 tanımı değişti (s1 → s2)", text);
    }

    private static OrgCourseRowDto OrgRow(string code, string name, int exams, int done, int students, int passed, double? avg, double? pass, double? oc, int below, int impr)
        => new(1, code, name, "2026-2027", Semester.Guz, "Prof. Dr. Emre Toplu", exams, done, students > 0, false, students, passed, avg, pass, oc, oc == null ? 0 : 3, below, impr);

    private static DepartmentReportDto SampleDepartment()
    {
        var rows = new List<OrgCourseRowDto>
        {
            OrgRow("BLM101", "Programlamaya Giriş", 2, 2, 40, 30, 70.25, 75, 65.5, 1, 2),
            OrgRow("BLM102", "Veri Yapıları", 3, 1, 0, 0, null, null, null, 0, 0),
        };
        var totals = Rapor2Logic.Totals(rows.Select(r => new OrgCourseFacts(r.ExamCount > 0 && r.CompletedExamCount >= r.ExamCount, r.Students, r.Average, r.Passed, r.OutcomeAverage, r.BelowThreshold, r.Improvements)).ToList());
        return new DepartmentReportDto(5, "Bilgisayar Mühendisliği Bölümü", "Teknoloji Fakültesi", "2026-2027", Semester.Guz, new DateTime(2026, 11, 18), rows,
            new OrgTotalsDto(totals.CourseCount, totals.CompletedCourseCount, totals.Students, totals.Average, totals.PassRate, totals.OutcomeAverage, totals.BelowThreshold, totals.Improvements));
    }

    [Fact]
    public void DepartmentReport_HeaderAndValuesMatchDto_InPdfAndWord()
    {
        var r = SampleDepartment();
        var header = Rapor2Builders.DepartmentHeader(r);
        // üst bilgi: yıl, dönem, bölüm, rapor tarihi
        var keys = header.Fields.ToDictionary(f => f.Key, f => f.Value);
        Assert.Equal("2026-2027", keys["Akademik yıl"]); Assert.Equal("Güz", keys["Dönem"]);
        Assert.Equal("Bilgisayar Mühendisliği Bölümü", keys["Bölüm"]); Assert.Equal("18.11.2026", keys["Rapor tarihi"]);

        var doc = Rapor2Builders.Department(r, header);
        var pdf = PdfText(PdfReportWriter.Write(doc));
        var word = WordText(WordReportWriter.Write(doc));
        var t = r.Totals;
        var expected = new[]
        {
            "BLM101", "Veri Yapıları", "2 / 2", "1 / 3", F.Num(70.25), F.Percent(75), F.Percent(65.5), F.Num(t.Average), F.Percent(t.PassRate),
            F.Percent(t.OutcomeAverage), "Bilgisayar Mühendisliği Bölümü", "Teknoloji Fakültesi", "Prof. Dr. Emre Toplu", "18.11.2026",
        };
        foreach (var e in expected) { Assert.Contains(e, pdf); Assert.Contains(e, word); }
    }

    [Fact]
    public void FacultyReport_ListsDepartmentsAndTotals()
    {
        var d = SampleDepartment();
        var dept = new FacultyDepartmentDto(5, d.DepartmentName, "Doç. Dr. Ayşe Kaya", d.Courses, d.Totals);
        var r = new FacultyReportDto(1, "Teknoloji Fakültesi", "2026-2027", null, new DateTime(2026, 11, 18), new() { dept }, d.Totals);
        var header = Rapor2Builders.FacultyHeader(r);
        Assert.Equal("Tüm dönemler", header.Fields.First(f => f.Key == "Dönem").Value);
        var doc = Rapor2Builders.Faculty(r, header);
        var pdf = PdfText(PdfReportWriter.Write(doc));
        var word = WordText(WordReportWriter.Write(doc));
        foreach (var e in new[] { "Teknoloji Fakültesi", "Doç. Dr. Ayşe Kaya", "BLM101", F.Num(d.Totals.Average), F.Percent(d.Totals.PassRate), "Tüm dönemler" })
        { Assert.Contains(e, pdf); Assert.Contains(e, word); }
    }
}
