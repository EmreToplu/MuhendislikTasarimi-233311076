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

    public AuthController(AppDbContext db, TokenService tokens, AuditService audit)
    {
        _db = db;
        _tokens = tokens;
        _audit = audit;
    }

    public static UserInfo ToInfo(User u) => new(u.Id, u.FullName, u.Email, u.StaffNo, u.Title, u.Role, u.MustChangePassword, u.DepartmentId);

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<LoginResponse> Login(LoginRequest req)
    {
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user == null || !user.IsActive || !BCrypt.Net.BCrypt.Verify(req.Password ?? "", user.PasswordHash))
        {
            // [ROLLER] başarısız giriş denemesi denetim kaydına yazılır (şifre asla kaydedilmez)
            var why = user == null ? "Kayıtlı olmayan e-posta" : !user.IsActive ? "Pasif hesap" : "Hatalı şifre";
            await _audit.LogAsync(AuditActions.LoginFailed, "Auth", user?.Id.ToString(), null, new { Email = email }, why,
                user?.DepartmentId, userName: email, userId: user?.Id);
            throw new ApiException(401, "E-posta veya şifre hatalı.");
        }

        return new LoginResponse(_tokens.Create(user), ToInfo(user));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<UserInfo> Me()
    {
        var user = await _db.Users.FindAsync(User.UserId()) ?? throw new ApiException(401, "Oturum bulunamadı.");
        return ToInfo(user);
    }

    /// <summary>Şifre değiştirir ve güncel bilgilerle yeni bir oturum anahtarı döner.</summary>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<LoginResponse> ChangePassword(ChangePasswordRequest req)
    {
        var user = await _db.Users.FindAsync(User.UserId()) ?? throw new ApiException(401, "Oturum bulunamadı.");
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword ?? "", user.PasswordHash))
            throw ApiException.BadRequest("Mevcut şifreniz hatalı.");

        var error = PasswordRules.Validate(req.NewPassword);
        if (error != null) throw ApiException.BadRequest(error);
        if (req.NewPassword == req.CurrentPassword)
            throw ApiException.BadRequest("Yeni şifre mevcut şifreyle aynı olamaz.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.MustChangePassword = false;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.PasswordChanged, "User", user.Id.ToString(), null, null, null, user.DepartmentId);
        return new LoginResponse(_tokens.Create(user), ToInfo(user));
    }

    /// <summary>Şifremi unuttum: yönetici onayına düşen bir talep oluşturur.</summary>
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
