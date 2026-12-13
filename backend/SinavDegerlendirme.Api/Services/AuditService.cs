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
    public async Task LogAsync(string action, string entity, string? entityId, object? oldValue, object? newValue, string? reason,
        int? departmentId = null, string? userName = null, int? userId = null, int? courseId = null)
    {
        var ctx = _http.HttpContext;
        var principal = ctx?.User;
        int? uid = userId;
        string? uname = userName;
        if (principal?.Identity?.IsAuthenticated == true)
        {
            if (uid == null && int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)) uid = parsed;
            uname ??= principal.FindFirstValue(ClaimTypes.Name);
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
            Ip = RequestInfo.Ip(ctx),
            DepartmentId = departmentId,
            CourseId = courseId,
            UserRole = RequestInfo.Role(principal),
            UserAgent = RequestInfo.Agent(ctx),
            RequestPath = ctx == null ? null : $"{ctx.Request.Method} {ctx.Request.Path}",
        });
        await _db.SaveChangesAsync();
    }
}
