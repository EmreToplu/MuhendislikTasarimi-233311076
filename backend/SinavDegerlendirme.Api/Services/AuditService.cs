using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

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
    public const string BackupCreated = "BackupCreated";
    public const string BackupUploaded = "BackupUploaded";
    public const string BackupRestored = "BackupRestored";
    public const string BackupScheduleChanged = "BackupScheduleChanged";
}

/// <summary>
/// Denetim kaydı yazar. Kritik işlemler (kullanıcı/rol/şifre, yardımcı atama, dönem, bölüm başkanı, başarısız giriş)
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
    /// </summary>
    public async Task LogAsync(string action, string entity, string? entityId, object? oldValue, object? newValue, string? reason,
        int? departmentId = null, string? userName = null, int? userId = null)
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
            Ip = ctx?.Connection.RemoteIpAddress?.ToString(),
            DepartmentId = departmentId,
        });
        await _db.SaveChangesAsync();
    }
}
