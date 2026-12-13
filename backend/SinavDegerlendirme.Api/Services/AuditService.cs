using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Text.Json.Serialization;
using SinavDegerlendirme.Api.Data;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>[ROLLER] İşlem adları (AuditLog.Action) ve varlık adları (AuditLog.Entity).</summary>
public static class AuditActions
{
    public const string UserCreated = "UserCreated";
    public const string TempPasswordViewed = "TempPasswordViewed";
    public const string UserUpdated = "UserUpdated";
    public const string UserDeleted = "UserDeleted";
    public const string UserDeactivated = "UserDeactivated";
    public const string UserActivated = "UserActivated";
    public const string UserRoleChanged = "UserRoleChanged";
    public const string UserCoursesChanged = "UserCoursesChanged";
    public const string PasswordResetApproved = "PasswordResetApproved";
    public const string PasswordResetRejected = "PasswordResetRejected";
    public const string PasswordChanged = "PasswordChanged";
    public const string TempPasswordReset = "TempPasswordReset";
    public const string LoginFailed = "LoginFailed";
    public const string AssistantAssigned = "AssistantAssigned";
    public const string AssistantRemoved = "AssistantRemoved";
    public const string InstructorsAssigned = "InstructorsAssigned";
    public const string CourseUpdated = "CourseUpdated";
    public const string CourseDeleted = "CourseDeleted";
    public const string TermOpened = "TermOpened";
    public const string TermClosed = "TermClosed";
    public const string TermReopened = "TermReopened";
    public const string TermArchived = "TermArchived";
    public const string DepartmentCreated = "DepartmentCreated";
    public const string DepartmentUpdated = "DepartmentUpdated";
    public const string DepartmentDeleted = "DepartmentDeleted";
    public const string DepartmentHeadAssigned = "DepartmentHeadAssigned";
    public const string FacultyUpdated = "FacultyUpdated";
    public const string ReportSubmitted = "ReportSubmitted";
    public const string ReportRevisionRequested = "ReportRevisionRequested";
    public const string ReportReturnedToDraft = "ReportReturnedToDraft";
    public const string TermReportSubmitted = "TermReportSubmitted";
    public const string TermReportRevisionRequested = "TermReportRevisionRequested";
    public const string TermReportReturnedToDraft = "TermReportReturnedToDraft";
    public const string ExemplarCountsChanged = "ExemplarCountsChanged";
    public const string BackupCreated = "BackupCreated";
    public const string BackupUploaded = "BackupUploaded";
    public const string BackupRestored = "BackupRestored";
    public const string BackupScheduleChanged = "BackupScheduleChanged";
    // [KAYIT] Sınav ve rapor işlemleri
    public const string ExamCreated = "ExamCreated";
    public const string ExamFilesUploaded = "ExamFilesUploaded";
    public const string StudentMatchingSaved = "StudentMatchingSaved";
    public const string GradesSaved = "GradesSaved";
    public const string ExamCompleted = "ExamCompleted";
    public const string ExamReset = "ExamReset";
    public const string ReportDownloaded = "ReportDownloaded";
    public const string AuditExported = "AuditExported";
}

public static class AuditReportExtensions
{
    /// <summary>[KAYIT] Sınav ya da dönem raporu indirildi (examId verilirse sınav, yoksa ders kaydı).</summary>
    public static Task LogReportDownloadAsync(this ControllerBase c, string report, string format, int courseId, int? examId = null)
        => c.HttpContext.RequestServices.GetRequiredService<AuditService>().LogAsync(AuditActions.ReportDownloaded,
            examId != null ? "Exam" : "Course", (examId ?? courseId).ToString(), null, new { Report = report, Format = format }, null, courseId: courseId);
}

/// <summary>
/// Denetim kaydı yazar. Kritik işlemler (kullanıcı/rol/şifre, asistan atama, dönem, bölüm başkanı, başarısız giriş)
/// buradan geçer. Eski/yeni değer JSON olarak saklanır; şifre ya da şifre özeti asla verilmemelidir.
/// </summary>
public class AuditService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public AuditService(AppDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    /// <summary>
    /// Kaydı yazar ve kaydeder. departmentId: kaydın ilgili olduğu bölüm (Bölüm Başkanı yalnızca kendi bölümünün
    /// kayıtlarını görür). userName/userId: oturum yoksa (ör. başarısız giriş) elle verilir.
    /// [KAYIT] courseId verilmezse varlıktan çıkarılır (Exam → sınavın dersi, Course, CourseInstructor); ders biliniyorsa ve bölüm
    /// verilmemişse dersin bölümü, o da yoksa işlemi yapan kullanıcının bölümü yazılır.
    /// </summary>
    /// <summary>
    /// Arka plan görevleri (Bologna aktarımları) kaydı istek bittikten sonra yazar; o anda HttpContext yoktur. Görevi başlatan
    /// istek bilgileri (IP, tarayıcı, istek, rol, kullanıcı) başlatırken <see cref="Capture"/> ile alınır, görevde <see cref="Use"/>
    /// ile etkinleştirilir; LogAsync HttpContext yoksa bunları yazar.
    /// </summary>
    /// <summary>
    /// Kaydın fakültesi: bölümden; yoksa kayıt bir fakülte, bölüm ya da kullanıcıysa onun fakültesi; o da yoksa işlemi yapanın
    /// fakültesi. Sistem çapındaki kayıtlarda (YZ ayarları, genel ayarlar) null kalır.
    /// </summary>
    private async Task<int?> FacultyOfAsync(string entity, string? entityId, int? departmentId, int? uid)
    {
        if (departmentId != null)
            return await _db.Departments.AsNoTracking().Where(d => d.Id == departmentId).Select(d => (int?)d.FacultyId).FirstOrDefaultAsync();
        if (int.TryParse(entityId, out var id))
        {
            switch (entity)
            {
                case "Faculty": return await _db.Faculties.AsNoTracking().AnyAsync(f => f.Id == id) ? id : null;
                case "Department": return await _db.Departments.AsNoTracking().Where(d => d.Id == id).Select(d => (int?)d.FacultyId).FirstOrDefaultAsync();
                case "User": return await UserFacultyAsync(id);
            }
        }
        return uid == null ? null : await UserFacultyAsync(uid.Value);
    }

    private async Task<int?> UserFacultyAsync(int userId) =>
        await _db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => u.FacultyId ?? _db.Departments.Where(d => d.Id == u.DepartmentId).Select(d => (int?)d.FacultyId).FirstOrDefault())
            .FirstOrDefaultAsync();

    public sealed record RequestSnapshot(string? Ip, string? Agent, string? Path, string? Role, string? UserName, int? UserId);

    private static readonly AsyncLocal<RequestSnapshot?> Ambient = new();

    public static RequestSnapshot? Capture(HttpContext? ctx)
    {
        if (ctx == null) return null;
        var p = ctx.User;
        int? uid = int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        return new RequestSnapshot(RequestInfo.Ip(ctx), RequestInfo.Agent(ctx), $"{ctx.Request.Method} {ctx.Request.Path}",
            RequestInfo.Role(p), p.Identity?.IsAuthenticated == true ? p.FindFirstValue(ClaimTypes.Name) : null,
            p.FindFirst(TokenService.SysAdminIdClaim) != null ? null : uid);
    }

    private sealed class Scope : IDisposable
    {
        private readonly RequestSnapshot? _prev;
        public Scope(RequestSnapshot? s) { _prev = Ambient.Value; Ambient.Value = s; }
        public void Dispose() => Ambient.Value = _prev;
    }

    public static IDisposable Use(RequestSnapshot? s) => new Scope(s);

    public async Task LogAsync(string action, string entity, string? entityId, object? oldValue, object? newValue, string? reason,
        int? departmentId = null, string? userName = null, int? userId = null, int? courseId = null)
    {
        var ctx = _http.HttpContext;
        var principal = ctx?.User;
        var amb = ctx == null ? Ambient.Value : null;
        int? uid = userId;
        string? uname = userName;
        if (principal?.Identity?.IsAuthenticated == true)
        {
            if (uid == null && int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)) uid = parsed;
            uname ??= principal.FindFirstValue(ClaimTypes.Name);
        }
        else if (amb != null)
        {
            uid ??= amb.UserId;
            uname ??= amb.UserName;
        }

        if (courseId == null)
        {
            courseId = AuditScope.ExtractCourseId(entity, entityId, null);
            if (courseId == null && entity == "Exam" && int.TryParse(entityId, out var examId))
                courseId = await _db.Exams.AsNoTracking().Where(e => e.Id == examId).Select(e => (int?)e.CourseId).FirstOrDefaultAsync();
        }
        if (departmentId == null && courseId != null)
            departmentId = await _db.Courses.AsNoTracking().Where(c => c.Id == courseId).Select(c => c.DepartmentId).FirstOrDefaultAsync();
        if (departmentId == null && uid != null)
            departmentId = await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.DepartmentId).FirstOrDefaultAsync();
        var facultyId = await FacultyOfAsync(entity, entityId, departmentId, uid);

        _db.AuditLogs.Add(new AuditLog
        {
            At = DateTime.UtcNow,
            UserId = uid,
            UserName = uname ?? "(anonim)",
            Action = action,
            Entity = entity,
            EntityId = entityId,
            OldValue = oldValue == null ? null : JsonSerializer.Serialize(oldValue, Json),
            NewValue = newValue == null ? null : JsonSerializer.Serialize(newValue, Json),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            Ip = ctx != null ? RequestInfo.Ip(ctx) : amb?.Ip,
            DepartmentId = departmentId,
            FacultyId = facultyId,
            CourseId = courseId,
            UserRole = ctx != null ? RequestInfo.Role(principal) : amb?.Role,
            UserAgent = ctx != null ? RequestInfo.Agent(ctx) : amb?.Agent,
            RequestPath = ctx != null ? $"{ctx.Request.Method} {ctx.Request.Path}" : amb?.Path,
        });
        await _db.SaveChangesAsync();
    }
}
