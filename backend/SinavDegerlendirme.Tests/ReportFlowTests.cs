using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [RAPOR] Sınav raporu gönderim akışı kuralları.
public class ReportFlowTests
{
    private const int Dept = 1, Faculty = 10;
    private static Subject Instr(int id = 1) => new(UserRole.Instructor, id, Dept, Faculty);
    private static Subject Head(int dept = Dept) => new(UserRole.DepartmentHead, 50, dept, Faculty);
    private static Subject Dean(int faculty = Faculty) => new(UserRole.Dean, 90, null, faculty);
    private static Subject Assistant() => new(UserRole.Assistant, 7, Dept, Faculty);
    private static CourseScope Scope(CourseRole? mine) => new(Dept, Faculty, mine);
    private static Exam E(int step = 5, ReportStatus st = ReportStatus.Draft) => new() { CompletedStep = step, ReportStatus = st };

    [Theory]
    [InlineData(ReportStatus.Draft, true)]
    [InlineData(ReportStatus.RevisionRequested, true)]
    [InlineData(ReportStatus.Submitted, false)]
    public void Sorumlu_yalniz_taslak_ya_da_revizyonda_gonderir(ReportStatus st, bool expected)
        => Assert.Equal(expected, ReportFlow.CanSubmit(Instr(), Scope(CourseRole.Responsible), E(5, st)));

    [Fact]
    public void Tamamlanmamis_sinav_gonderilemez()
        => Assert.False(ReportFlow.CanSubmit(Instr(), Scope(CourseRole.Responsible), E(4)));

    [Fact]
    public void Yardimci_ya_da_ilgisiz_kullanici_gonderemez()
    {
        Assert.False(ReportFlow.CanSubmit(Assistant(), Scope(CourseRole.Assistant), E()));
        Assert.False(ReportFlow.CanSubmit(Instr(2), Scope(null), E()));
        Assert.False(ReportFlow.CanSubmit(Head(), Scope(null), E()));
    }

    [Fact]
    public void Baskan_ve_dekan_yalniz_gonderilmis_rapordan_revizyon_ister()
    {
        Assert.True(ReportFlow.CanRequestRevision(Head(), Scope(null), ReportStatus.Submitted));
        Assert.True(ReportFlow.CanRequestRevision(Dean(), Scope(null), ReportStatus.Submitted));
        Assert.False(ReportFlow.CanRequestRevision(Head(), Scope(null), ReportStatus.Draft));
        Assert.False(ReportFlow.CanRequestRevision(Head(), Scope(null), ReportStatus.RevisionRequested));
    }

    [Fact]
    public void Baska_bolumun_baskani_ya_da_dersi_veren_revizyon_isteyemez()
    {
        Assert.False(ReportFlow.CanRequestRevision(Head(dept: 2), Scope(null), ReportStatus.Submitted));
        Assert.False(ReportFlow.CanRequestRevision(Dean(faculty: 99), Scope(null), ReportStatus.Submitted));
        Assert.False(ReportFlow.CanRequestRevision(Instr(), Scope(CourseRole.Responsible), ReportStatus.Submitted));
        Assert.False(ReportFlow.CanRequestRevision(Head(), Scope(CourseRole.Responsible), ReportStatus.Submitted));
    }

    [Theory]
    [InlineData(ReportStatus.Draft, false)]
    [InlineData(ReportStatus.Submitted, true)]
    [InlineData(ReportStatus.RevisionRequested, true)]
    public void Baskan_ve_dekan_taslagi_goremez(ReportStatus st, bool expected)
    {
        Assert.Equal(expected, ReportFlow.CanViewReport(Head(), Scope(null), st));
        Assert.Equal(expected, ReportFlow.CanViewReport(Dean(), Scope(null), st));
    }

    [Theory]
    [InlineData(ReportStatus.Draft)]
    [InlineData(ReportStatus.Submitted)]
    [InlineData(ReportStatus.RevisionRequested)]
    public void Dersi_verenler_her_durumda_gorur(ReportStatus st)
    {
        Assert.True(ReportFlow.CanViewReport(Instr(), Scope(CourseRole.Responsible), st));
        Assert.True(ReportFlow.CanViewReport(Assistant(), Scope(CourseRole.Assistant), st));
    }

    [Fact]
    public void Yetkisiz_kullanici_gonderilmis_raporu_da_goremez()
    {
        Assert.False(ReportFlow.CanViewReport(Instr(2), Scope(null), ReportStatus.Submitted));
        Assert.False(ReportFlow.CanViewReport(Head(dept: 2), Scope(null), ReportStatus.Submitted));
    }

    [Fact]
    public void Toplu_rapora_taslak_katilmaz_ama_dersi_veren_hepsini_gorur()
    {
        Assert.False(ReportFlow.CountsInAggregate(false, ReportStatus.Draft));
        Assert.True(ReportFlow.CountsInAggregate(false, ReportStatus.Submitted));
        Assert.True(ReportFlow.CountsInAggregate(false, ReportStatus.RevisionRequested));
        Assert.True(ReportFlow.CountsInAggregate(true, ReportStatus.Draft));
    }

    [Theory]
    [InlineData(ReportStatus.Submitted, ReportStatus.Draft)]
    [InlineData(ReportStatus.Draft, ReportStatus.Draft)]
    [InlineData(ReportStatus.RevisionRequested, ReportStatus.RevisionRequested)]
    public void Veri_degisince_yalniz_gonderilmis_rapor_taslaga_doner(ReportStatus before, ReportStatus after)
        => Assert.Equal(after, ReportFlow.StatusAfterDataChange(before));

    [Fact]
    public void Gonderim_alanlari_veri_degisikligi_sayilmaz()
    {
        Assert.True(ReportFlow.IsReportField(nameof(Exam.ReportStatus)));
        Assert.True(ReportFlow.IsReportField(nameof(Exam.ReportReviewNote)));
        Assert.False(ReportFlow.IsReportField(nameof(Exam.AiSummary)));
        Assert.False(ReportFlow.IsReportField(nameof(Exam.UpdatedAt)));
        Assert.False(ReportFlow.IsReportField(nameof(Exam.InstructorEvaluation)));
    }

    [Fact]
    public void Revizyon_notu_zorunlu_ve_en_cok_1000_karakter()
    {
        Assert.NotNull(ReportFlow.CheckRevisionNote(null));
        Assert.NotNull(ReportFlow.CheckRevisionNote("   "));
        Assert.Null(ReportFlow.CheckRevisionNote("Çıktı eşleştirmesini düzeltin."));
        Assert.Null(ReportFlow.CheckRevisionNote(new string('a', 1000)));
        Assert.NotNull(ReportFlow.CheckRevisionNote(new string('a', 1001)));
    }
}
