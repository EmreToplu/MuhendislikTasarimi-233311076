using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Data;

/// <summary>İlk açılışta varsayılan verileri ekler (yalnızca tablolar boşsa).</summary>
public static class Seed
{
    public static SystemSettings DefaultSettings() =>
        new() { Id = 1, MidtermWeight = 40, FinalWeight = 60, MakeupRule = MakeupRule.MakeupReplacesFinal };

    /// <summary>
    /// Sistem ayarları satırını döner; yoksa (ör. veritabanı sıfırlanıp API yeniden başlatılmadıysa) varsayılanla oluşturur.
    /// Dönen kayıt izlenir (değiştirilip kaydedilebilir).
    /// </summary>
    public static async Task<SystemSettings> SettingsAsync(AppDbContext db)
    {
        var s = await db.SystemSettings.OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (s != null) return s;
        s = DefaultSettings();
        db.SystemSettings.Add(s);
        await db.SaveChangesAsync();
        return s;
    }

    public static async Task RunAsync(AppDbContext db, ILogger logger)
    {
        // [ROLLER] Fakülte (taşıma adımı yoksa burada da güvenceye alınır)
        var faculty = await RolesMigration.EnsureFacultyAsync(db);

        // [ROLLER] İlk kurulum (hiç kullanıcı yokken): rastgele geçici şifreler üretilir ve API günlüğüne BİR KEZ yazılır.
        // Mevcut veritabanındaki hesaplara dokunulmaz. Tahmin edilebilir varsayılan şifre kullanılmaz.
        if (!await db.Users.AnyAsync())
        {
            var adminPw = PasswordRules.GenerateTemporaryPassword();
            var demoPw = PasswordRules.GenerateTemporaryPassword();
            var admin = NewUser("Sistem Yöneticisi", "admin@selcuk.edu.tr", "00001", UserRole.Dean, adminPw, faculty.Id);
            var demo = NewUser("Örnek Öğretim Üyesi", "ogretim@selcuk.edu.tr", "12345", UserRole.Instructor, demoPw, faculty.Id);
            demo.Title = "Dr. Öğr. Üyesi";
            db.Users.AddRange(admin, demo);
            logger.LogWarning("""
                ============================================================
                İLK KURULUM — geçici şifreler (yalnızca şimdi bir kez yazılır, ilk girişte değiştirilecek):
                  admin@selcuk.edu.tr   : {AdminPassword}
                  ogretim@selcuk.edu.tr : {DemoPassword}
                Şifreyi kaybederseniz sifre-sifirla.sql dosyasını kullanın.
                ============================================================
                """, adminPw, demoPw);
        }

        // [ROLLER] Dönem kaydı yoktur: kayıtsız dönem varsayılan olarak açıktır (bkz. TermGuard).

        if (!await db.SystemSettings.AnyAsync())
            db.SystemSettings.Add(DefaultSettings());

        if (!await db.GradingSchemes.AnyAsync())
        {
            db.GradingSchemes.Add(new GradingScheme
            {
                Name = "Selçuk Varsayılan (AA–FF, 7 harf)",
                IsActive = true,
                Ranges = new()
                {
                    R("AA", 88, 100, "Mükemmel", 4.0),
                    R("BA", 80, 87, "Çok İyi", 3.5),
                    R("BB", 73, 79, "İyi", 3.0),
                    R("CB", 66, 72, "Orta", 2.5),
                    R("CC", 60, 65, "Yeterli", 2.0),
                    R("DC", 50, 59, "Şartlı Geçer", 1.5),
                    R("FF", 0, 49, "Derste Başarısız", 0.0),
                }
            });
            db.GradingSchemes.Add(new GradingScheme
            {
                Name = "Yaygın 9'lu Mutlak Sistem (DD ve FD dahil)",
                IsActive = false,
                Ranges = new()
                {
                    R("AA", 90, 100, "Mükemmel", 4.0),
                    R("BA", 85, 89, "Pekiyi", 3.5),
                    R("BB", 80, 84, "İyi", 3.0),
                    R("CB", 75, 79, "Orta-İyi", 2.5),
                    R("CC", 70, 74, "Orta", 2.0),
                    R("DC", 65, 69, "Geçer", 1.5),
                    R("DD", 60, 64, "Şartlı Geçer", 1.0),
                    R("FD", 50, 59, "Başarısız", 0.5),
                    R("FF", 0, 49, "Başarısız", 0.0),
                }
            });
        }

        if (!await db.OpticalLayouts.AnyAsync())
            db.OpticalLayouts.Add(new OpticalLayout { Name = "Selçuk Standart Optik Form", IsActive = true, FacultyId = faculty.Id });

        if (!await db.BolognaOutcomes.AnyAsync())
            db.BolognaOutcomes.AddRange(ReadBologna(logger));

        await db.SaveChangesAsync();
        await RuleService.EnsureInitialAsync(db); // [SINAV] sürümlü kuralların ilk sürümü
        await OpticalLayoutService.EnsurePerFacultyAsync(db);   // [YONETIM] her fakültenin optik düzeni
        await EnsureSystemAdminAsync(db, logger);             // [YONETIM] ilk sistem yöneticisi
    }

    /// <summary>
    /// [YONETIM] Hiç sistem yöneticisi yoksa "yonetici" hesabı rastgele geçici şifreyle açılır; şifre API günlüğüne bir kez yazılır.
    /// Şifre kaybolursa yönetim paneli deposundaki yonetici-sifirla.sql kullanılır.
    /// </summary>
    public static async Task EnsureSystemAdminAsync(AppDbContext db, ILogger logger)
    {
        if (await db.SystemAdmins.AnyAsync()) return;
        var pw = PasswordRules.GenerateTemporaryPassword();
        db.SystemAdmins.Add(new SystemAdmin
        {
            Username = "yonetici", FullName = "Sistem Yöneticisi",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw), MustChangePassword = true,
        });
        await db.SaveChangesAsync();
        logger.LogWarning("""
            ============================================================
            YÖNETİM PANELİ — ilk sistem yöneticisi (yalnızca şimdi bir kez yazılır, ilk girişte değiştirilecek):
              kullanıcı adı : yonetici
              geçici şifre  : {Password}
            Şifreyi kaybederseniz yönetim paneli klasöründeki yonetici-sifirla.sql dosyasını kullanın.
            ============================================================
            """, pw);
    }

    private static User NewUser(string name, string email, string staffNo, UserRole role, string password, int facultyId) => new()
    {
        FullName = name,
        Email = email,
        StaffNo = staffNo,
        Role = role,
        FacultyId = facultyId,
        MustChangePassword = true,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
    };

    private static GradeRange R(string letter, int min, int max, string desc, double coef)
        => new() { Letter = letter, Min = min, Max = max, Description = desc, Coefficient = coef };

    /// <summary>Data/Seed/bologna.csv → DersKodu;ÖÇKodu;Açıklama (ilk satır başlık).</summary>
    private static List<BolognaOutcome> ReadBologna(ILogger logger)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "Seed", "bologna.csv");
        var list = new List<BolognaOutcome>();
        if (!File.Exists(path))
        {
            logger.LogWarning("Bologna dosyası bulunamadı: {Path}", path);
            return list;
        }
        foreach (var line in File.ReadAllLines(path).Skip(1))
        {
            var parts = line.Split(';');
            if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[0])) continue;
            list.Add(new BolognaOutcome
            {
                CourseCode = parts[0].Trim().ToUpperInvariant(),
                Code = parts[1].Trim(),
                Description = string.Join(";", parts.Skip(2)).Trim()
            });
        }
        return list;
    }
}
