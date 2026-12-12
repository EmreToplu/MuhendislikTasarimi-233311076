using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [YETKI] Yetki denetimi: rol/bölüm/fakülte sınırları, rapor gönderme, oturum kapısı, yedek adı, anonim uç listesi.
public class YetkiTests
{
    private static Subject S(UserRole r, int id = 1, int? dept = 10, int? fac = 100) => new(r, id, dept, fac);
    private static CourseScope C(CourseRole? my, int? dept = 10, int? fac = 100) => new(dept, fac, my);

    [Fact]
    public void Baskan_baska_bolumun_dersini_goremez_ve_yazamaz()
    {
        var head = S(UserRole.DepartmentHead, dept: 10);
        Assert.False(AccessRules.CanView(head, C(null, dept: 20)));
        Assert.False(AccessRules.CanWrite(head, C(null, dept: 10)));   // kendi bölümünde bile yalnızca okur
        Assert.True(AccessRules.CanView(head, C(null, dept: 10)));
        Assert.False(AccessRules.CanAssignInstructors(head, 20));
        Assert.False(AccessRules.CanManageAssistants(head, C(null, dept: 20)));
    }

    [Fact]
    public void Bolum_paneli_baska_bolum_ve_fakulte_kapali()
    {
        Assert.False(AccessRules.CanViewDepartment(S(UserRole.DepartmentHead, dept: 10), 20, 100));
        Assert.False(AccessRules.CanViewDepartment(S(UserRole.Dean, fac: 100), 30, 200));
        Assert.True(AccessRules.CanViewDepartment(S(UserRole.Dean, fac: 100), 30, 100));
        Assert.False(AccessRules.CanViewDepartment(S(UserRole.Instructor), 10, 100));
        Assert.False(AccessRules.CanViewDepartment(S(UserRole.Assistant), 10, 100));
    }

    [Fact]
    public void Yardimci_yazar_ama_ders_bilgisi_degistiremez_rapor_gonderemez()
    {
        var asst = S(UserRole.Assistant);
        var scope = C(CourseRole.Assistant);
        Assert.True(AccessRules.CanWrite(asst, scope));
        Assert.False(AccessRules.IsResponsible(asst, scope));
        Assert.False(AccessRules.CanEditCourseInfo(asst, scope));
        Assert.False(AccessRules.CanManageAssistants(asst, scope));
        var exam = new Exam { CompletedStep = 5, ReportStatus = ReportStatus.Draft };
        Assert.False(ReportFlow.CanSubmit(asst, scope, exam));
        Assert.True(ReportFlow.CanSubmit(S(UserRole.Instructor), C(CourseRole.Responsible), exam));
    }

    [Fact]
    public void Dersle_ilgisi_olmayan_ogretim_elemani_hicbir_sey_yapamaz()
    {
        var ins = S(UserRole.Instructor);
        Assert.False(AccessRules.CanView(ins, C(null)));
        Assert.False(AccessRules.CanWrite(ins, C(null)));
        Assert.False(ReportFlow.CanRequestRevision(ins, C(null), ReportStatus.Submitted));
    }

    [Fact]
    public void Kullanici_yonetimi_yalniz_kendi_bolumu()
    {
        var head = S(UserRole.DepartmentHead, id: 1, dept: 10);
        Assert.False(AccessRules.CanManageUser(head, S(UserRole.Instructor, id: 2, dept: 20)));
        Assert.False(AccessRules.CanManageUser(head, S(UserRole.Dean, id: 3, dept: 10)));
        Assert.True(AccessRules.CanManageUser(head, S(UserRole.Assistant, id: 4, dept: 10)));
        Assert.False(AccessRules.CanManageUser(S(UserRole.Dean, id: 5), S(UserRole.Instructor, id: 6)));
        Assert.False(AccessRules.CanManageUser(S(UserRole.Instructor, id: 7), S(UserRole.Assistant, id: 8)));
    }

    [Fact]
    public void Pasif_hesabin_oturumu_gecersiz()
    {
        Assert.False(SessionGate.IsValid(false, null, "123"));
        Assert.True(SessionGate.IsValid(true, null, "123"));
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var sec = new DateTimeOffset(t).ToUnixTimeSeconds();
        Assert.False(SessionGate.IsValid(true, t, (sec - 1).ToString()));
    }

    [Theory]
    [InlineData("../appsettings.json")]
    [InlineData("..%2Fsinav_20260101_1200.dump")]
    [InlineData("sinav_20260101_1200.dump/../../x")]
    [InlineData("/etc/passwd")]
    [InlineData("sinav_20260101_1200.dump.sh")]
    public void Yedek_adi_yol_gecisine_izin_vermez(string name) => Assert.False(BackupLogic.IsBackupName(name));

    /// <summary>
    /// Varsayılan politika her uca oturum şartı koyar; anonim kalabilecek uçlar yalnızca giriş ve şifremi unuttum.
    /// Yeni bir [AllowAnonymous] eklenirse bu test bilinçli olarak güncellenmelidir.
    /// </summary>
    [Fact]
    public void Anonim_uclar_yalnizca_giris_ve_sifremi_unuttum()
    {
        var asm = typeof(SinavDegerlendirme.Api.Controllers.AuthController).Assembly;
        var anon = asm.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() != null || t.GetCustomAttribute<AllowAnonymousAttribute>() != null)
                .Select(m => $"{t.Name}.{m.Name}"))
            .OrderBy(x => x).ToList();
        // [YONETIM] yönetim paneli girişi ve bakım/duyuru durumu da herkese açıktır
        Assert.Equal(new[] { "AuthController.ForgotPassword", "AuthController.Login", "SysAdminAuthController.Login", "SystemStatusController.Status" }, anon);
    }
}
