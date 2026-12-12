using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly AuditService _audit;   // [ROLLER]
    private readonly SessionGate _gate;     // [SIFRE]

    public AuthController(AppDbContext db, TokenService tokens, AuditService audit, SessionGate gate)
    {
        _gate = gate;
        _db = db;
        _tokens = tokens;
        _audit = audit;
    }

    public static UserInfo ToInfo(User u) => new(u.Id, u.FullName, u.Email, u.StaffNo, u.Title, u.Role, u.MustChangePassword, u.DepartmentId);

    /// <summary>Bölüm adıyla birlikte kullanıcı bilgisi (profil kartında gösterilir).</summary>
    private async Task<UserInfo> InfoAsync(User u)
    {
        var dept = u.DepartmentId == null ? null : await _db.Departments.AsNoTracking().Where(d => d.Id == u.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync();
        return ToInfo(u) with { DepartmentName = dept };
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<LoginResponse> Login(LoginRequest req)
    {
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        // [YONETIM] Kilitli hesap: şifre doğru olsa bile girilemez; kilidi yalnızca sistem yöneticisi açar
        if (user != null && user.IsActive && user.LockedAt != null)
        {
            await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.LoginFailed, email, user.Id, "Kilitli hesaba giriş denemesi");
            throw new ApiException(401, "Hesabınız çok sayıda hatalı giriş denemesi nedeniyle kilitlendi. Kilidin açılması için sistem yöneticisine başvurun.")
            { Code = "ACCOUNT_LOCKED" };
        }
        if (user == null || !user.IsActive || !BCrypt.Net.BCrypt.Verify(req.Password ?? "", user.PasswordHash))
        {
            // [ROLLER] başarısız giriş denemesi denetim kaydına yazılır (şifre asla kaydedilmez)
            var why = user == null ? "Kayıtlı olmayan e-posta" : !user.IsActive ? "Pasif hesap" : "Hatalı şifre";
            await _audit.LogAsync(AuditActions.LoginFailed, "Auth", user?.Id.ToString(), null, new { Email = email }, why,
                user?.DepartmentId, userName: email, userId: user?.Id);
            await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.LoginFailed, email, user?.Id, why);
            // [YONETIM] art arda hatalı girişte hesap kilitlenir (eşik şifre politikasında; 0 = kapalı)
            if (user != null && user.IsActive)
            {
                user.FailedLoginCount++;
                var threshold = PasswordPolicy.Current.LockoutThreshold;
                if (threshold > 0 && user.FailedLoginCount >= threshold)
                {
                    user.LockedAt = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                    await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.AccountLocked, email, user.Id, $"{user.FailedLoginCount} hatalı giriş");
                    throw new ApiException(401, "Çok sayıda hatalı giriş denemesi nedeniyle hesabınız kilitlendi. Kilidin açılması için sistem yöneticisine başvurun.")
                    { Code = "ACCOUNT_LOCKED" };
                }
                await _db.SaveChangesAsync();
            }
            throw new ApiException(401, "E-posta veya şifre hatalı.");
        }
        if (user.FailedLoginCount != 0) { user.FailedLoginCount = 0; await _db.SaveChangesAsync(); }

        // [SIFRE] Geçici şifrenin süresi dolduysa giriş yapılamaz; yeni şifre istenmelidir
        if (PasswordRules.IsTempExpired(user.MustChangePassword, user.TempPasswordExpiresAt, DateTime.UtcNow))
            throw new ApiException(401, "Geçici şifrenizin süresi doldu. Giriş ekranındaki 'Şifremi unuttum' ile yeni şifre isteyin.")
            { Code = "TEMP_PASSWORD_EXPIRED" };

        return new LoginResponse(_tokens.Create(user), await InfoAsync(user));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<UserInfo> Me()
    {
        var user = await _db.Users.FindAsync(User.UserId()) ?? throw new ApiException(401, "Oturum bulunamadı.");
        return await InfoAsync(user);
    }

    /// <summary>Şifre değiştirir ve güncel bilgilerle yeni bir oturum anahtarı döner.</summary>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<LoginResponse> ChangePassword(ChangePasswordRequest req)
    {
        var user = await _db.Users.FindAsync(User.UserId()) ?? throw new ApiException(401, "Oturum bulunamadı.");
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword ?? "", user.PasswordHash))
            throw ApiException.BadRequest("Mevcut şifreniz hatalı.");

        var error = PasswordRules.Validate(req.NewPassword ?? "", user.Email, user.StaffNo);
        if (error != null) throw ApiException.BadRequest(error);
        if (req.NewPassword == req.CurrentPassword)
            throw ApiException.BadRequest("Yeni şifre mevcut şifreyle aynı olamaz.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.MustChangePassword = false;
        user.TempPasswordProtected = null;   // geçici şifre artık geçersiz; yöneticiye gösterilmez
        user.TempPasswordExpiresAt = null;
        user.SessionsValidAfter = DateTime.UtcNow;   // [SIFRE] eski oturumlar kapanır; aşağıdaki yeni anahtar geçerli kalır (iat >= bu an, saniye hassasiyeti)
        await _db.SaveChangesAsync();
        _gate.Invalidate(user.Id);
        await _audit.LogAsync(AuditActions.PasswordChanged, "User", user.Id.ToString(), null, null, null, user.DepartmentId);
        return new LoginResponse(_tokens.Create(user), await InfoAsync(user));
    }

    /// <summary>Şifremi unuttum: yönetici onayına düşen bir talep oluşturur.</summary>
    /// <summary>
    /// [ROLLER] Kullanıcı kendi e-posta adresini (giriş adı) değiştirir. Mevcut şifre doğrulanır, adres başka hesapta kullanılıyorsa
    /// reddedilir; değişiklik denetim kaydına yazılır ve güncel bilgilerle yeni oturum anahtarı döner.
    /// </summary>
    [HttpPut("email")]
    [Authorize]
    public async Task<LoginResponse> ChangeEmail(ChangeEmailRequest req)
    {
        var user = await _db.Users.FindAsync(User.UserId()) ?? throw new ApiException(401, "Oturum bulunamadı.");
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword ?? "", user.PasswordHash))
            throw ApiException.BadRequest("Mevcut şifreniz hatalı.");
        var email = (req.NewEmail ?? "").Trim().ToLowerInvariant();
        if (email.Length > 200 || !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            throw ApiException.BadRequest("Geçerli bir e-posta adresi girin.");
        if (email == user.Email) throw ApiException.BadRequest("Yeni adres mevcut adresinizle aynı.");
        if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id))
            throw new ApiException(409, "Bu e-posta adresi başka bir hesapta kullanılıyor.");
        var before = user.Email;
        user.Email = email;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.UserUpdated, "User", user.Id.ToString(), new { Email = before }, new { Email = email }, "Kullanıcı kendi e-posta adresini değiştirdi", user.DepartmentId);
        return new LoginResponse(_tokens.Create(user), await InfoAsync(user));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<MessageResponse> ForgotPassword(ForgotPasswordRequest req)
    {
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive);
        if (user != null)
        {
            var pending = await _db.PasswordResetRequests.AnyAsync(r => r.UserId == user.Id && r.Status == ResetStatus.Pending);
            if (!pending)
            {
                _db.PasswordResetRequests.Add(new PasswordResetRequest { UserId = user.Id });
                await _db.SaveChangesAsync();
            }
        }
        // Kayıtlı e-postaların tahmin edilmesini önlemek için her durumda aynı mesaj.
        return new MessageResponse("Talebiniz alındı. Yönetici onayladığında size iletilecek geçici şifreyle giriş yapabilirsiniz.");
    }
}
