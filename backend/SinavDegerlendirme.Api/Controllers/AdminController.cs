using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>Yönetim paneli: şifre sıfırlama, kullanıcı işlemleri, notlandırma yönetmeliği, optik form ayarları.</summary>
[ApiController]
[Authorize]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;   // [ROLLER]
    private readonly AuditService _audit;           // [ROLLER]
    private readonly OrganizationService _org;      // [ROLLER]

    private readonly IDataProtector _tempPw;
    private readonly SessionGate _gate;             // [SIFRE]
    private readonly TermGuard _terms;              // [ROLLER]

    public AdminController(AppDbContext db, CourseAccessService access, AuditService audit, OrganizationService org, IDataProtectionProvider dp, SessionGate gate, TermGuard terms)
    {
        _terms = terms;
        _gate = gate;
        _tempPw = dp.CreateProtector("SinavDegerlendirme.TempPasswords.v1");
        _db = db;
        _access = access;
        _audit = audit;
        _org = org;
    }

    /// <summary>Dekanlık (Admin / Admin + Öğretim Elemanı) yönetim paneli uçları.</summary>
    private Task EnsureAdminAsync() => _access.EnsureDeanAsync(User, "Yönetim paneline yalnızca dekanlık yönetimi erişebilir."); // [YETKI] rol veritabanından

    // [ROLLER] İşlemi yapan kullanıcı (veritabanındaki güncel rol/bölüm). Kullanıcı ve şifre uçları Bölüm Başkanına da açıktır.
    private Subject _actor;

    private async Task<Subject> EnsureUserManagerAsync()
    {
        var s = await _access.GetSubjectAsync(User);
        // Hesap yönetimi Bölüm Başkanına aittir (Dekanlık hesap yönetmez).
        if (s == null || s.Value.Role != UserRole.DepartmentHead)
            throw ApiException.Forbidden("Bu işlem için yetkiniz yok. Hesapları yalnızca bölüm başkanı yönetir.");
        _actor = s.Value;
        return _actor;
    }

    private static Subject ToSubject(User u) => new(u.Role, u.Id, u.DepartmentId, u.FacultyId);

    /// <summary>
    /// Kullanıcı yönetimi yetkisi (bkz. AccessRules.CanManageUser): Admin herkesi; Admin + Öğretim Elemanı yalnızca
    /// öğretim elemanlarını; Bölüm Başkanı yalnızca kendi bölümündeki öğretim elemanlarını yönetir.
    /// </summary>
    private bool CanManage(User target, bool allowSelf = false) => AccessRules.CanManageUser(_actor, ToSubject(target), allowSelf);

    private void EnsureCanManage(User target, bool allowSelf = false)
    {
        if (!CanManage(target, allowSelf))
            throw ApiException.Forbidden(_actor.Role == UserRole.DepartmentHead
                ? "Bölüm başkanı yalnızca kendi bölümündeki öğretim elemanlarının hesaplarını yönetebilir."
                : "Admin + Öğretim Elemanı yetkisiyle yalnızca öğretim elemanı hesapları yönetilebilir.");
    }

    private static object Snapshot(User u) => new { u.Id, u.FullName, u.Email, u.StaffNo, u.Title, u.Role, u.IsActive, u.DepartmentId };

    // =================================================================== 1) Şifre sıfırlama talepleri

    [HttpGet("password-requests")]
    public async Task<List<PasswordRequestDto>> PasswordRequests([FromQuery] ResetStatus status = ResetStatus.Pending)
    {
        await EnsureUserManagerAsync();
        var list = await _db.PasswordResetRequests.Include(r => r.User)
            .Where(r => r.Status == status)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
        // DisplayName (unvan + ad) ve yetki süzgeci bellekte uygulanır
        return list.Where(r => CanManage(r.User))
            .Select(r => new PasswordRequestDto(r.Id, r.UserId, r.User.DisplayName, r.User.Email, r.User.StaffNo, r.Status, r.CreatedAt, r.ResolvedAt)).ToList();
    }

    /// <summary>Onaylanınca kriptografik rastgele geçici şifre üretilir (yanıtta yalnızca bir kez döner) ve ilk girişte değiştirilmesi istenir.</summary>
    [HttpPost("password-requests/{id:int}/approve")]
    public async Task<ApproveResultDto> Approve(int id)
    {
        await EnsureUserManagerAsync();
        var req = await _db.PasswordResetRequests.Include(r => r.User).FirstOrDefaultAsync(r => r.Id == id)
                  ?? throw ApiException.NotFound("Talep bulunamadı.");
        if (req.Status != ResetStatus.Pending) throw ApiException.BadRequest("Bu talep zaten sonuçlandırılmış.");
        EnsureCanManage(req.User);

        var password = PasswordRules.GenerateTemporaryPassword();
        req.User.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
        req.User.MustChangePassword = true;
        req.User.TempPasswordProtected = _tempPw.Protect(password);
        req.User.TempPasswordExpiresAt = PasswordRules.NewTempExpiry();
        req.User.SessionsValidAfter = DateTime.UtcNow;   // [SIFRE] açık oturumlar kapanır
        req.Status = ResetStatus.Approved;
        req.ResolvedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _gate.Invalidate(req.User.Id);
        await _audit.LogAsync(AuditActions.PasswordResetApproved, "User", req.UserId.ToString(), null,
            new { req.User.Email, MustChangePassword = true }, "Şifre sıfırlama talebi onaylandı", req.User.DepartmentId);
        return new ApproveResultDto(password, req.User.TempPasswordExpiresAt);
    }

    [HttpPost("password-requests/{id:int}/reject")]
    public async Task<IActionResult> Reject(int id)
    {
        await EnsureUserManagerAsync();
        var req = await _db.PasswordResetRequests.Include(r => r.User).FirstOrDefaultAsync(r => r.Id == id) ?? throw ApiException.NotFound("Talep bulunamadı.");
        if (req.Status != ResetStatus.Pending) throw ApiException.BadRequest("Bu talep zaten sonuçlandırılmış.");
        EnsureCanManage(req.User);
        req.Status = ResetStatus.Rejected;
        req.ResolvedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.PasswordResetRejected, "User", req.UserId.ToString(), null, new { req.User.Email }, "Şifre sıfırlama talebi reddedildi", req.User.DepartmentId);
        return NoContent();
    }

    // =================================================================== 2) Kullanıcı işlemleri

    // Sorumlu olunan dersler (yardımcı olunanlar kullanıcı formundaki ders listesine karışmaz)
    /// <summary>Kullanıcı penceresindeki derslerin rolü: yardımcı hesap yalnızca yardımcı, diğerleri sorumlu olur.</summary>
    private static CourseRole RoleIn(User u) => u.Role == UserRole.Assistant ? CourseRole.Assistant : CourseRole.Responsible;

    private static AdminUserDto ToDto(User u) => new(u.Id, u.FullName, u.Email, u.StaffNo, u.Title, u.Role, u.IsActive,
        u.MustChangePassword, u.Courses.Where(c => c.Role == RoleIn(u)).Select(c => c.CourseId).ToList(), u.DepartmentId,
        u.MustChangePassword && u.TempPasswordProtected != null, u.MustChangePassword ? u.TempPasswordExpiresAt : null);

    /// <summary>
    /// Kullanıcı ilk girişte şifresini değiştirene kadar geçici şifresi yeniden gösterilir ("Şifre bekliyor" etiketi).
    /// Her görüntüleme denetim kaydına yazılır.
    /// </summary>
    [HttpGet("users/{id:int}/temp-password")]
    public async Task<TempPasswordDto> TempPassword(int id)
    {
        await EnsureUserManagerAsync();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user);
        if (!user.MustChangePassword || user.TempPasswordProtected == null)
            throw ApiException.NotFound("Bu kullanıcı için gösterilecek geçici şifre yok (şifre değiştirilmiş ya da hesap bu özellikten önce açılmış).");
        if (PasswordRules.IsTempExpired(user.MustChangePassword, user.TempPasswordExpiresAt, DateTime.UtcNow))
            throw new ApiException(410, "Geçici şifrenin süresi doldu, yeni geçici şifre üretin.") { Code = "TEMP_PASSWORD_EXPIRED" };
        string password;
        try { password = _tempPw.Unprotect(user.TempPasswordProtected); }
        catch (CryptographicException) { throw ApiException.NotFound("Geçici şifre çözülemedi. Kullanıcıya şifre sıfırlama talebi açtırın."); }
        await _audit.LogAsync(AuditActions.TempPasswordViewed, "User", user.Id.ToString(), null, new { user.Email }, "Geçici şifre görüntülendi", user.DepartmentId);
        return new TempPasswordDto(password, user.TempPasswordExpiresAt);
    }

    /// <summary>[SIFRE] Yeni geçici şifre üretir (kullanıcı şifresini unuttuysa ya da geçici şifrenin süresi dolduysa). Açık oturumlar kapanır.</summary>
    [HttpPost("users/{id:int}/reset-password")]
    public async Task<TempPasswordDto> ResetPassword(int id)
    {
        await EnsureUserManagerAsync();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user);
        var password = PasswordRules.GenerateTemporaryPassword();
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
        user.MustChangePassword = true;
        user.TempPasswordProtected = _tempPw.Protect(password);
        user.TempPasswordExpiresAt = PasswordRules.NewTempExpiry();
        user.SessionsValidAfter = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _gate.Invalidate(user.Id);
        await _audit.LogAsync(AuditActions.TempPasswordReset, "User", user.Id.ToString(), null,
            new { user.Email, MustChangePassword = true, user.TempPasswordExpiresAt }, "Yeni geçici şifre üretildi", user.DepartmentId);
        return new TempPasswordDto(password, user.TempPasswordExpiresAt);
    }

    [HttpGet("users")]
    public async Task<List<AdminUserDto>> Users()
    {
        await EnsureUserManagerAsync();
        var users = await _db.Users.Include(u => u.Courses).OrderBy(u => u.FullName).ToListAsync();
        return users.Where(u => CanManage(u, allowSelf: true)).Select(ToDto).ToList();
    }

    private async Task<(string name, string email, string staffNo)> ValidateUser(SaveUserRequest req, int? id)
    {
        var name = (req.FullName ?? "").Trim();
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var staffNo = (req.StaffNo ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Ad soyad zorunludur.");
        if (!email.Contains('@') || email.StartsWith('@')) throw ApiException.BadRequest("Geçerli bir e-posta adresi girin.");
        if (staffNo.Length == 0) throw ApiException.BadRequest("Personel numarası zorunludur.");
        if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != id))
            throw ApiException.BadRequest("Bu e-posta adresiyle kayıtlı bir kullanıcı zaten var.");
        return (name, email, staffNo);
    }

    /// <summary>İstenen bölümü doğrular (dekanlık: kendi fakültesindeki bölüm; bölüm başkanı: yalnızca kendi bölümü).</summary>
    private async Task<Department?> ResolveDepartmentAsync(int? departmentId)
    {
        if (_actor.Role == UserRole.DepartmentHead)
            return await _db.Departments.FirstOrDefaultAsync(d => d.Id == _actor.DepartmentId)
                   ?? throw ApiException.BadRequest("Bölüm başkanı olarak bir bölüme bağlı olmanız gerekir.");
        if (departmentId == null) return null;
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == departmentId) ?? throw ApiException.BadRequest("Seçilen bölüm bulunamadı.");
        if (_actor.FacultyId != null && dept.FacultyId != _actor.FacultyId)
            throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümleri seçebilirsiniz.");
        return dept;
    }

    [HttpPost("users")]
    public async Task<CreateUserResultDto> CreateUser(SaveUserRequest req)
    {
        await EnsureUserManagerAsync();
        var role = req.Role;
        if (role is not (UserRole.Instructor or UserRole.Assistant))
            throw ApiException.Forbidden("Bölüm başkanı yalnızca Öğretim Elemanı ya da Yardımcı Öğretim Elemanı hesabı açabilir.");
        var (name, email, staffNo) = await ValidateUser(req, null);
        var dept = await ResolveDepartmentAsync(req.DepartmentId);
        if (role == UserRole.DepartmentHead && dept == null)
            throw ApiException.BadRequest("Bölüm başkanı için bölüm seçilmelidir.");

        var password = PasswordRules.GenerateTemporaryPassword();
        var user = new User
        {
            FullName = name, Email = email, StaffNo = staffNo, Role = role == UserRole.DepartmentHead ? UserRole.Instructor : role,
            Title = (req.Title ?? "").Trim(), DepartmentId = dept?.Id, FacultyId = dept?.FacultyId ?? _actor.FacultyId,
            MustChangePassword = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            TempPasswordProtected = _tempPw.Protect(password),
            TempPasswordExpiresAt = PasswordRules.NewTempExpiry(),
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        if (role == UserRole.DepartmentHead)
        {
            await _org.AssignHeadAsync(dept!, user);
            await _db.SaveChangesAsync();
        }
        await _audit.LogAsync(AuditActions.UserCreated, "User", user.Id.ToString(), null, Snapshot(user), null, user.DepartmentId);
        return new CreateUserResultDto(ToDto(user), password, user.TempPasswordExpiresAt);
    }

    [HttpPut("users/{id:int}")]
    public async Task<AdminUserDto> UpdateUser(int id, SaveUserRequest req)
    {
        await EnsureUserManagerAsync();
        var user = await _db.Users.Include(u => u.Courses).FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user, allowSelf: true);
        var (name, email, staffNo) = await ValidateUser(req, id);
        var before = Snapshot(user);
        user.FullName = name;
        user.Email = email;
        user.StaffNo = staffNo;
        if (req.Title != null) user.Title = req.Title.Trim();
        // Bölüm değişikliğini yalnızca dekanlık yapar (bölüm başkanı kendi bölümünden kullanıcı çıkaramaz/taşıyamaz)
        if (AccessRules.IsDean(_actor.Role) && req.DepartmentId != user.DepartmentId)
        {
            if (user.Role == UserRole.DepartmentHead)
                throw ApiException.BadRequest("Bölüm başkanının bölümü değiştirilemez; önce başkanlığı başka birine devredin.");
            var dept = await ResolveDepartmentAsync(req.DepartmentId);
            user.DepartmentId = dept?.Id;
            if (dept != null) user.FacultyId = dept.FacultyId;
        }
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.UserUpdated, "User", user.Id.ToString(), before, Snapshot(user), null, user.DepartmentId);
        return ToDto(user);
    }

    /// <summary>Yetkilendirme (yalnızca Admin): Öğretim Elemanı / Admin + Öğretim Elemanı / Bölüm Başkanı / Admin.</summary>
    [HttpPut("users/{id:int}/role")]
    public async Task<AdminUserDto> SetRole(int id, SetRoleRequest req)
    {
        await EnsureUserManagerAsync();
        if (id == _actor.UserId) throw ApiException.BadRequest("Kendi yetkinizi değiştiremezsiniz.");
        if (req.Role is not (UserRole.Instructor or UserRole.Assistant))
            throw ApiException.Forbidden("Bölüm başkanlığını yalnızca Dekanlık atar. Bu ekrandan yalnızca Öğretim Elemanı ya da Yardımcı rolü verilebilir.");
        var user = await _db.Users.Include(u => u.Courses).FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user);
        var before = Snapshot(user);
        if (req.Role == UserRole.DepartmentHead)
        {
            if (user.DepartmentId == null)
                throw ApiException.BadRequest("Bölüm başkanı yapmak için önce kullanıcının bölümünü seçin (kullanıcıyı düzenleyin) ya da Fakülte/Bölümler sekmesinden başkan atayın.");
            if (!AccessRules.CanBecomeDepartmentHead(user.Role))
                throw ApiException.BadRequest("Dekanlık rolündeki kullanıcı bölüm başkanı yapılamaz.");
            var dept = await _db.Departments.FirstAsync(d => d.Id == user.DepartmentId);
            await _org.AssignHeadAsync(dept, user);
        }
        else
        {
            if (user.Role == UserRole.DepartmentHead) await _org.ClearHeadAsync(user.Id);
            user.Role = req.Role;
        }
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.UserRoleChanged, "User", user.Id.ToString(), before, Snapshot(user), null, user.DepartmentId);
        return ToDto(user);
    }

    /// <summary>
    /// Kullanıcının derslerini eşitler. Öğretim elemanı seçilen derslere sorumlu olarak atanır (yardımcılık kayıtlarına dokunulmaz;
    /// yardımcı olduğu ders listeye eklenirse sorumlu yapılır). Yardımcı öğretim elemanı hesabı seçilen derslere yalnızca yardımcı
    /// olarak atanır ve hiçbir derste sorumlu kalamaz. Bölüm başkanı yalnızca kendi bölümünün derslerini atayabilir/kaldırabilir.
    /// </summary>
    [HttpPut("users/{id:int}/courses")]
    public async Task<AdminUserDto> SetCourses(int id, SetCoursesRequest req)
    {
        await EnsureUserManagerAsync();
        var user = await _db.Users.Include(u => u.Courses).FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user, allowSelf: true);

        var wanted = req.CourseIds.Distinct().ToHashSet();
        var courses = await _db.Courses.Where(c => wanted.Contains(c.Id)).Select(c => new { c.Id, c.DepartmentId }).ToListAsync();
        if (courses.Count != wanted.Count) throw ApiException.BadRequest("Geçersiz ders seçimi.");
        if (_actor.Role == UserRole.DepartmentHead)
        {
            if (courses.Any(c => c.DepartmentId != _actor.DepartmentId))
                throw ApiException.Forbidden("Bölüm başkanı yalnızca kendi bölümündeki derslere öğretim elemanı atayabilir.");
        }

        var role = RoleIn(user);
        var before = user.Courses.Where(c => c.Role == role).Select(c => c.CourseId).OrderBy(x => x).ToList();
        // [ROLLER] Ataması değişecek derslerden birinin dönemi kapalıysa hiçbir şey değişmez (409)
        var touched = wanted.Where(cid => user.Courses.FirstOrDefault(c => c.CourseId == cid)?.Role != role)
            .Concat(before.Where(cid => !wanted.Contains(cid))).Distinct().ToList();
        foreach (var cid in touched) await _terms.EnsureWritableAsync(cid);
        // Bölüm başkanı bölüm dışındaki ders kayıtlarını değiştiremez
        var scopeIds = _actor.Role == UserRole.DepartmentHead
            ? (await _db.Courses.Where(c => c.DepartmentId == _actor.DepartmentId).Select(c => c.Id).ToListAsync()).ToHashSet()
            : null;
        foreach (var ci in user.Courses.Where(c => c.Role == role && !wanted.Contains(c.CourseId)
                                                   && (scopeIds == null || scopeIds.Contains(c.CourseId))).ToList())
        {
            _db.CourseInstructors.Remove(ci);
            user.Courses.Remove(ci);
        }
        foreach (var cid in wanted)
        {
            var existing = user.Courses.FirstOrDefault(c => c.CourseId == cid);
            if (existing == null)
                user.Courses.Add(new CourseInstructor { CourseId = cid, UserId = id, Role = role, AssignedByUserId = _actor.UserId, AssignedAt = DateTime.UtcNow });
            else if (existing.Role != role)
                existing.Role = role;
        }
        // Yardımcı hesapta eskiden kalmış sorumluluk kaydı olmamalı: yardımcıya çevrilir
        if (role == CourseRole.Assistant)
            foreach (var ci in user.Courses.Where(c => c.Role == CourseRole.Responsible)) ci.Role = CourseRole.Assistant;

        await _db.SaveChangesAsync();
        var after = user.Courses.Where(c => c.Role == role).Select(c => c.CourseId).OrderBy(x => x).ToList();
        if (!before.SequenceEqual(after))
            await _audit.LogAsync(AuditActions.UserCoursesChanged, "User", user.Id.ToString(), new { CourseIds = before }, new { CourseIds = after }, null, user.DepartmentId);
        return ToDto(user);
    }

    /// <summary>Sınav verisi olan derslerin eğitmeni silinmez, pasifleştirilir (geçmiş kayıtlar korunur).</summary>
    [HttpDelete("users/{id:int}")]
    public async Task<DeleteUserResultDto> DeleteUser(int id)
    {
        await EnsureUserManagerAsync();
        if (id == _actor.UserId) throw ApiException.BadRequest("Kendi hesabınızı silemezsiniz.");
        var user = await _db.Users.Include(u => u.Courses).FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user);
        var before = Snapshot(user);

        var hasExams = await _db.CourseInstructors.AnyAsync(ci => ci.UserId == id && ci.Course.Exams.Any());
        if (user.Role == UserRole.DepartmentHead) await _org.ClearHeadAsync(id);
        if (hasExams)
        {
            user.IsActive = false;
            await _db.SaveChangesAsync();
            _gate.Invalidate(id);   // [YETKI] pasif kullanıcının açık oturumu hemen kapanır
            await _audit.LogAsync(AuditActions.UserDeactivated, "User", id.ToString(), before, Snapshot(user), "Sınav verisi bulunan derslerin eğitmeni olduğu için silinmeyip pasifleştirildi", user.DepartmentId);
            return new DeleteUserResultDto(true);
        }

        _db.PasswordResetRequests.RemoveRange(_db.PasswordResetRequests.Where(r => r.UserId == id));
        _db.CourseInstructors.RemoveRange(user.Courses);
        _db.Users.Remove(user);
        await _db.SaveChangesAsync();
        _gate.Invalidate(id);
        await _audit.LogAsync(AuditActions.UserDeleted, "User", id.ToString(), before, null, null, user.DepartmentId);
        return new DeleteUserResultDto(false);
    }

    [HttpPost("users/{id:int}/activate")]
    public async Task<IActionResult> Activate(int id)
    {
        await EnsureUserManagerAsync();
        var user = await _db.Users.FindAsync(id) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        EnsureCanManage(user);
        user.IsActive = true;
        await _db.SaveChangesAsync();
        _gate.Invalidate(id);
        await _audit.LogAsync(AuditActions.UserActivated, "User", id.ToString(), new { IsActive = false }, new { IsActive = true }, null, user.DepartmentId);
        return NoContent();
    }

    [HttpGet("courses")]
    public async Task<List<AdminCourseDto>> Courses()
    {
        await EnsureUserManagerAsync();
        var q = _db.Courses.AsQueryable();
        // Bölüm başkanı yalnızca kendi bölümünün derslerini görür
        if (_actor.Role == UserRole.DepartmentHead) q = q.Where(c => c.DepartmentId == _actor.DepartmentId);
        return await q.OrderByDescending(c => c.AcademicYear).ThenBy(c => c.Code)
            .Select(c => new AdminCourseDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester, c.DepartmentId)).ToListAsync();
    }

    // =================================================================== 3) Notlandırma yönetmeliği

    [HttpGet("grading")]
    public async Task<GradingDto> Grading()
    {
        await EnsureAdminAsync();
        var s = await Seed.SettingsAsync(_db);
        var schemes = await _db.GradingSchemes.Include(x => x.Ranges).OrderBy(x => x.Id).ToListAsync();
        return new GradingDto(s.MidtermWeight, s.FinalWeight, s.MakeupRule,
            schemes.Select(x => new GradingSchemeDto(x.Id, x.Name, x.IsActive,
                x.Ranges.OrderByDescending(r => r.Min)
                    .Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList())).ToList());
    }

    [HttpPut("grading/weights")]
    public async Task<IActionResult> SaveWeights(SaveWeightsRequest req)
    {
        await EnsureAdminAsync();
        var err = GradeCalculator.ValidateWeights(req.MidtermWeight, req.FinalWeight);
        if (err != null) throw ApiException.BadRequest(err);
        if (!string.IsNullOrWhiteSpace(req.EffectiveYear)) CoursesController.NormalizeYear(req.EffectiveYear); // [SINAV] geçersiz yılı baştan reddet
        var s = await Seed.SettingsAsync(_db);
        s.MidtermWeight = req.MidtermWeight;
        s.FinalWeight = req.FinalWeight;
        s.MakeupRule = req.MakeupRule;
        await _db.SaveChangesAsync();
        // [SINAV] Kural sürümlenir: yürürlük dönemiyle yeni sürüm eklenir, eskisi silinmez; arşivdeki dönemler etkilenmez.
        var by = await RuleService.UserLabelAsync(_db, User.UserId());
        await RuleService.AddVersionAsync(_db, RuleVersioning.KindWeights,
            EvaluationPlans.SerializeWeights(new Dictionary<string, double> { ["Vize"] = req.MidtermWeight, ["Final"] = req.FinalWeight }),
            req.EffectiveYear, req.EffectiveSemester, by);
        await RuleService.AddVersionAsync(_db, RuleVersioning.KindMakeup, RuleVersioning.SerializeMakeup(req.MakeupRule),
            req.EffectiveYear, req.EffectiveSemester, by);
        return NoContent();
    }

    private static List<GradeRange> ToRanges(SaveSchemeRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw ApiException.BadRequest("Şema adı zorunludur.");
        var ranges = req.Ranges.Select(r => new GradeRange
        {
            Letter = (r.Letter ?? "").Trim().ToUpperInvariant(),
            Min = r.Min,
            Max = r.Max,
            Description = (r.Description ?? "").Trim(),
            Coefficient = r.Coefficient
        }).ToList();
        var err = GradeCalculator.Validate(ranges);
        if (err != null) throw ApiException.BadRequest(err);
        return ranges;
    }

    [HttpPost("grading/schemes")]
    public async Task<IActionResult> CreateScheme(SaveSchemeRequest req)
    {
        await EnsureAdminAsync();
        _db.GradingSchemes.Add(new GradingScheme { Name = req.Name.Trim(), Ranges = ToRanges(req) });
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPut("grading/schemes/{id:int}")]
    public async Task<IActionResult> UpdateScheme(int id, SaveSchemeRequest req)
    {
        await EnsureAdminAsync();
        var scheme = await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.Id == id) ?? throw ApiException.NotFound("Şema bulunamadı.");
        var ranges = ToRanges(req);
        _db.GradeRanges.RemoveRange(scheme.Ranges.ToList());
        scheme.Ranges.Clear();
        scheme.Ranges.AddRange(ranges);
        scheme.Name = req.Name.Trim();
        await _db.SaveChangesAsync();
        // [SINAV] Seçili şemanın aralıkları değiştiyse yeni sürüm (yürürlük dönemiyle) eklenir
        if (scheme.IsActive)
            await RuleService.AddVersionAsync(_db, RuleVersioning.KindGradeScale, RuleVersioning.SerializeRanges(scheme.Ranges),
                req.EffectiveYear, req.EffectiveSemester, await RuleService.UserLabelAsync(_db, User.UserId()));
        return NoContent();
    }

    [HttpPost("grading/schemes/{id:int}/activate")]
    public async Task<IActionResult> ActivateScheme(int id, [FromBody] ActivateSchemeRequest? req = null)
    {
        await EnsureAdminAsync();
        var all = await _db.GradingSchemes.Include(s => s.Ranges).ToListAsync();
        if (all.All(s => s.Id != id)) throw ApiException.NotFound("Şema bulunamadı.");
        foreach (var s in all) s.IsActive = s.Id == id;
        await _db.SaveChangesAsync();
        // [SINAV] Şema değişimi de yürürlük dönemiyle sürümlenir
        await RuleService.AddVersionAsync(_db, RuleVersioning.KindGradeScale, RuleVersioning.SerializeRanges(all.First(s => s.Id == id).Ranges),
            req?.EffectiveYear, req?.EffectiveSemester, await RuleService.UserLabelAsync(_db, User.UserId()));
        return NoContent();
    }

    [HttpDelete("grading/schemes/{id:int}")]
    public async Task<IActionResult> DeleteScheme(int id)
    {
        await EnsureAdminAsync();
        var scheme = await _db.GradingSchemes.FindAsync(id) ?? throw ApiException.NotFound("Şema bulunamadı.");
        if (scheme.IsActive) throw ApiException.BadRequest("Seçili (aktif) şema silinemez. Önce başka bir şemayı seçin.");
        _db.GradingSchemes.Remove(scheme);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // =================================================================== 4) Optik form ayarları

    [HttpGet("optical-layouts")]
    public async Task<List<OpticalLayout>> Layouts()
    {
        await EnsureAdminAsync();
        return await _db.OpticalLayouts.OrderBy(l => l.Id).ToListAsync();
    }

    private static void ValidateLayout(OpticalLayout l)
    {
        if (string.IsNullOrWhiteSpace(l.Name)) throw ApiException.BadRequest("Ayar adı zorunludur.");
        var ranges = new (string name, int s, int e)[]
        {
            ("Öğrenci No", l.StudentNoStart, l.StudentNoEnd),
            ("Sınav Türü", l.ExamTypePos, l.ExamTypePos),
            ("Ad Soyad", l.NameStart, l.NameEnd),
            ("Kitapçık", l.BookletPos, l.BookletPos),
        };
        foreach (var (name, s, e) in ranges)
            if (s < 1 || e < s) throw ApiException.BadRequest($"{name} alanının başlangıç/bitiş sütunu geçersiz.");
        if (l.AnswersStart < 1) throw ApiException.BadRequest("Cevaplar başlangıç sütunu geçersiz.");
        for (int i = 0; i < ranges.Length; i++)
            for (int j = i + 1; j < ranges.Length; j++)
                if (ranges[i].s <= ranges[j].e && ranges[j].s <= ranges[i].e)
                    throw ApiException.BadRequest($"{ranges[i].name} ve {ranges[j].name} alanları çakışıyor.");
        if (ranges.Any(r => r.e >= l.AnswersStart))
            throw ApiException.BadRequest("Cevaplar, diğer tüm alanlardan sonra başlamalıdır.");
    }

    private static void Copy(OpticalLayout from, OpticalLayout to)
    {
        to.Name = from.Name.Trim();
        to.StudentNoStart = from.StudentNoStart; to.StudentNoEnd = from.StudentNoEnd;
        to.ExamTypePos = from.ExamTypePos;
        to.NameStart = from.NameStart; to.NameEnd = from.NameEnd;
        to.BookletPos = from.BookletPos;
        to.AnswersStart = from.AnswersStart;
        to.AnswerKeyMarker = (from.AnswerKeyMarker ?? "").Trim().ToUpperInvariant();
        to.MidtermCode = (from.MidtermCode ?? "").Trim().ToUpperInvariant();
        to.FinalCode = (from.FinalCode ?? "").Trim().ToUpperInvariant();
        to.MakeupCode = (from.MakeupCode ?? "").Trim().ToUpperInvariant();
        // Önizleme satırı olduğu gibi saklanır (sondaki boşluklar silinir); en çok 2000 karakter
        var sample = from.SampleLine?.TrimEnd('\r', '\n');
        to.SampleLine = string.IsNullOrWhiteSpace(sample) ? null : sample.Length > 2000 ? sample[..2000] : sample;
    }

    [HttpPost("optical-layouts")]
    public async Task<OpticalLayout> CreateLayout(OpticalLayout req)
    {
        await EnsureAdminAsync();
        ValidateLayout(req);
        var l = new OpticalLayout();
        Copy(req, l);
        l.IsActive = !await _db.OpticalLayouts.AnyAsync();
        _db.OpticalLayouts.Add(l);
        await _db.SaveChangesAsync();
        return l;
    }

    [HttpPut("optical-layouts/{id:int}")]
    public async Task<OpticalLayout> UpdateLayout(int id, OpticalLayout req)
    {
        await EnsureAdminAsync();
        ValidateLayout(req);
        var l = await _db.OpticalLayouts.FindAsync(id) ?? throw ApiException.NotFound("Ayar bulunamadı.");
        Copy(req, l);
        await _db.SaveChangesAsync();
        return l;
    }

    [HttpPost("optical-layouts/{id:int}/activate")]
    public async Task<IActionResult> ActivateLayout(int id)
    {
        await EnsureAdminAsync();
        var all = await _db.OpticalLayouts.ToListAsync();
        if (all.All(l => l.Id != id)) throw ApiException.NotFound("Ayar bulunamadı.");
        foreach (var l in all) l.IsActive = l.Id == id;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("optical-layouts/{id:int}")]
    public async Task<IActionResult> DeleteLayout(int id)
    {
        await EnsureAdminAsync();
        var l = await _db.OpticalLayouts.FindAsync(id) ?? throw ApiException.NotFound("Ayar bulunamadı.");
        if (l.IsActive) throw ApiException.BadRequest("Aktif ayar silinemez.");
        _db.OpticalLayouts.Remove(l);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
