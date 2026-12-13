using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

// [YONETIM] Sistem yönetim paneli uçları (/api/sysadmin/*). Panel ayrı bir uygulamadır; ana sitenin nginx'i bu yolu kapatır.
// Bu uçlar teknik sistem yönetimi içindir: sınav, not, rapor ve ders atamasına dokunmazlar (akademik değerlendirme yetkisi yok).

// =====================================================================================================================
// Kimlik
// =====================================================================================================================
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin/auth")]
public class SysAdminAuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly AuditService _audit;

    public SysAdminAuthController(AppDbContext db, TokenService tokens, AuditService audit)
    {
        _db = db;
        _tokens = tokens;
        _audit = audit;
    }

    public static SysAdminInfo Info(SystemAdmin a) => new(a.Id, a.Username, a.FullName, a.MustChangePassword, a.IsActive, a.CreatedAt, a.LastLoginAt);

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<SysLoginResponse> Login(SysLoginRequest req)
    {
        var name = (req.Username ?? "").Trim().ToLowerInvariant();
        var a = await _db.SystemAdmins.FirstOrDefaultAsync(x => x.Username == name);
        if (a == null || !a.IsActive || !BCrypt.Net.BCrypt.Verify(req.Password ?? "", a.PasswordHash))
        {
            await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.AdminLoginFailed, name, null,
                a == null ? "Kayıtlı olmayan yönetici adı" : !a.IsActive ? "Pasif yönetici hesabı" : "Hatalı şifre");
            throw new ApiException(401, "Kullanıcı adı veya şifre hatalı.");
        }
        a.LastLoginAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.AdminLogin, name, null, "Yönetim paneline giriş");
        return new SysLoginResponse(_tokens.CreateSysAdmin(a), Info(a));
    }

    [HttpGet("me")]
    public async Task<SysAdminInfo> Me()
    {
        var a = await _db.SystemAdmins.FindAsync(User.SysAdminId()) ?? throw new ApiException(401, "Yönetici oturumu bulunamadı.");
        return Info(a);
    }

    [HttpPost("change-password")]
    public async Task<SysLoginResponse> ChangePassword(SysChangePasswordRequest req)
    {
        var a = await _db.SystemAdmins.FindAsync(User.SysAdminId()) ?? throw new ApiException(401, "Yönetici oturumu bulunamadı.");
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword ?? "", a.PasswordHash)) throw ApiException.BadRequest("Mevcut şifreniz hatalı.");
        var err = PasswordRules.Validate(req.NewPassword ?? "", a.Username);
        if (err != null) throw ApiException.BadRequest(err);
        if (req.NewPassword == req.CurrentPassword) throw ApiException.BadRequest("Yeni şifre mevcut şifreyle aynı olamaz.");
        a.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        a.MustChangePassword = false;
        a.SessionsValidAfter = DateTime.UtcNow;   // eski panel oturumları kapanır (saniye hassasiyeti, ana sitedeki gibi)
        await _db.SaveChangesAsync();
        await _audit.LogAsync("SysAdminPasswordChanged", "SystemAdmin", a.Id.ToString(), null, null, null);
        return new SysLoginResponse(_tokens.CreateSysAdmin(a), Info(a));
    }
}

// =====================================================================================================================
// Yönetici hesapları, genel bakış, kullanıcılar, şifre talepleri
// =====================================================================================================================
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin")]
public class SysAdminController : ControllerBase
{
    public static readonly DateTime StartedAt = DateTime.UtcNow;
    public const string Version = "2026.12.12";

    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly SessionGate _gate;
    private readonly BackupService _backups;
    private readonly BolognaSyncJobs _jobs;
    private readonly IDataProtector _tempPw;

    public SysAdminController(AppDbContext db, AuditService audit, SessionGate gate, BackupService backups, BolognaSyncJobs jobs, IDataProtectionProvider dp)
    {
        _db = db;
        _audit = audit;
        _gate = gate;
        _backups = backups;
        _jobs = jobs;
        _tempPw = dp.CreateProtector("SinavDegerlendirme.TempPasswords.v1");   // AdminController ile aynı amaç
    }

    // ------------------------------------------------------------- Yönetici hesapları
    [HttpGet("admins")]
    public async Task<List<SysAdminInfo>> Admins() =>
        (await _db.SystemAdmins.AsNoTracking().OrderBy(a => a.Username).ToListAsync()).Select(SysAdminAuthController.Info).ToList();

    [HttpPost("admins")]
    public async Task<SysTempPasswordDto> CreateAdmin(SysCreateAdminRequest req)
    {
        var name = (req.Username ?? "").Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9._-]{3,50}$"))
            throw ApiException.BadRequest("Kullanıcı adı 3–50 karakter olmalı; yalnızca küçük harf, rakam, nokta, alt çizgi ve tire içerebilir.");
        if (await _db.SystemAdmins.AnyAsync(a => a.Username == name)) throw new ApiException(409, "Bu kullanıcı adı kullanılıyor.");
        var pw = PasswordRules.GenerateTemporaryPassword();
        var a = new SystemAdmin { Username = name, FullName = (req.FullName ?? "").Trim(), PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw) };
        _db.SystemAdmins.Add(a);
        await _db.SaveChangesAsync();
        await _audit.LogAsync("SysAdminCreated", "SystemAdmin", a.Id.ToString(), null, new { a.Username, a.FullName }, null);
        return new SysTempPasswordDto(pw, null);
    }

    [HttpPost("admins/{id:int}/active")]
    public async Task<SysAdminInfo> SetAdminActive(int id, SysActiveRequest req)
    {
        var a = await _db.SystemAdmins.FindAsync(id) ?? throw ApiException.NotFound("Yönetici bulunamadı.");
        if (a.Id == User.SysAdminId() && !req.Active) throw ApiException.BadRequest("Kendi hesabınızı pasife alamazsınız.");
        if (!req.Active && !await _db.SystemAdmins.AnyAsync(x => x.Id != id && x.IsActive))
            throw ApiException.BadRequest("En az bir etkin sistem yöneticisi kalmalıdır.");
        a.IsActive = req.Active;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(req.Active ? "SysAdminActivated" : "SysAdminDeactivated", "SystemAdmin", id.ToString(), null, new { a.Username }, null);
        return SysAdminAuthController.Info(a);
    }

    [HttpPost("admins/{id:int}/reset-password")]
    public async Task<SysTempPasswordDto> ResetAdminPassword(int id)
    {
        var a = await _db.SystemAdmins.FindAsync(id) ?? throw ApiException.NotFound("Yönetici bulunamadı.");
        if (a.Id == User.SysAdminId()) throw ApiException.BadRequest("Kendi şifrenizi Şifre değiştir ekranından değiştirin.");
        var pw = PasswordRules.GenerateTemporaryPassword();
        a.PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw);
        a.MustChangePassword = true;
        a.SessionsValidAfter = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("SysAdminPasswordReset", "SystemAdmin", id.ToString(), null, new { a.Username }, null);
        return new SysTempPasswordDto(pw, null);
    }

    // ------------------------------------------------------------- Genel bakış
    [HttpGet("overview")]
    public async Task<SysOverviewDto> Overview()
    {
        var since = DateTime.UtcNow.AddHours(-24);
        return new SysOverviewDto(await HealthAsync(), new SysCountsDto(
                await _db.Users.CountAsync(), await _db.Users.CountAsync(u => u.IsActive), await _db.Faculties.CountAsync(),
                await _db.Departments.CountAsync(), await _db.Courses.CountAsync(), await _db.Exams.CountAsync()),
            new SysPendingDto(
                await _db.PasswordResetRequests.CountAsync(r => r.Status == ResetStatus.Pending),
                await _db.Users.CountAsync(u => u.LockedAt != null),
                _jobs.All().Count(j => j.Status.State == "Failed"),
                await _db.ErrorLogs.CountAsync(e => e.At >= since),
                await _db.SecurityEvents.CountAsync(e => e.At >= since && e.Type != SecurityEventType.AdminLogin),
                await _db.AiRequestLogs.CountAsync(l => l.At >= since && !l.Success)));
    }

    private async Task<SysHealthDto> HealthAsync()
    {
        bool dbOk = true; string? dbErr = null; long? dbSize = null;
        try
        {
            dbSize = await _db.Database.SqlQueryRaw<long>("""SELECT pg_database_size(current_database()) AS "Value" """).SingleAsync();
        }
        catch (Exception ex) { dbOk = false; dbErr = ex.Message; }

        long? free = null, total = null;
        try
        {
            var dir = Directory.Exists(_backups.Directory) ? _backups.Directory : AppContext.BaseDirectory;
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)) ?? "/");
            free = drive.AvailableFreeSpace; total = drive.TotalSize;
        }
        catch { }

        var reason = await _backups.UnavailableReasonAsync();
        DateTime? last = null;
        if (Directory.Exists(_backups.Directory))
            last = new DirectoryInfo(_backups.Directory).EnumerateFiles("*.dump").Where(f => BackupLogic.IsBackupName(f.Name))
                .Select(f => (DateTime?)DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc)).OrderByDescending(d => d).FirstOrDefault();
        var hours = last == null ? (double?)null : Math.Round((DateTime.UtcNow - last.Value).TotalHours, 1);
        var settings = await Seed.SettingsAsync(_db);
        var stale = last == null || hours > Math.Max(36, settings.BackupIntervalHours * 1.5);
        return new SysHealthDto(dbOk, dbErr, dbSize, free, total, reason == null, reason, last, hours, stale, Version, StartedAt, settings.MaintenanceMode);
    }

    // ------------------------------------------------------------- Kullanıcılar (bütün roller)
    /// <summary>Kullanıcıları DTO'ya çevirir (fakülte ve bölüm adları ayrı sorguyla, bellekte eşlenir).</summary>
    private async Task<List<SysUserDto>> ToDtosAsync(List<User> users)
    {
        var deptIds = users.Where(u => u.DepartmentId != null).Select(u => u.DepartmentId!.Value).Distinct().ToList();
        var depts = await _db.Departments.AsNoTracking().Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => new { d.Name, d.FacultyId });
        var facs = await _db.Faculties.AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Name);
        return users.Select(u =>
        {
            var d = u.DepartmentId != null && depts.TryGetValue(u.DepartmentId.Value, out var dd) ? dd : null;
            var fid = u.FacultyId ?? d?.FacultyId;
            return new SysUserDto(u.Id, u.FullName, u.Title, u.Email, u.StaffNo, u.Role, fid, fid != null && facs.TryGetValue(fid.Value, out var fn) ? fn : null,
                u.DepartmentId, d?.Name, u.IsActive, u.LockedAt != null, u.LockedAt, u.FailedLoginCount, u.MustChangePassword,
                u.TempPasswordProtected != null, u.TempPasswordExpiresAt, u.CreatedAt, u.Role == UserRole.DepartmentHead);
        }).ToList();
    }

    /// <summary>status: active | inactive | locked | temp</summary>
    [HttpGet("users")]
    public async Task<SysPage<SysUserDto>> Users([FromQuery] string? q, [FromQuery] UserRole? role, [FromQuery] int? facultyId,
        [FromQuery] int? departmentId, [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var query = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLower();
            query = query.Where(u => u.FullName.ToLower().Contains(t) || u.Email.ToLower().Contains(t) || u.StaffNo.ToLower().Contains(t));
        }
        if (role != null) query = query.Where(u => u.Role == role);
        if (facultyId != null)
            query = query.Where(u => u.FacultyId == facultyId || _db.Departments.Any(d => d.Id == u.DepartmentId && d.FacultyId == facultyId));
        if (departmentId != null) query = query.Where(u => u.DepartmentId == departmentId);
        query = status switch
        {
            "active" => query.Where(u => u.IsActive),
            "inactive" => query.Where(u => !u.IsActive),
            "locked" => query.Where(u => u.LockedAt != null),
            "temp" => query.Where(u => u.MustChangePassword),
            _ => query,
        };
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);
        var total = await query.CountAsync();
        var items = await ToDtosAsync(await query.OrderBy(u => u.FullName).ThenBy(u => u.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync());
        return new SysPage<SysUserDto>(items, total, page, pageSize);
    }

    private async Task<SysUserDto> UserDtoAsync(int id) => (await ToDtosAsync(new() { await _db.Users.AsNoTracking().FirstAsync(u => u.Id == id) }))[0];

    private async Task<(int? FacultyId, int? DepartmentId)> ValidateUserAsync(SysSaveUserRequest req, User? existing)
    {
        if (string.IsNullOrWhiteSpace(req.FullName)) throw ApiException.BadRequest("Ad soyad zorunludur.");
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) throw ApiException.BadRequest("Geçerli bir e-posta adresi girin.");
        if (string.IsNullOrWhiteSpace(req.StaffNo)) throw ApiException.BadRequest("Personel numarası zorunludur.");
        if (await _db.Users.AnyAsync(u => u.Email == email && (existing == null || u.Id != existing.Id)))
            throw new ApiException(409, "Bu e-posta adresi başka bir hesapta kullanılıyor.");

        // Bölüm başkanlığı ilgili fakültenin dekanının yetkisindedir; panel başkan atayamaz ve başkanın rolünü/bölümünü değiştiremez.
        if (req.Role == UserRole.DepartmentHead && existing?.Role != UserRole.DepartmentHead)
            throw ApiException.Forbidden("Bölüm başkanını ilgili fakültenin dekanı atar (Dekanlık Yönetimi > Bölümler).");
        if (existing?.Role == UserRole.DepartmentHead && (req.Role != UserRole.DepartmentHead || req.DepartmentId != existing.DepartmentId))
            throw ApiException.Forbidden("Bölüm başkanının rolünü ve bölümünü ilgili fakültenin dekanı değiştirir.");
        if (!Enum.IsDefined(req.Role) || (int)req.Role == 1) throw ApiException.BadRequest("Geçersiz rol.");

        if (req.Role == UserRole.Dean)
        {
            if (req.FacultyId == null || !await _db.Faculties.AnyAsync(f => f.Id == req.FacultyId))
                throw ApiException.BadRequest("Dekan hesabı için fakülte seçin.");
            return (req.FacultyId, null);
        }
        if (req.FacultyId == null && existing == null) throw ApiException.BadRequest("Önce fakülte seçin.");
        var dept = req.DepartmentId == null ? null : await _db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == req.DepartmentId);
        if (dept == null) throw ApiException.BadRequest("Bölüm seçin.");
        if (req.FacultyId != null && dept.FacultyId != req.FacultyId) throw ApiException.BadRequest("Seçilen bölüm bu fakülteye ait değil.");
        return (dept.FacultyId, dept.Id);
    }

    [HttpPost("users")]
    public async Task<SysCreateUserResult> CreateUser(SysSaveUserRequest req)
    {
        var (fid, did) = await ValidateUserAsync(req, null);
        var pw = PasswordRules.GenerateTemporaryPassword();
        var u = new User
        {
            FullName = req.FullName!.Trim(), Title = (req.Title ?? "").Trim(), Email = req.Email!.Trim().ToLowerInvariant(), StaffNo = req.StaffNo!.Trim(),
            Role = req.Role, FacultyId = fid, DepartmentId = did, PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw), MustChangePassword = true,
            TempPasswordProtected = _tempPw.Protect(pw), TempPasswordExpiresAt = PasswordRules.NewTempExpiry(),
        };
        _db.Users.Add(u);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.UserCreated, "User", u.Id.ToString(), null,
            new { u.FullName, u.Email, u.StaffNo, Role = u.Role.ToString(), u.FacultyId, u.DepartmentId }, "Yönetim panelinden", did);
        return new SysCreateUserResult(await UserDtoAsync(u.Id), pw, u.TempPasswordExpiresAt);
    }

    [HttpPut("users/{id:int}")]
    public async Task<SysUserDto> UpdateUser(int id, SysSaveUserRequest req)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        var (fid, did) = await ValidateUserAsync(req, u);
        var before = new { u.FullName, u.Title, u.Email, u.StaffNo, Role = u.Role.ToString(), u.FacultyId, u.DepartmentId };
        u.FullName = req.FullName!.Trim();
        u.Title = (req.Title ?? "").Trim();
        u.Email = req.Email!.Trim().ToLowerInvariant();
        u.StaffNo = req.StaffNo!.Trim();
        var roleChanged = u.Role != req.Role;
        u.Role = req.Role;
        u.FacultyId = fid;
        u.DepartmentId = did;
        // Asistan hesap derste sorumlu olamaz; rol değişince dersteki rol kayıtları uyumlu hâle getirilir
        if (roleChanged && req.Role == UserRole.Assistant)
            await _db.CourseInstructors.Where(ci => ci.UserId == id && ci.Role == CourseRole.Responsible)
                .ExecuteUpdateAsync(x => x.SetProperty(ci => ci.Role, CourseRole.Assistant));
        if (roleChanged) u.SessionsValidAfter = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _gate.Invalidate(id);
        await _audit.LogAsync(AuditActions.UserUpdated, "User", id.ToString(), before,
            new { u.FullName, u.Title, u.Email, u.StaffNo, Role = u.Role.ToString(), u.FacultyId, u.DepartmentId }, "Yönetim panelinden", did);
        return await UserDtoAsync(id);
    }

    [HttpPost("users/{id:int}/active")]
    public async Task<SysUserDto> SetUserActive(int id, SysActiveRequest req)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        u.IsActive = req.Active;
        if (!req.Active) u.SessionsValidAfter = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _gate.Invalidate(id);
        await _audit.LogAsync(req.Active ? "UserActivated" : "UserDeactivated", "User", id.ToString(), null, new { u.Email }, "Yönetim panelinden", u.DepartmentId);
        return await UserDtoAsync(id);
    }

    private async Task<SysCreateUserResult> NewTempPasswordAsync(User u, string reason, string action = "TempPasswordReset")
    {
        var pw = PasswordRules.GenerateTemporaryPassword();
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw);
        u.MustChangePassword = true;
        u.TempPasswordProtected = _tempPw.Protect(pw);
        u.TempPasswordExpiresAt = PasswordRules.NewTempExpiry();
        u.SessionsValidAfter = DateTime.UtcNow;
        u.LockedAt = null;
        u.FailedLoginCount = 0;
        foreach (var r in await _db.PasswordResetRequests.Where(r => r.UserId == u.Id && r.Status == ResetStatus.Pending).ToListAsync())
        {
            r.Status = ResetStatus.Approved;
            r.ResolvedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        _gate.Invalidate(u.Id);
        await _audit.LogAsync(action, "User", u.Id.ToString(), null, new { u.Email }, reason, u.DepartmentId);
        return new SysCreateUserResult(await UserDtoAsync(u.Id), pw, u.TempPasswordExpiresAt);
    }

    [HttpPost("users/{id:int}/reset-password")]
    public async Task<SysCreateUserResult> ResetUserPassword(int id)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        return await NewTempPasswordAsync(u, "Yönetim panelinden yeni geçici şifre");
    }

    [HttpGet("users/{id:int}/temp-password")]
    public async Task<SysTempPasswordDto> TempPassword(int id)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        if (u.TempPasswordProtected == null || !u.MustChangePassword) throw ApiException.NotFound("Bu hesap için bekleyen geçici şifre yok.");
        if (PasswordRules.IsTempExpired(u.MustChangePassword, u.TempPasswordExpiresAt, DateTime.UtcNow))
            throw new ApiException(410, "Geçici şifrenin süresi doldu, yeni geçici şifre üretin.") { Code = "TEMP_PASSWORD_EXPIRED" };
        await _audit.LogAsync("TempPasswordViewed", "User", id.ToString(), null, null, "Yönetim panelinden", u.DepartmentId);
        return new SysTempPasswordDto(_tempPw.Unprotect(u.TempPasswordProtected), u.TempPasswordExpiresAt);
    }

    [HttpPost("users/{id:int}/unlock")]
    public async Task<SysUserDto> Unlock(int id)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        u.LockedAt = null;
        u.FailedLoginCount = 0;
        await _db.SaveChangesAsync();
        await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.AccountUnlocked, u.Email, u.Id, "Kilit yönetim panelinden açıldı");
        await _audit.LogAsync("AccountUnlocked", "User", id.ToString(), null, new { u.Email }, null, u.DepartmentId);
        return await UserDtoAsync(id);
    }

    [HttpPost("users/{id:int}/lock")]
    public async Task<SysUserDto> Lock(int id)
    {
        var u = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        u.LockedAt = DateTime.UtcNow;
        u.SessionsValidAfter = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _gate.Invalidate(id);
        await SecurityLog.WriteAsync(_db, HttpContext, SecurityEventType.AccountLocked, u.Email, u.Id, "Yönetim panelinden kilitlendi");
        await _audit.LogAsync("AccountLocked", "User", id.ToString(), null, new { u.Email }, null, u.DepartmentId);
        return await UserDtoAsync(id);
    }

    // ------------------------------------------------------------- Dekan ve bölüm başkanı şifre talepleri
    [HttpGet("password-requests")]
    public async Task<List<SysPasswordRequestDto>> PasswordRequests([FromQuery] ResetStatus status = ResetStatus.Pending)
    {
        var rows = await _db.PasswordResetRequests.AsNoTracking()
            .Where(r => r.Status == status)
            .OrderByDescending(r => r.CreatedAt).Take(300)
            .Select(r => new { r.Id, r.UserId, r.User.FullName, r.User.Title, r.User.Email, r.User.Role, r.User.FacultyId, r.User.DepartmentId, r.Status, r.CreatedAt, r.ResolvedAt })
            .ToListAsync();
        var depts = await _db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => new { d.Name, d.FacultyId });
        var facs = await _db.Faculties.AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Name);
        return rows.Select(r =>
        {
            var fid = r.FacultyId ?? (r.DepartmentId != null && depts.TryGetValue(r.DepartmentId.Value, out var dd) ? dd.FacultyId : (int?)null);
            return new SysPasswordRequestDto(r.Id, r.UserId, string.IsNullOrWhiteSpace(r.Title) ? r.FullName : $"{r.Title} {r.FullName}", r.Email, r.Role,
                fid != null && facs.TryGetValue(fid.Value, out var fn) ? fn : null,
                r.DepartmentId != null && depts.TryGetValue(r.DepartmentId.Value, out var d) ? d.Name : null,
                r.Status, r.CreatedAt, r.ResolvedAt);
        }).ToList();
    }

    private async Task<PasswordResetRequest> PendingRequestAsync(int id)
    {
        var r = await _db.PasswordResetRequests.Include(x => x.User).FirstOrDefaultAsync(x => x.Id == id)
                ?? throw ApiException.NotFound("Talep bulunamadı.");
        if (r.Status != ResetStatus.Pending) throw ApiException.BadRequest("Bu talep zaten sonuçlandırılmış.");
        return r;
    }

    [HttpPost("password-requests/{id:int}/approve")]
    public async Task<SysCreateUserResult> ApproveRequest(int id)
    {
        var r = await PendingRequestAsync(id);
        return await NewTempPasswordAsync(r.User, "Şifre sıfırlama talebi onaylandı (yönetim paneli)", AuditActions.PasswordResetApproved);
    }

    [HttpPost("password-requests/{id:int}/reject")]
    public async Task<IActionResult> RejectRequest(int id)
    {
        var r = await PendingRequestAsync(id);
        r.Status = ResetStatus.Rejected;
        r.ResolvedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.PasswordResetRejected, "User", r.UserId.ToString(), null, new { r.User.Email }, "Yönetim paneli", r.User.DepartmentId);
        return NoContent();
    }
}

// =====================================================================================================================
// Kurum yapısı ve sistem ayarları
// =====================================================================================================================
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin")]
public class SysAdminSettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly OpticalLayoutService _optical;
    private readonly SessionGate _gate;

    public SysAdminSettingsController(AppDbContext db, AuditService audit, OpticalLayoutService optical, SessionGate gate)
    {
        _db = db;
        _audit = audit;
        _optical = optical;
        _gate = gate;
    }

    // ------------------------------------------------------------- Fakülteler
    [HttpGet("faculties")]
    public async Task<List<SysFacultyDto>> Faculties()
    {
        var faculties = await _db.Faculties.AsNoTracking().OrderBy(f => f.Name).ToListAsync();
        var depts = await _db.Departments.AsNoTracking().Select(d => new { d.Id, d.FacultyId }).ToListAsync();
        var users = await _db.Users.AsNoTracking().Select(u => new { u.Id, u.FacultyId, u.DepartmentId, u.Role, u.FullName, u.Title, u.IsActive }).ToListAsync();
        var courses = await _db.Courses.AsNoTracking().Where(c => c.DepartmentId != null).Select(c => c.DepartmentId!.Value).ToListAsync();
        var deptFac = depts.ToDictionary(d => d.Id, d => d.FacultyId);
        int? FacOf(int? f, int? d) => f ?? (d != null && deptFac.TryGetValue(d.Value, out var x) ? x : null);
        return faculties.Select(f => new SysFacultyDto(f.Id, f.Name, f.Code, f.IsActive, f.AiEnabled,
            depts.Count(d => d.FacultyId == f.Id),
            users.Count(u => FacOf(u.FacultyId, u.DepartmentId) == f.Id),
            courses.Count(c => deptFac.TryGetValue(c, out var x) && x == f.Id),
            string.Join(", ", users.Where(u => u.Role == UserRole.Dean && u.IsActive && u.FacultyId == f.Id)
                .Select(u => string.IsNullOrWhiteSpace(u.Title) ? u.FullName : $"{u.Title} {u.FullName}")),
            users.Where(u => u.Role == UserRole.Dean && u.IsActive && u.FacultyId == f.Id).Select(u => (int?)u.Id).FirstOrDefault(),
            f.BolognaSyncedAt)).ToList();
    }

    [HttpPost("faculties")]
    public async Task<SysFacultyDto> CreateFaculty(SysSaveFacultyRequest req)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length < 3) throw ApiException.BadRequest("Fakülte adı zorunludur.");
        if (await _db.Faculties.AnyAsync(f => f.Name.ToLower() == name.ToLower())) throw new ApiException(409, "Bu adla kayıtlı bir fakülte var.");
        var f = new Faculty { Name = name };   // kısa kod 14.12.2026 kaldırıldı (hiçbir işte kullanılmıyordu)
        _db.Faculties.Add(f);
        await _db.SaveChangesAsync();
        await OpticalLayoutService.EnsurePerFacultyAsync(_db);   // yeni fakülteye varsayılan optik düzen
        await _audit.LogAsync("FacultyCreated", "Faculty", f.Id.ToString(), null, new { f.Name }, null);
        return (await Faculties()).First(x => x.Id == f.Id);
    }

    [HttpPut("faculties/{id:int}")]
    public async Task<SysFacultyDto> UpdateFaculty(int id, SysSaveFacultyRequest req)
    {
        var f = await _db.Faculties.FindAsync(id) ?? throw ApiException.NotFound("Fakülte bulunamadı.");
        var name = (req.Name ?? "").Trim();
        if (name.Length < 3) throw ApiException.BadRequest("Fakülte adı zorunludur.");
        if (await _db.Faculties.AnyAsync(x => x.Id != id && x.Name.ToLower() == name.ToLower())) throw new ApiException(409, "Bu adla kayıtlı bir fakülte var.");
        var before = new { f.Name };
        f.Name = name;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("FacultyUpdated", "Faculty", id.ToString(), before, new { f.Name }, null);
        return (await Faculties()).First(x => x.Id == id);
    }

    [HttpPost("faculties/{id:int}/active")]
    public async Task<SysFacultyDto> SetFacultyActive(int id, SysActiveRequest req)
    {
        var f = await _db.Faculties.FindAsync(id) ?? throw ApiException.NotFound("Fakülte bulunamadı.");
        f.IsActive = req.Active;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(req.Active ? "FacultyActivated" : "FacultyDeactivated", "Faculty", id.ToString(), null, new { f.Name }, null);
        return (await Faculties()).First(x => x.Id == id);
    }

    /// <summary>Fakültenin dekanı olabilecek kişiler: fakültedeki etkin hesaplar (bölüm başkanları hariç) ve mevcut dekan(lar).</summary>
    [HttpGet("faculties/{id:int}/dean-candidates")]
    public async Task<List<SysDeanCandidateDto>> DeanCandidates(int id)
    {
        var deptIds = await _db.Departments.Where(d => d.FacultyId == id).Select(d => d.Id).ToListAsync();
        var rows = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Role != UserRole.DepartmentHead
                && (u.FacultyId == id || (u.DepartmentId != null && deptIds.Contains(u.DepartmentId.Value))))
            .OrderBy(u => u.FullName).ToListAsync();
        var names = await _db.Departments.AsNoTracking().Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name);
        return rows.Select(u => new SysDeanCandidateDto(u.Id, u.DisplayName, u.Email, SysAdminAiController.RoleName(u.Role),
            u.DepartmentId != null && names.TryGetValue(u.DepartmentId.Value, out var n) ? n : null)).ToList();
    }

    /// <summary>
    /// Fakültenin dekanını değiştirir. Seçilen kişi Dekan olur (bölümü korunur; ders veriyorsa Ders Panosu'nu kullanmaya devam eder).
    /// Önceki dekan bir bölümdeyse Öğretim Elemanı olur, bölümü yoksa hesabı pasife alınır. UserId null: fakültenin dekanı kaldırılır.
    /// </summary>
    [HttpPut("faculties/{id:int}/dean")]
    public async Task<SysFacultyDto> SetDean(int id, SysSetDeanRequest req)
    {
        var f = await _db.Faculties.FindAsync(id) ?? throw ApiException.NotFound("Fakülte bulunamadı.");
        User? next = null;
        if (req.UserId != null)
        {
            next = await _db.Users.FindAsync(req.UserId.Value) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
            if (!next.IsActive) throw ApiException.BadRequest("Pasif bir hesap dekan yapılamaz.");
            if (next.Role == UserRole.DepartmentHead)
                throw ApiException.BadRequest("Bölüm başkanı dekan yapılamaz; önce başkanlığı fakültenin dekanı başka birine devretmelidir.");
            var inFaculty = next.FacultyId == id || (next.DepartmentId != null && await _db.Departments.AnyAsync(d => d.Id == next.DepartmentId && d.FacultyId == id));
            if (!inFaculty && next.Role != UserRole.Dean) throw ApiException.BadRequest("Dekan yalnızca bu fakültedeki hesaplar arasından seçilebilir.");
        }
        var olds = await _db.Users.Where(u => u.Role == UserRole.Dean && u.FacultyId == id && (next == null || u.Id != next.Id)).ToListAsync();
        foreach (var o in olds)
        {
            if (o.DepartmentId != null) o.Role = UserRole.Instructor;
            else o.IsActive = false;
            o.SessionsValidAfter = DateTime.UtcNow;
            _gate.Invalidate(o.Id);
            await _audit.LogAsync(AuditActions.UserUpdated, "User", o.Id.ToString(), new { Role = "Dean" },
                new { Role = o.IsActive ? "Instructor" : "Dean (pasif)" }, $"{f.Name} dekanlığı devredildi", o.DepartmentId);
        }
        if (next != null && (next.Role != UserRole.Dean || next.FacultyId != id))
        {
            var before = next.Role.ToString();
            next.Role = UserRole.Dean;
            next.FacultyId = id;
            next.SessionsValidAfter = DateTime.UtcNow;
            // asistan olarak atandığı dersler aynen kalır; dekan dersin sorumlusu da olabilir
            _gate.Invalidate(next.Id);
            await _audit.LogAsync(AuditActions.UserUpdated, "User", next.Id.ToString(), new { Role = before }, new { Role = "Dean", FacultyId = id },
                $"{f.Name} dekanı atandı", next.DepartmentId);
        }
        await _db.SaveChangesAsync();
        return (await Faculties()).First(x => x.Id == id);
    }

    [HttpGet("departments")]
    public async Task<List<SysDepartmentDto>> Departments([FromQuery] int? facultyId)
    {
        var rows = await _db.Departments.AsNoTracking().Include(d => d.Faculty)
            .Where(d => facultyId == null || d.FacultyId == facultyId).OrderBy(d => d.Faculty.Name).ThenBy(d => d.Name).ToListAsync();
        var heads = rows.Where(d => d.HeadUserId != null).Select(d => d.HeadUserId!.Value).ToList();
        var headNames = await _db.Users.AsNoTracking().Where(u => heads.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        var userCounts = await _db.Users.AsNoTracking().Where(u => u.DepartmentId != null).GroupBy(u => u.DepartmentId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var courseCounts = await _db.Courses.AsNoTracking().Where(c => c.DepartmentId != null).GroupBy(c => c.DepartmentId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return rows.Select(d => new SysDepartmentDto(d.Id, d.FacultyId, d.Faculty.Name, d.Name, d.Code,
            d.HeadUserId != null && headNames.TryGetValue(d.HeadUserId.Value, out var h) ? h : null, d.IsActive, d.AiEnabled,
            userCounts.GetValueOrDefault(d.Id), courseCounts.GetValueOrDefault(d.Id))).ToList();
    }

    [HttpPost("departments/{id:int}/active")]
    public async Task<IActionResult> SetDepartmentActive(int id, SysActiveRequest req)
    {
        var d = await _db.Departments.FindAsync(id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        d.IsActive = req.Active;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", id.ToString(), null, new { d.IsActive }, "Yönetim panelinden", id);
        return NoContent();
    }

    // ------------------------------------------------------------- Şifre politikası
    private static SysPasswordPolicyDto PolicyDto(SystemSettings s) =>
        new(s.PasswordMinLength, s.TempPasswordHours, s.LockoutThreshold, s.ExtraCommonPasswords ?? "", PasswordRules.BuiltInCommonCount);

    [HttpGet("password-policy")]
    public async Task<SysPasswordPolicyDto> GetPolicy() => PolicyDto(await Seed.SettingsAsync(_db));

    [HttpPut("password-policy")]
    public async Task<SysPasswordPolicyDto> SavePolicy(SysPasswordPolicyDto req)
    {
        var err = PasswordPolicy.Check(req.MinLength, req.TempPasswordHours, req.LockoutThreshold);
        if (err != null) throw ApiException.BadRequest(err);
        var extra = string.Join("\n", (req.ExtraCommonPasswords ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant()).Distinct().Take(5000));
        var s = await Seed.SettingsAsync(_db);
        var before = PolicyDto(s);
        s.PasswordMinLength = req.MinLength;
        s.TempPasswordHours = req.TempPasswordHours;
        s.LockoutThreshold = req.LockoutThreshold;
        s.ExtraCommonPasswords = extra;
        await _db.SaveChangesAsync();
        SystemSettingsCache.Apply(s);
        await _audit.LogAsync("PasswordPolicyChanged", "SystemSettings", "1",
            new { before.MinLength, before.TempPasswordHours, before.LockoutThreshold, ExtraCount = before.ExtraCommonPasswords.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length },
            new { s.PasswordMinLength, s.TempPasswordHours, s.LockoutThreshold, ExtraCount = extra.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length }, null);
        return PolicyDto(s);
    }

    // ------------------------------------------------------------- Bakım modu ve duyuru
    [HttpGet("maintenance")]
    public async Task<SysMaintenanceDto> GetMaintenance()
    {
        var s = await Seed.SettingsAsync(_db);
        return new SysMaintenanceDto(s.MaintenanceMode, s.MaintenanceMessage ?? "", s.Announcement ?? "");
    }

    [HttpPut("maintenance")]
    public async Task<SysMaintenanceDto> SaveMaintenance(SysMaintenanceDto req)
    {
        if ((req.MaintenanceMessage ?? "").Length > 500 || (req.Announcement ?? "").Length > 500)
            throw ApiException.BadRequest("Mesaj en çok 500 karakter olabilir.");
        var s = await Seed.SettingsAsync(_db);
        var before = new { s.MaintenanceMode, s.MaintenanceMessage, s.Announcement };
        s.MaintenanceMode = req.MaintenanceMode;
        s.MaintenanceMessage = (req.MaintenanceMessage ?? "").Trim();
        s.Announcement = (req.Announcement ?? "").Trim();
        await _db.SaveChangesAsync();
        SystemSettingsCache.Apply(s);
        await _audit.LogAsync("MaintenanceChanged", "SystemSettings", "1", before, new { s.MaintenanceMode, s.MaintenanceMessage, s.Announcement }, null);
        return new SysMaintenanceDto(s.MaintenanceMode, s.MaintenanceMessage, s.Announcement);
    }

    // ------------------------------------------------------------- Optik form ayarları (bütün fakülteler)
    [HttpGet("optical-layouts")]
    public Task<List<OpticalLayout>> Layouts([FromQuery] int? facultyId) => _optical.ListAsync(facultyId);

    [HttpPost("optical-layouts")]
    public async Task<OpticalLayout> CreateLayout([FromQuery] int facultyId, OpticalLayout req)
    {
        var l = await _optical.CreateAsync(facultyId, req);
        await _audit.LogAsync("OpticalLayoutCreated", "OpticalLayout", l.Id.ToString(), null, new { l.Name, l.FacultyId }, "Yönetim panelinden");
        return l;
    }

    /// <summary>
    /// "Tümü": düzeni bütün fakültelere yazar. Her fakültede aynı adlı düzen varsa güncellenir, yoksa eklenir; düzen her fakültede
    /// etkin yapılır.
    /// </summary>
    [HttpPut("optical-layouts/all")]
    public async Task<IActionResult> SaveLayoutForAll(OpticalLayout req)
    {
        OpticalLayoutService.Validate(req);
        var faculties = await _db.Faculties.Select(f => f.Id).ToListAsync();
        foreach (var fid in faculties)
        {
            var existing = (await _optical.ListAsync(fid)).FirstOrDefault(l => l.Name.Trim().ToLower() == req.Name.Trim().ToLower());
            var layout = existing == null ? await _optical.CreateAsync(fid, req) : await _optical.UpdateAsync(existing.Id, req, null);
            await _optical.ActivateAsync(layout.Id, null);
        }
        await _audit.LogAsync("OpticalLayoutUpdated", "OpticalLayout", null, null, new { req.Name, Fakulteler = faculties.Count }, "Bütün fakültelere yazıldı (yönetim paneli)");
        return NoContent();
    }

    [HttpPut("optical-layouts/{id:int}")]
    public async Task<OpticalLayout> UpdateLayout(int id, OpticalLayout req)
    {
        var l = await _optical.UpdateAsync(id, req, null);
        await _audit.LogAsync("OpticalLayoutUpdated", "OpticalLayout", id.ToString(), null, new { l.Name, l.FacultyId }, "Yönetim panelinden");
        return l;
    }

    [HttpPost("optical-layouts/{id:int}/activate")]
    public async Task<IActionResult> ActivateLayout(int id)
    {
        await _optical.ActivateAsync(id, null);
        await _audit.LogAsync("OpticalLayoutActivated", "OpticalLayout", id.ToString(), null, null, "Yönetim panelinden");
        return NoContent();
    }

    [HttpDelete("optical-layouts/{id:int}")]
    public async Task<IActionResult> DeleteLayout(int id)
    {
        await _optical.DeleteAsync(id, null);
        await _audit.LogAsync("OpticalLayoutDeleted", "OpticalLayout", id.ToString(), null, null, "Yönetim panelinden");
        return NoContent();
    }
}

// =====================================================================================================================
// Yapay zekâ
// =====================================================================================================================
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin/ai")]
public class SysAdminAiController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly AiKeyStore _keys;
    private readonly AiModelStore _models;
    private readonly GeminiService _gemini;
    private readonly GeminiOptions _opt;

    public SysAdminAiController(AppDbContext db, AuditService audit, AiKeyStore keys, AiModelStore models, GeminiService gemini, GeminiOptions opt)
    {
        _db = db;
        _audit = audit;
        _keys = keys;
        _models = models;
        _gemini = gemini;
        _opt = opt;
    }

    [HttpGet("global")]
    public async Task<SysAiGlobalDto> Global() => new((await Seed.SettingsAsync(_db)).AiEnabled, await _gemini.IsConfiguredAsync());

    [HttpPut("global")]
    public async Task<SysAiGlobalDto> SaveGlobal(SysEnabledRequest req)
    {
        var s = await Seed.SettingsAsync(_db);
        s.AiEnabled = req.Enabled;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("AiSettingsChanged", "SystemSettings", "1", null, new { AiEnabled = req.Enabled }, "Yönetim panelinden");
        return await Global();
    }

    // Model sırası
    private async Task<AiModelsDto> ModelsDtoAsync()
    {
        var rows = await _models.ListAsync();
        var isDefault = rows.Count == 0;
        var order = isDefault
            ? _gemini.Models.Select(m => new AiModelOrderDto(m, GeminiModelCatalog.NameOf(m), true)).ToList()
            : rows.Select(r => new AiModelOrderDto(r.Model, GeminiModelCatalog.NameOf(r.Model), r.Enabled)).ToList();
        var delay = await _models.GetRetryDelayAsync() ?? _opt.RetryDelaySeconds;
        return new AiModelsDto(GeminiModelCatalog.All.Select(m => new AiModelInfoDto(m.Id, m.Name, m.Note)).ToList(), order, delay, isDefault);
    }

    [HttpGet("models")]
    public Task<AiModelsDto> GetModels() => ModelsDtoAsync();

    [HttpPut("models")]
    public async Task<AiModelsDto> SaveModels(SaveAiModelsRequest req)
    {
        var order = (req.Order ?? new()).Select(o => new ModelOrderItem(o.Model, o.Enabled)).ToList();
        var err = GeminiModelCatalog.Validate(order, req.RetryDelaySeconds);
        if (err != null) throw ApiException.BadRequest(err);
        var before = await ModelsDtoAsync();
        string Fmt(IEnumerable<AiModelOrderDto> o) => string.Join(" → ", o.Select(x => x.Name + (x.Enabled ? "" : " (kapalı)")));
        await _models.SaveAsync(order, req.RetryDelaySeconds);
        var after = await ModelsDtoAsync();
        await _audit.LogAsync("AiModelsChanged", "SystemSettings", "1",
            new { Order = Fmt(before.Order), before.RetryDelaySeconds }, new { Order = Fmt(after.Order), after.RetryDelaySeconds }, null);
        return after;
    }

    // API anahtarları
    [HttpGet("keys")]
    public async Task<List<AiKeyDto>> ListKeys()
    {
        var keys = await _keys.ListAsync();
        var active = keys.FirstOrDefault()?.Id;
        return keys.Select((k, i) => new AiKeyDto(k.Id, k.Label, k.Hint, k.CreatedAt, k.Id == active, i + 1)).ToList();
    }

    /// <summary>Anahtar sırası: ilk kimlik birincil, sonrakiler sırasıyla yedek.</summary>
    [HttpPut("keys/order")]
    public async Task<List<AiKeyDto>> OrderKeys(AiKeyOrderRequest req)
    {
        var ids = req.Ids ?? new();
        var before = await _keys.ListAsync();
        if (ids.Count == 0 || ids.Any(id => before.All(k => k.Id != id))) throw ApiException.BadRequest("Anahtar sırası geçersiz.");
        await _keys.ReorderAsync(ids);
        var after = await ListKeys();
        string Fmt(IEnumerable<(string L, string H)> x) => string.Join(" → ", x.Select(k => $"{k.L} …{k.H}"));
        await _audit.LogAsync("AiKeysReordered", "AiApiKey", null, new { Order = Fmt(before.Select(k => (k.Label, k.Hint))) },
            new { Order = Fmt(after.Select(k => (k.Label, k.Hint))) }, null);
        return after;
    }

    [HttpPost("keys")]
    public async Task<AiKeyDto> AddKey(AddAiKeyRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Key) || req.Key.Trim().Length < 20) throw ApiException.BadRequest("Geçerli bir Gemini API anahtarı girin.");
        var row = await _keys.AddAsync(req.Label ?? "", req.Key);
        await _audit.LogAsync("AiKeyAdded", "AiApiKey", row.Id.ToString(), null, new { row.Label, row.Hint }, null);
        return new AiKeyDto(row.Id, row.Label, row.Hint, row.CreatedAt, true);
    }

    [HttpDelete("keys/{id:int}")]
    public async Task<IActionResult> DeleteKey(int id)
    {
        var key = (await _keys.ListAsync()).FirstOrDefault(k => k.Id == id) ?? throw ApiException.NotFound("Anahtar bulunamadı.");
        await _keys.DeleteAsync(id);
        await _audit.LogAsync("AiKeyDeleted", "AiApiKey", id.ToString(), new { key.Label, key.Hint }, null, null);
        return NoContent();
    }

    // Kullanım ve hatalar (son 30 gün)
    [HttpGet("usage")]
    public async Task<SysAiUsageDto> Usage([FromQuery] bool errorsOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var since = DateTime.UtcNow.AddDays(-30);
        var logs = await _db.AiRequestLogs.AsNoTracking().Where(l => l.At >= since).ToListAsync();
        var userIds = logs.Where(l => l.UserId != null).Select(l => l.UserId!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Title, u.DepartmentId, u.FacultyId, u.Email, u.Role }).ToDictionaryAsync(u => u.Id);
        var depts = await _db.Departments.AsNoTracking().Include(d => d.Faculty).ToDictionaryAsync(d => d.Id);
        var facs = await _db.Faculties.AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Name);
        string Unit(int? uid)
        {
            if (uid == null || !users.TryGetValue(uid.Value, out var u)) return "Bilinmiyor";
            if (u.DepartmentId != null && depts.TryGetValue(u.DepartmentId.Value, out var d)) return $"{d.Faculty.Name} · {d.Name}";
            return u.FacultyId != null && facs.TryGetValue(u.FacultyId.Value, out var f) ? f : "Bilinmiyor";
        }
        static SysAiUsageRowDto Row(string key, IEnumerable<AiRequestLog> g)
        {
            var list = g.ToList();
            return new SysAiUsageRowDto(key, list.Count, list.Count(x => !x.Success), list.Sum(x => (long)x.PromptChars), list.Sum(x => (long)x.ResponseChars));
        }
        var byUnit = logs.GroupBy(l => Unit(l.UserId)).Select(g => Row(g.Key, g)).OrderByDescending(r => r.Requests).ToList();
        var byModel = logs.GroupBy(l => GeminiModelCatalog.NameOf(l.Model)).Select(g => Row(g.Key, g)).OrderByDescending(r => r.Requests).ToList();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 200);
        var filtered = logs.Where(l => !errorsOnly || !l.Success).ToList();
        var recent = filtered.OrderByDescending(l => l.At).ThenByDescending(l => l.Id).Skip((page - 1) * pageSize).Take(pageSize).Select(l => new SysAiLogDto(l.Id, l.At,
            l.UserId != null && users.TryGetValue(l.UserId.Value, out var u) ? (string.IsNullOrWhiteSpace(u.Title) ? u.FullName : $"{u.Title} {u.FullName}") : null,
            Unit(l.UserId), l.Feature, GeminiModelCatalog.NameOf(l.Model), l.PromptChars, l.ResponseChars, l.Success, l.ErrorCode,
            l.ModelVersion, l.UserId != null && users.TryGetValue(l.UserId.Value, out var ru) ? RoleName(ru.Role) : null,
            l.UserId != null && users.TryGetValue(l.UserId.Value, out var eu) ? eu.Email : null,
            l.Ip, l.UserAgent, l.RequestPath, l.DurationMs, l.ErrorMessage, l.ApiKey)).ToList();
        return new SysAiUsageDto(byUnit, byModel, recent, logs.Count, logs.Count(l => !l.Success), filtered.Count, page, pageSize);
    }

    public static string RoleName(UserRole r) => r switch
    {
        UserRole.Dean => "Dekan", UserRole.DepartmentHead => "Bölüm başkanı", UserRole.Assistant => "Asistan", _ => "Öğretim elemanı",
    };

    // Birim bazında aç/kapa
    [HttpGet("units")]
    public async Task<List<SysAiUnitDto>> Units()
    {
        var since = DateTime.UtcNow.AddDays(-30);
        var stats = await (from l in _db.AiRequestLogs.AsNoTracking().Where(l => l.At >= since && l.UserId != null)
                           join u in _db.Users on l.UserId equals u.Id
                           select new { u.DepartmentId, u.FacultyId, l.Success }).ToListAsync();
        var faculties = await _db.Faculties.AsNoTracking().OrderBy(f => f.Name).ToListAsync();
        var depts = await _db.Departments.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
        var deptFac = depts.ToDictionary(d => d.Id, d => d.FacultyId);
        var list = new List<SysAiUnitDto>();
        foreach (var f in faculties)
        {
            var fs = stats.Where(s => (s.FacultyId ?? (s.DepartmentId != null && deptFac.TryGetValue(s.DepartmentId.Value, out var x) ? x : (int?)null)) == f.Id).ToList();
            list.Add(new SysAiUnitDto(f.Id, "faculty", f.Name, null, f.AiEnabled, fs.Count, fs.Count(s => !s.Success)));
            foreach (var d in depts.Where(d => d.FacultyId == f.Id))
            {
                var ds = stats.Where(s => s.DepartmentId == d.Id).ToList();
                list.Add(new SysAiUnitDto(d.Id, "department", d.Name, f.Id, d.AiEnabled, ds.Count, ds.Count(s => !s.Success)));
            }
        }
        return list;
    }

    [HttpPut("units/faculty/{id:int}")]
    public async Task<IActionResult> SetFacultyAi(int id, SysEnabledRequest req)
    {
        var f = await _db.Faculties.FindAsync(id) ?? throw ApiException.NotFound("Fakülte bulunamadı.");
        f.AiEnabled = req.Enabled;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("AiUnitChanged", "Faculty", id.ToString(), null, new { f.Name, AiEnabled = req.Enabled }, null);
        return NoContent();
    }

    [HttpPut("units/department/{id:int}")]
    public async Task<IActionResult> SetDepartmentAi(int id, SysEnabledRequest req)
    {
        var d = await _db.Departments.FindAsync(id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        d.AiEnabled = req.Enabled;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("AiUnitChanged", "Department", id.ToString(), null, new { d.Name, AiEnabled = req.Enabled }, null, id);
        return NoContent();
    }
}

// =====================================================================================================================
// İzleme
// =====================================================================================================================
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin")]
public class SysAdminMonitorController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly AuditPresenter _presenter;
    public SysAdminMonitorController(AppDbContext db, AuditService audit, AuditPresenter presenter)
    {
        _db = db;
        _audit = audit;
        _presenter = presenter;
    }

    // ------------------------------------------------------------- Hata kayıtları
    [HttpGet("errors")]
    public async Task<SysPage<SysErrorDto>> Errors([FromQuery] string? q, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var query = _db.ErrorLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToUpperInvariant();
            query = query.Where(e => e.ErrorNo == t || e.Path.ToUpper().Contains(t) || e.Code == t);
        }
        if (from != null) query = query.Where(e => e.At >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
        if (to != null) query = query.Where(e => e.At < DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc));
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 10, 100);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(e => e.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var uids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        return new SysPage<SysErrorDto>(rows.Select(e => new SysErrorDto(e.Id, e.ErrorNo, e.At, e.Status, e.Code, e.Method, e.Path, e.UserId,
            e.UserId != null && names.TryGetValue(e.UserId.Value, out var n) ? n : e.UserName, e.Message, e.Detail,
            e.Query, e.Ip, e.UserAgent, e.UserRole, e.TraceId)).ToList(), total, page, pageSize);
    }

    // ------------------------------------------------------------- Güvenlik olayları
    [HttpGet("security-events")]
    public async Task<SysPage<SysSecurityEventDto>> SecurityEvents([FromQuery] SecurityEventType? type, [FromQuery] string? q,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var query = _db.SecurityEvents.AsNoTracking();
        if (type != null) query = query.Where(e => e.Type == type);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLower();
            query = query.Where(e => e.Account.ToLower().Contains(t) || e.Ip.Contains(t) || (e.AccountName != null && e.AccountName.ToLower().Contains(t)));
        }
        if (from != null) query = query.Where(e => e.At >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
        if (to != null) query = query.Where(e => e.At < DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc));
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 10, 100);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(e => e.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new SysSecurityEventDto(e.Id, e.At, e.Type, e.Account, e.Ip, e.Path, e.Detail, e.Method, e.Query, e.UserAgent, e.Referer,
                e.TraceId, e.Actor, e.AccountName, e.AccountRole, e.AccountUnit, e.RecentFailuresAccount, e.RecentFailuresIp)).ToListAsync();
        return new SysPage<SysSecurityEventDto>(rows, total, page, pageSize);
    }

    // ------------------------------------------------------------- Bütün işlem kayıtları (salt okunur)
    private static IQueryable<AuditLog> Filter(IQueryable<AuditLog> q, DateTime? from, DateTime? to, string? user, string? action, bool adminOnly)
    {
        if (from != null) q = q.Where(a => a.At >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
        if (to != null) q = q.Where(a => a.At < DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc));
        if (!string.IsNullOrWhiteSpace(user)) { var u = user.Trim().ToLower(); q = q.Where(a => a.UserName.ToLower().Contains(u)); }
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (adminOnly) q = q.Where(a => a.UserName.StartsWith("Sistem yöneticisi:"));
        return q;
    }

    [HttpGet("audit")]
    public async Task<PagedDto<AuditLogDto>> Audit([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? user,
        [FromQuery] string? action, [FromQuery] bool adminOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 5, 100);
        var q = Filter(_db.AuditLogs.AsNoTracking(), from, to, user, action, adminOnly);
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedDto<AuditLogDto>(await _presenter.PresentAsync(rows), total, page, pageSize);
    }

    [HttpGet("audit/actions")]
    public async Task<List<AuditOptionDto>> AuditActionList() =>
        (await _db.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().ToListAsync())
            .Select(a => new AuditOptionDto(a, AuditPresenter.ActionLabel(a)))
            .OrderBy(a => a.Label, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true)).ToList();

    [HttpGet("audit/export")]
    public async Task<IActionResult> AuditExport([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? user,
        [FromQuery] string? action, [FromQuery] bool adminOnly = false)
    {
        var logs = await Filter(_db.AuditLogs.AsNoTracking(), from, to, user, action, adminOnly)
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(AuditExportFormat.MaxRows).ToListAsync();
        var items = new List<AuditLogDto>();
        foreach (var chunk in logs.Chunk(2000)) items.AddRange(await _presenter.PresentAsync(chunk.ToList()));
        var table = items.Select(i => new[]
        {
            AuditExportFormat.DateText(i.At), i.UserName, AuditPresenter.ActionLabel(i.Action), AuditPresenter.EntityLabel(i.Entity),
            i.EntityName ?? "", i.CourseName ?? "", AuditExportFormat.DetailText((i.Details ?? new()).Select(d => (d.Label, d.Old, d.New))),
            i.Reason ?? "", i.Ip ?? "",
        }).ToList();
        await _audit.LogAsync(SinavDegerlendirme.Api.Services.AuditActions.AuditExported, "AuditLog", null, null, new { Format = "csv", Rows = table.Count }, "Yönetim paneli");
        return File(AuditExportFormat.Csv(table), "text/csv; charset=utf-8", AuditExportFormat.FileName("csv", DateTime.UtcNow));
    }
}

// =====================================================================================================================
// Bologna'dan aktarma (Birimler sayfası → fakülte, bölüm, ders, öğrenme çıktısı)
// =====================================================================================================================
public record BiSettingsDto(string Url, string DefaultUrl);
public record BiSaveSettingsRequest(string? Url);
public record BiFacultyRowDto(int Id, string Name, bool IsActive, int DepartmentCount, int BolognaDepartmentCount, int CatalogCourseCount,
    int OutcomeCount, DateTime? BolognaSyncedAt);

[ApiController]
[SysAdminAuth]
[Route("api/sysadmin/bologna")]
public class SysAdminBolognaController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly BolognaImportJobs _jobs;
    private readonly IHttpClientFactory _http;

    public SysAdminBolognaController(AppDbContext db, AuditService audit, BolognaImportJobs jobs, IHttpClientFactory http)
    {
        _db = db;
        _audit = audit;
        _jobs = jobs;
        _http = http;
    }

    [HttpGet("settings")]
    public async Task<BiSettingsDto> GetSettings() =>
        new((await Seed.SettingsAsync(_db)).BolognaUnitsUrl, BolognaUnitsParser.DefaultUrl);

    [HttpPut("settings")]
    public async Task<BiSettingsDto> SaveSettings(BiSaveSettingsRequest req)
    {
        var url = string.IsNullOrWhiteSpace(req.Url) ? BolognaUnitsParser.DefaultUrl : req.Url.Trim();
        var err = BolognaUnitsParser.ValidateUrl(url, out _);
        if (err != null) throw ApiException.BadRequest(err);
        var s = await Seed.SettingsAsync(_db);
        var before = s.BolognaUnitsUrl;
        s.BolognaUnitsUrl = url;
        await _db.SaveChangesAsync();
        await _audit.LogAsync("BolognaUrlChanged", "SystemSettings", "1", new { Adres = before }, new { Adres = url }, null);
        return new BiSettingsDto(url, BolognaUnitsParser.DefaultUrl);
    }

    /// <summary>Sistemdeki fakülteler/birimler: bölüm, katalog dersi ve öğrenme çıktısı sayısı, son Bologna aktarımı.</summary>
    [HttpGet("faculties")]
    public async Task<List<BiFacultyRowDto>> Faculties()
    {
        var facs = await _db.Faculties.AsNoTracking().OrderBy(f => f.Name).ToListAsync();
        var depts = await _db.Departments.AsNoTracking().Select(d => new { d.Id, d.FacultyId, HasUrl = d.BolognaUrl != null }).ToListAsync();
        var courses = await _db.DepartmentCatalogCourses.AsNoTracking().GroupBy(c => c.DepartmentId)
            .Select(g => new { g.Key, N = g.Count(), O = g.Sum(c => c.Outcomes.Count) }).ToDictionaryAsync(x => x.Key);
        return facs.Select(f =>
        {
            var ds = depts.Where(d => d.FacultyId == f.Id).ToList();
            return new BiFacultyRowDto(f.Id, f.Name, f.IsActive, ds.Count, ds.Count(d => d.HasUrl),
                ds.Sum(d => courses.TryGetValue(d.Id, out var c) ? c.N : 0), ds.Sum(d => courses.TryGetValue(d.Id, out var c) ? c.O : 0), f.BolognaSyncedAt);
        }).ToList();
    }

    /// <summary>Birimler sayfasını tarar: yalnızca birim adları ve program sayıları (enstitüler hariç).</summary>
    [HttpPost("scan")]
    public async Task<BiScanDto> Scan(BiSaveSettingsRequest req)
    {
        var url = string.IsNullOrWhiteSpace(req.Url) ? (await Seed.SettingsAsync(_db)).BolognaUnitsUrl : req.Url.Trim();
        var (uri, units, institutes) = await BolognaImportJobs.FetchUnitsAsync(_http.CreateClient("bologna"), url);
        var facs = await _db.Faculties.AsNoTracking().ToListAsync();
        var tr = new System.Globalization.CultureInfo("tr-TR");
        return new BiScanDto(uri.ToString(), units.Select(u =>
        {
            var f = facs.FirstOrDefault(x => x.Name.Trim().ToLower(tr) == u.Name.Trim().ToLower(tr));
            return new BiUnitScanDto(u.Name, u.Programs.Count, f != null, f?.Id, f?.BolognaSyncedAt);
        }).ToList(), institutes);
    }

    [HttpPost("start")]
    public async Task<BiStatusDto> Start(BiStartRequest req)
    {
        if (req.Units == null || req.Units.Count == 0) throw ApiException.BadRequest("En az bir birim seçin.");
        var url = string.IsNullOrWhiteSpace(req.Url) ? (await Seed.SettingsAsync(_db)).BolognaUnitsUrl : req.Url.Trim();
        var err = BolognaUnitsParser.ValidateUrl(url, out _);
        if (err != null) throw ApiException.BadRequest(err);
        var who = User.Identity?.Name ?? "Sistem yöneticisi";
        var st = _jobs.Start(url, req.Units, who);
        await _audit.LogAsync("BolognaImportStarted", "Faculty", null, null, new { Birimler = string.Join(", ", req.Units), Adres = url }, null);
        return st;
    }

    [HttpGet("status")]
    public BiStatusDto Status() => _jobs.Status();

    [HttpGet("preview")]
    public BiPreviewDto Preview() => _jobs.Preview() ?? throw ApiException.NotFound("Önizleme yok.");

    [HttpGet("preview/department")]
    public BiDepartmentDetailDto PreviewDepartment([FromQuery] string key) =>
        _jobs.Department(key) ?? throw ApiException.NotFound("Bölüm önizlemede bulunamadı.");

    [HttpPost("apply")]
    public BiStatusDto Apply(BiApplyRequest req) => _jobs.Apply(req, User.Identity?.Name ?? "Sistem yöneticisi");

    [HttpPost("discard")]
    public IActionResult Discard()
    {
        _jobs.Discard();
        return NoContent();
    }
}

/// <summary>[YONETIM] Herkese açık sistem durumu (ana site: bakım uyarısı ve duyuru bandı).</summary>
[ApiController]
[AllowAnonymous]
[Route("api/system")]
public class SystemStatusController : ControllerBase
{
    [HttpGet("status")]
    public SystemStatusDto Status()
    {
        var s = SystemSettingsCache.Current;
        return new SystemStatusDto(s.Maintenance, s.Maintenance ? s.MaintenanceMessage : null, string.IsNullOrWhiteSpace(s.Announcement) ? null : s.Announcement,
            PasswordPolicy.Current.MinLength, PasswordPolicy.Current.TempPasswordHours);
    }
}
