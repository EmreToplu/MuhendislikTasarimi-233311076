using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

/// <summary>Politika statik olduğu için bu sınıf diğer testlerle paralel çalışmaz.</summary>
[CollectionDefinition("SifrePolitikasi", DisableParallelization = true)]
public class SifrePolitikasiKoleksiyonu { }

// [YONETIM] Yönetim paneli: şifre politikası, optik düzen doğrulaması, yetki şeması, şema yükseltmesi.
[Collection("SifrePolitikasi")]
public class YonetimTests
{
    [Fact]
    public void Politika_sinirlari_denetlenir()
    {
        Assert.Null(PasswordPolicy.Check(8, 72, 5));
        Assert.Null(PasswordPolicy.Check(64, 720, 0));
        Assert.NotNull(PasswordPolicy.Check(7, 72, 5));
        Assert.NotNull(PasswordPolicy.Check(65, 72, 5));
        Assert.NotNull(PasswordPolicy.Check(8, 0, 5));
        Assert.NotNull(PasswordPolicy.Check(8, 721, 5));
        Assert.NotNull(PasswordPolicy.Check(8, 72, -1));
        Assert.NotNull(PasswordPolicy.Check(8, 72, 51));
    }

    [Fact]
    public void From_gecersiz_degerleri_sinira_ceker_ve_listeyi_kucuk_harfe_cevirir()
    {
        var p = PasswordPolicy.From(3, 0, 99, " Kampus2026 \n\nKAMPUS2026\nbaska1");
        Assert.Equal(8, p.MinLength);
        Assert.Equal(1, p.TempPasswordHours);
        Assert.Equal(50, p.LockoutThreshold);
        Assert.Equal(2, p.ExtraCommon.Count);
        Assert.Contains("kampus2026", p.ExtraCommon);
    }

    [Fact]
    public void Uygulanan_politika_sifre_kurallarini_degistirir()
    {
        var eski = PasswordPolicy.Current;
        try
        {
            Assert.Null(PasswordRules.Validate("kalem4731"));
            PasswordPolicy.Apply(PasswordPolicy.From(12, 24, 5, "ozelkelime99"));
            Assert.NotNull(PasswordRules.Validate("kalem4731"));          // 9 karakter < 12
            Assert.Null(PasswordRules.Validate("kalemkutu4731"));
            Assert.NotNull(PasswordRules.Validate("OzelKelime99"));       // panelde eklenen yaygın şifre
            Assert.Equal(TimeSpan.FromHours(24), PasswordRules.TempPasswordLifetime);
            Assert.True(PasswordRules.GenerateTemporaryPassword().Length >= 12);
            PasswordPolicy.Apply(PasswordPolicy.From(20, 24, 5, ""));
            Assert.True(PasswordRules.GenerateTemporaryPassword().Length >= 20);
        }
        finally { PasswordPolicy.Apply(eski); }
    }

    [Fact]
    public void Optik_duzen_dogrulamasi()
    {
        var ok = new OpticalLayout { Name = "A", StudentNoStart = 1, StudentNoEnd = 10, ExamTypePos = 11, NameStart = 12, NameEnd = 40, BookletPos = 41, AnswersStart = 42 };
        OpticalLayoutService.Validate(ok);
        var cakisan = new OpticalLayout { Name = "B", StudentNoStart = 1, StudentNoEnd = 12, ExamTypePos = 11, NameStart = 13, NameEnd = 40, BookletPos = 41, AnswersStart = 42 };
        Assert.Throws<ApiException>(() => OpticalLayoutService.Validate(cakisan));
        var adsiz = new OpticalLayout { Name = " ", StudentNoStart = 1, StudentNoEnd = 10, ExamTypePos = 11, NameStart = 12, NameEnd = 40, BookletPos = 41, AnswersStart = 42 };
        Assert.Throws<ApiException>(() => OpticalLayoutService.Validate(adsiz));
    }

    [Fact]
    public void Yonetim_denetcileri_SysAdmin_semasiyla_korunur()
    {
        var asm = typeof(SysAdminAuthAttribute).Assembly;
        var controllers = asm.GetTypes().Where(t => t.Name.StartsWith("SysAdmin") && t.Name.EndsWith("Controller")).ToList();
        Assert.True(controllers.Count >= 5);
        foreach (var c in controllers.Append(typeof(SinavDegerlendirme.Api.Controllers.BackupController)))
        {
            var attr = c.GetCustomAttributes(typeof(SysAdminAuthAttribute), true).Cast<SysAdminAuthAttribute>().SingleOrDefault();
            Assert.True(attr != null, c.Name + " SysAdminAuth taşımıyor");
            Assert.Equal(TokenService.SysAdminScheme, attr!.AuthenticationSchemes);
            var route = (Microsoft.AspNetCore.Mvc.RouteAttribute)c.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), true).Single();
            Assert.StartsWith("api/sysadmin", route.Template);
        }
        // AllowAnonymous yalnızca giriş ucunda
        var anon = controllers.SelectMany(c => c.GetMethods())
            .Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Any())
            .Select(m => m.DeclaringType!.Name + "." + m.Name).ToList();
        Assert.Equal(new[] { "SysAdminAuthController.Login" }, anon);
    }

    [Fact]
    public void Yeni_tablo_ve_sutunlar_SchemaUpgrade_ile_ayni_adlarda()
    {
        var opts = new DbContextOptionsBuilder<SinavDegerlendirme.Api.Data.AppDbContext>().UseNpgsql("Host=localhost;Database=x").Options;
        using var db = new SinavDegerlendirme.Api.Data.AppDbContext(opts);
        var field = typeof(SinavDegerlendirme.Api.Data.SchemaUpgrade).GetField("Statements", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var sql = string.Join("\n", (string[])field.GetValue(null)!);
        foreach (var type in new[] { typeof(SystemAdmin), typeof(ErrorLog), typeof(SecurityEvent) })
        {
            var et = db.Model.FindEntityType(type)!;
            Assert.Contains($"CREATE TABLE IF NOT EXISTS \"{et.GetTableName()}\"", sql);
            foreach (var p in et.GetProperties())
                Assert.True(sql.Contains($"\"{p.GetColumnName()}\""), $"{et.GetTableName()}.{p.GetColumnName()} SchemaUpgrade'de yok");
        }
        foreach (var col in new[] { "FailedLoginCount", "LockedAt", "PasswordMinLength", "TempPasswordHours", "LockoutThreshold", "ExtraCommonPasswords",
                     "MaintenanceMode", "MaintenanceMessage", "Announcement", "AiEnabled", "FacultyId" })
            Assert.Contains($"\"{col}\"", sql);
    }
}
