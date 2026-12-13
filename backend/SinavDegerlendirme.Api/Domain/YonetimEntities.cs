namespace SinavDegerlendirme.Api.Domain;

// [YONETIM] Sistem yönetim paneli varlıkları. Panel ayrı bir uygulamadır (ayrı depo, ayrı adres) ve yalnızca
// /api/sysadmin/* uçlarını kullanır. Sistem yöneticisi hesapları akademik kullanıcılardan (Users) tamamen ayrıdır;
// akademik değerlendirme (sınav, not, rapor, ders ataması) yetkisi yoktur.

/// <summary>Sistem yöneticisi hesabı (yönetim paneline giriş yapar; ana siteye giremez).</summary>
public class SystemAdmin
{
    public int Id { get; set; }
    /// <summary>Giriş adı (küçük harf).</summary>
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool MustChangePassword { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    /// <summary>Bu zamandan önce verilmiş panel oturumları geçersizdir (şifre değişince).</summary>
    public DateTime? SessionsValidAfter { get; set; }
}

/// <summary>Beklenmeyen sunucu hataları (kullanıcının ekranda gördüğü 8 haneli numarayla aranır).</summary>
public class ErrorLog
{
    public long Id { get; set; }
    public string ErrorNo { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int Status { get; set; }
    public string Code { get; set; } = "";
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public int? UserId { get; set; }
    public string Message { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Query { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public string? UserName { get; set; }
    public string? UserRole { get; set; }
    public string? TraceId { get; set; }
}

/// <summary>Güvenlik olayı türleri.</summary>
public enum SecurityEventType
{
    LoginFailed = 0,
    AccountLocked = 1,
    AccountUnlocked = 2,
    Forbidden = 3,
    AdminLoginFailed = 4,
    AdminLogin = 5,
}

/// <summary>Güvenlik olayı (başarısız giriş, kilitlenen hesap, yetkisiz istek). Şifre asla yazılmaz.</summary>
public class SecurityEvent
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public SecurityEventType Type { get; set; }
    /// <summary>İlgili hesap (e-posta ya da yönetici adı).</summary>
    public string Account { get; set; } = "";
    public int? UserId { get; set; }
    public string Ip { get; set; } = "";
    public string Path { get; set; } = "";
    public string Detail { get; set; } = "";
    // Ayrıntı (13.12.2026)
    public string? Method { get; set; }
    public string? Query { get; set; }
    public string? UserAgent { get; set; }
    public string? Referer { get; set; }
    public string? TraceId { get; set; }
    /// <summary>İşlemi yapan oturum (ör. hesabı kilitleyen yönetici, yetkisiz isteği yapan kullanıcı).</summary>
    public string? Actor { get; set; }
    /// <summary>İlgili hesabın adı, rolü ve birimi (sistemde kayıtlıysa).</summary>
    public string? AccountName { get; set; }
    public string? AccountRole { get; set; }
    public string? AccountUnit { get; set; }
    /// <summary>Son 24 saatte aynı hesap ve aynı IP için başarısız giriş sayısı (bu olay dahil).</summary>
    public int? RecentFailuresAccount { get; set; }
    public int? RecentFailuresIp { get; set; }
}
