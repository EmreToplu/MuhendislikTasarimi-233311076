using SinavDegerlendirme.Api.Controllers;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

// Bölüm değişikliği, kapalı dönem iletisi ve iyileştirme kaydı eşleşme kuralları.
public class KuralTests
{
    private static ImprovementAccess D(int? recCourse, string code = "BIL101", string year = "2025-2026", Semester sem = Semester.Guz, int? writtenDept = null,
        int courseId = 5, int? courseDept = 10)
        => ImprovementAccessRules.Decide(recCourse, code, year, sem, writtenDept, courseId, "BIL101", "2025-2026", Semester.Guz, courseDept);

    [Fact] public void Iyilestirme_CourseId_ayniysa_yazilabilir() => Assert.Equal(ImprovementAccess.Write, D(5));
    [Fact] public void Iyilestirme_CourseId_baskaysa_erisilmez() => Assert.Equal(ImprovementAccess.None, D(6, writtenDept: 10));
    [Fact] public void Iyilestirme_CourseId_dolu_kod_yil_eslesse_de_baskaysa_erisilmez() => Assert.Equal(ImprovementAccess.None, D(7));
    [Fact] public void Iyilestirme_eski_kayit_ayni_bolumdense_yazilabilir() => Assert.Equal(ImprovementAccess.Write, D(null, writtenDept: 10));
    [Fact] public void Iyilestirme_eski_kayit_baska_bolumdense_erisilmez() => Assert.Equal(ImprovementAccess.None, D(null, writtenDept: 20));
    [Fact] public void Iyilestirme_eski_kayit_bolum_bilgisiz_salt_okunur() => Assert.Equal(ImprovementAccess.ReadOnly, D(null, writtenDept: null));
    [Fact] public void Iyilestirme_eski_kayit_yil_ya_da_donem_farkliysa_erisilmez()
    {
        Assert.Equal(ImprovementAccess.None, D(null, year: "2024-2025", writtenDept: 10));
        Assert.Equal(ImprovementAccess.None, D(null, sem: Semester.Bahar, writtenDept: 10));
        Assert.Equal(ImprovementAccess.None, D(null, code: "BIL999", writtenDept: 10));
    }
    [Fact] public void Iyilestirme_kod_buyuk_kucuk_harf_duyarsiz() => Assert.Equal(ImprovementAccess.Write, D(null, code: "bil101", writtenDept: 10));

    [Fact]
    public void Bolum_degisikligi_ogretim_elemani_icin_403()
    {
        // bölümü olan ders: aynı bölüm serbest, farklı bölüm / bölümü silen serbest metin 403
        CoursesController.EnsureDepartmentChangeAllowed(10, 10, true, false, 10);
        CoursesController.EnsureDepartmentChangeAllowed(10, null, false, false, 10);
        var ex = Assert.Throws<ApiException>(() => CoursesController.EnsureDepartmentChangeAllowed(10, 20, true, false, 10));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("Dersin bölümünü yalnızca bölüm başkanı değiştirebilir.", ex.Message);
        Assert.Throws<ApiException>(() => CoursesController.EnsureDepartmentChangeAllowed(10, null, true, false, 10));
    }

    [Fact]
    public void Bolum_degisikligi_bolumu_bos_eski_derste_yalniz_kendi_bolumu()
    {
        CoursesController.EnsureDepartmentChangeAllowed(null, 10, true, false, 10);
        CoursesController.EnsureDepartmentChangeAllowed(null, null, true, false, 10);
        Assert.Equal(403, Assert.Throws<ApiException>(() => CoursesController.EnsureDepartmentChangeAllowed(null, 20, true, false, 10)).StatusCode);
    }

    [Fact] public void Bolum_degisikligi_baskan_serbest() => CoursesController.EnsureDepartmentChangeAllowed(10, 20, true, true, 10);

    [Fact]
    public void Kapali_donem_iletisi_role_gore()
    {
        Assert.Equal("Bu dersin dönemi kapalı. Değişiklik yapabilmek için dersin bölüm başkanından dönemi açtırmasını isteyin.", TermGuard.MessageFor(TermStatus.Closed, UserRole.Instructor));
        Assert.Equal(TermGuard.MessageFor(TermStatus.Closed, UserRole.Instructor), TermGuard.MessageFor(TermStatus.Closed, UserRole.Assistant));
        Assert.Equal("Bu dönem kapalı. Değişiklik için dekanlıktan dönemin açılmasını isteyin.", TermGuard.MessageFor(TermStatus.Closed, UserRole.DepartmentHead));
        Assert.Equal("Bu dönem kapalı. Değişiklik için önce dönemi açın.", TermGuard.MessageFor(TermStatus.Closed, UserRole.Dean));
        Assert.Contains("arşivlenmiştir", TermGuard.MessageFor(TermStatus.Archived, UserRole.Instructor));
    }
}
