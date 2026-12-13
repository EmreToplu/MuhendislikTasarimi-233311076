using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [RAPOR] Dönem raporu gönderimi, örnek kâğıt sayıları, rol bazlı kırpma, kritik anomaliler ve rapor merkezi hesapları.
public class RaporMerkeziTests
{
    private const int Dept = 1, Faculty = 10;
    private static Subject Instr() => new(UserRole.Instructor, 1, Dept, Faculty);
    private static Subject Head() => new(UserRole.DepartmentHead, 50, Dept, Faculty);
    private static Subject Dean() => new(UserRole.Dean, 90, null, Faculty);
    private static CourseScope Scope(CourseRole? mine) => new(Dept, Faculty, mine);
    private static ReportFlow.ExamState S(int step, ReportStatus st) => new(step, st);

    // ------------------------------------------------------------------ dönem raporu

    [Fact]
    public void Donem_raporu_butun_sinav_raporlari_gonderilmeden_gonderilemez()
    {
        Assert.NotNull(ReportFlow.TermBlockReason(Array.Empty<ReportFlow.ExamState>()));
        Assert.Contains("tamamlanmadı", ReportFlow.TermBlockReason(new[] { S(5, ReportStatus.Submitted), S(3, ReportStatus.Draft) }));
        Assert.Contains("revizyon", ReportFlow.TermBlockReason(new[] { S(5, ReportStatus.Submitted), S(5, ReportStatus.RevisionRequested) }));
        Assert.Contains("gönderilmedi", ReportFlow.TermBlockReason(new[] { S(5, ReportStatus.Submitted), S(5, ReportStatus.Draft) }));
        Assert.Null(ReportFlow.TermBlockReason(new[] { S(5, ReportStatus.Submitted), S(5, ReportStatus.Submitted) }));
    }

    [Fact]
    public void Donem_raporunu_yalniz_sorumlu_gonderir()
    {
        var ok = new[] { S(5, ReportStatus.Submitted) };
        Assert.True(ReportFlow.CanSubmitTerm(Instr(), Scope(CourseRole.Responsible), ReportStatus.Draft, ok));
        Assert.True(ReportFlow.CanSubmitTerm(Instr(), Scope(CourseRole.Responsible), ReportStatus.RevisionRequested, ok));
        Assert.False(ReportFlow.CanSubmitTerm(Instr(), Scope(CourseRole.Responsible), ReportStatus.Submitted, ok));
        Assert.False(ReportFlow.CanSubmitTerm(new Subject(UserRole.Assistant, 7, Dept, Faculty), Scope(CourseRole.Assistant), ReportStatus.Draft, ok));
        Assert.False(ReportFlow.CanSubmitTerm(Head(), Scope(null), ReportStatus.Draft, ok));
    }

    [Fact]
    public void Sinav_raporu_geri_donunce_gonderilmis_donem_raporu_taslaga_doner()
    {
        Assert.Equal(ReportStatus.Draft, ReportFlow.TermStatusAfterExamChange(ReportStatus.Submitted));
        Assert.Equal(ReportStatus.RevisionRequested, ReportFlow.TermStatusAfterExamChange(ReportStatus.RevisionRequested));
        Assert.False(ReportFlow.TermReleased(ReportStatus.Draft));
        Assert.True(ReportFlow.TermReleased(ReportStatus.RevisionRequested));
    }

    // ------------------------------------------------------------------ örnek kâğıtlar

    [Fact]
    public void Ornek_kagit_sayilari_gruplara_gore_secilir_ve_tekrar_etmez()
    {
        var students = Enumerable.Range(1, 30).Select(i => ($"S{i:00}", (double)i * 3)).ToList();
        var g = ExemplarPicker.PickMany(students, 3, 2, 0);
        Assert.Equal(3, g.High.Count);
        Assert.Equal(2, g.Mid.Count);
        Assert.Empty(g.Low);
        Assert.Equal(5, g.High.Concat(g.Mid).Distinct().Count());
        // Eski tekli seçim değişmedi
        var one = ExemplarPicker.Pick(students);
        var many = ExemplarPicker.PickMany(students, 1, 1, 1);
        Assert.Equal(one.Mid, many.Mid.Single());
        Assert.Equal(one.High, many.High.Single());
        Assert.Equal(one.Low, many.Low.Single());
    }

    [Fact]
    public void Ornek_kagit_sayisi_sinirlanir_ve_sinif_yetmezse_az_doner()
    {
        var g = ExemplarPicker.PickMany(new[] { ("A", 90.0), ("B", 50.0) }, 9, 9, 9);
        Assert.Equal(2, g.High.Count + g.Mid.Count + g.Low.Count);
    }

    // ------------------------------------------------------------------ rol bazlı kırpma

    private static ItemStatDto Item(int no, string? d, double? r = 0.3, string? p = "Orta")
        => new(no, 30, 0.5, 0.3, 0.2, 0.5, 0.3, r, p, d, "Tamam");

    private static ReportDto Report(double passRate = 80, int present = 30)
    {
        var items = new List<ItemStatDto> { Item(1, "İyi"), Item(2, "Zayıf"), Item(3, "Çok iyi", -0.1) };
        var qs = new List<QuestionStatDto> { new(1, "A", 0.5, new(), 1, 0.5), new(2, "B", 0.5, new(), 1, 0.5), new(3, "C", 0.5, new(), 1, 0.5) };
        var booklet = new BookletStatsDto("A", present, qs, items);
        var exam = new ExamDto(1, 1, "X", "Ders", "2026-2027", ExamType.Vize, ExamMethod.MultipleChoice, 5, 100, 3, 1, new double[] { 1, 1, 1 }, 0, null, null, null);
        var cls = new ClassAnalysisResult(present, present, 0, 100, 50, (int)(present * passRate / 100), present - (int)(present * passRate / 100), passRate, new());
        return new ReportDto(exam, new ScoreSummary(present, 60, 60, 15, 10, 100), 0, new() { new HistogramBin("0-10", 0, 10, 1) },
            new() { booklet }, new() { new OutcomeStatDto("ÖÇ1", "Bir", new[] { 1 }, 40, new()) },
            new() { new ReportStudentDto("1", "Ali", false, "A", 1, 1, 1, 60, new()) }, "ABCDE", Class: cls,
            Exemplars: new ExemplarsDto("1", null, null), OutcomeThreshold: 60);
    }

    [Fact]
    public void Baskan_ogrenci_listesini_gormez_madde_analizinde_yalniz_sorunlu_sorular()
    {
        var r = ReportAccess.Redact(Report(), ReportViewer.DepartmentHead);
        Assert.Empty(r.Students);
        Assert.Null(r.Exemplars);
        Assert.Equal(new[] { 2, 3 }, r.Booklets[0].Items!.Select(i => i.QuestionNo));
        Assert.Equal(new[] { 2, 3 }, r.Booklets[0].Questions.Select(q => q.QuestionNo));
        Assert.NotEmpty(r.Outcomes);   // DÖÇ tam
        Assert.NotEmpty(r.Histogram);  // çan eğrisi tam
    }

    [Fact]
    public void Dekan_ozet_gorur_madde_analizi_ve_doc_yok()
    {
        var r = ReportAccess.Redact(Report(), ReportViewer.Dean);
        Assert.Empty(r.Students);
        Assert.Empty(r.Booklets);
        Assert.Empty(r.Outcomes);
        Assert.Empty(r.Histogram);
        Assert.NotNull(r.Class);       // özet
        Assert.Same(Report().Exam.CourseCode, r.Exam.CourseCode);
    }

    [Fact]
    public void Dersi_veren_tam_gorur_ve_erisim_kurallari()
    {
        var full = Report();
        Assert.Same(full, ReportAccess.Redact(full, ReportViewer.Writer));
        Assert.Equal(ReportViewer.Writer, ReportAccess.ViewerOf(Instr(), Scope(CourseRole.Responsible)));
        Assert.Equal(ReportViewer.DepartmentHead, ReportAccess.ViewerOf(Head(), Scope(null)));
        Assert.Equal(ReportViewer.Dean, ReportAccess.ViewerOf(Dean(), Scope(null)));
        Assert.Equal(ReportViewer.Writer, ReportAccess.ViewerOf(Dean(), Scope(CourseRole.Responsible)));   // dersi veren dekan
        Assert.False(ReportAccess.StudentLevel(ReportViewer.DepartmentHead));
        Assert.True(ReportAccess.OutcomeLevel(ReportViewer.DepartmentHead));
        Assert.False(ReportAccess.OutcomeLevel(ReportViewer.Dean));
    }

    [Fact]
    public void Kritik_anomaliler_bulunur()
    {
        var a = ReportAccess.Anomalies(Report(passRate: 30));
        Assert.Contains(a, x => x.Code == "BasarisizlikYuksek" && x.Level == "Kritik");
        Assert.Contains(a, x => x.Code == "CiktiEsikAlti" && x.Level == "Kritik");   // tek ölçülen çıktı eşik altında
        Assert.Contains(a, x => x.Code == "NegatifAyirtEdicilik");
        Assert.DoesNotContain(ReportAccess.Anomalies(Report(passRate: 90)), x => x.Code == "BasarisizlikYuksek");
        Assert.DoesNotContain(ReportAccess.Anomalies(Report(passRate: 0, present: 3)), x => x.Code == "BasarisizlikYuksek");   // az öğrenci
    }

    // ------------------------------------------------------------------ rapor merkezi hesapları

    [Theory]
    [InlineData("D.Ö.Ç.3", "3")]
    [InlineData("ÖÇ3", "3")]
    [InlineData("DÖÇ 03", "3")]
    [InlineData("abc", "ABC")]
    public void Cikti_anahtari_sondaki_numaradir(string code, string key) => Assert.Equal(key, ReportCenterLogic.OutcomeKey(code));

    [Fact]
    public void Pc_basarimi_iliskili_doclerin_ortalamasidir()
    {
        var outs = new[]
        {
            new OutcomeAttainment("A", "1", 80, new[] { 1, 2 }),
            new OutcomeAttainment("A", "2", 40, new[] { 2 }),
            new OutcomeAttainment("B", "1", 60, new[] { 2, 3 }),
        };
        var p = ReportCenterLogic.ProgramOutcomes(new[] { 3, 1, 2, 4 }, outs);
        Assert.Equal(new[] { 1, 2, 3, 4 }, p.Select(x => x.No));
        Assert.Equal(80, p[0].Rate);
        Assert.Equal(60, p[1].Rate);
        Assert.Equal(2, p[1].CourseCount);
        Assert.Equal(3, p[1].OutcomeCount);
        Assert.Null(p[3].Rate);
        Assert.Equal(new[] { 1, 2, 10 }, ReportCenterLogic.ParsePc("10, 2,x,1,2"));
    }

    [Fact]
    public void Art_arda_iki_donem_yuzde_elli_alti_mufredat_onerisi_olur()
    {
        var r = new[]
        {
            new TermOutcomeRate(20250, "2025 Güz", "ÖÇ1", "Bir", 45), new TermOutcomeRate(20260, "2026 Güz", "ÖÇ1", "Bir", 40),
            new TermOutcomeRate(20250, "2025 Güz", "ÖÇ2", "İki", 45), new TermOutcomeRate(20260, "2026 Güz", "ÖÇ2", "İki", 70),
            new TermOutcomeRate(20240, "2024 Güz", "ÖÇ3", "Üç", 30),
        };
        var f = ReportCenterLogic.ConsecutiveBelow(r);
        Assert.Single(f);
        Assert.Equal("ÖÇ1", f[0].OutcomeCode);
        Assert.Equal("2025 Güz", f[0].FirstTerm);
        Assert.Equal(40, f[0].SecondRate);
    }

    [Fact]
    public void Gno_ve_ff_orani_harflerden_hesaplanir()
    {
        var ranges = new List<GradeRange>
        {
            new() { Letter = "AA", Min = 90, Max = 100, Coefficient = 4 }, new() { Letter = "CC", Min = 50, Max = 59, Coefficient = 2 },
            new() { Letter = "FF", Min = 0, Max = 49, Coefficient = 0 },
        };
        var g = ReportCenterLogic.Gno(new[] { "AA", "CC", "FF", "FF", null }, ranges);
        Assert.Equal(4, g.Graded);
        Assert.Equal(1.5, g.Gno);
        Assert.Equal(50, g.FailRate);
        var c = ReportCenterLogic.Combine(new[] { g, new GnoResult(4, 3.5, 0, 0), new GnoResult(0, null, null, 0) });
        Assert.Equal(2.5, c.Gno);
        Assert.Equal(25, c.FailRate);
    }

    [Fact]
    public void Subeler_arasi_tutarsizlik_ve_zamanlama()
    {
        Assert.True(ReportCenterLogic.SectionsInconsistent(new (double?, double?)[] { (70, 80), (50, 75) }));
        Assert.True(ReportCenterLogic.SectionsInconsistent(new (double?, double?)[] { (60, 90), (58, 60) }));
        Assert.False(ReportCenterLogic.SectionsInconsistent(new (double?, double?)[] { (60, 80), (55, 70), (null, null) }));
        var close = new DateTime(2027, 1, 31);
        Assert.Equal("Zamanında", ReportCenterLogic.Timeliness(close.AddDays(-1), close));
        Assert.Equal("Geç", ReportCenterLogic.Timeliness(close.AddDays(1), close));
        Assert.Equal("Gönderilmedi", ReportCenterLogic.Timeliness(null, close));
        Assert.Equal("Bekliyor", ReportCenterLogic.Timeliness(null, null));
        Assert.Equal("Zamanında", ReportCenterLogic.Timeliness(close, null));
    }
}
