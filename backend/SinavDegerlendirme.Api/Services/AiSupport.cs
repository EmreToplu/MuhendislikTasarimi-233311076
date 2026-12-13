using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YZ] GeminiService'in asistanı: yapay zekâ açık mı denetimi (SystemSettings.AiEnabled) ve her çağrının
/// kaydı (AiRequestLog). Paralel isteklerde DbContext çakışmaması için her işlem kendi kapsamını (scope) açar.
/// Yapay zekâ yalnızca öneri üretir; bu sınıf ve YZ servisleri not alanlarına dokunmaz.
/// </summary>
public class AiSupport
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<AiSupport> _log;

    public AiSupport(IServiceScopeFactory scopes, IHttpContextAccessor http, ILogger<AiSupport> log)
    {
        _scopes = scopes;
        _http = http;
        _log = log;
    }

    public virtual async Task<bool> IsEnabledAsync()
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
        if (!(settings?.AiEnabled ?? true)) return false;
        return (await UnitDisabledReasonAsync(db)) == null;
    }

    /// <summary>
    /// [YONETIM] İsteği yapan kullanıcının bölümü ya da fakültesi için yapay zekâ kapatılmışsa açıklama döner (açıksa null).
    /// </summary>
    private async Task<string?> UnitDisabledReasonAsync(AppDbContext db)
    {
        var user = _http.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true) return null;
        if (!int.TryParse(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid)) return null;
        var u = await db.Users.AsNoTracking().Where(x => x.Id == uid).Select(x => new { x.DepartmentId, x.FacultyId }).FirstOrDefaultAsync();
        if (u == null) return null;
        int? facultyId = u.FacultyId;
        if (u.DepartmentId != null)
        {
            var d = await db.Departments.AsNoTracking().Where(x => x.Id == u.DepartmentId).Select(x => new { x.AiEnabled, x.FacultyId }).FirstOrDefaultAsync();
            if (d != null && !d.AiEnabled) return "Yapay zekâ özellikleri bölümünüz için sistem yöneticisi tarafından kapatılmış.";
            facultyId ??= d?.FacultyId;
        }
        if (facultyId != null && !await db.Faculties.AsNoTracking().Where(f => f.Id == facultyId).Select(f => f.AiEnabled).FirstOrDefaultAsync())
            return "Yapay zekâ özellikleri fakülteniz için sistem yöneticisi tarafından kapatılmış.";
        return null;
    }

    /// <summary>Kapalıysa 409 AI_DISABLED. İleti, kapatmanın sistem genelinde mi yoksa birim için mi yapıldığını söyler.</summary>
    public async Task EnsureEnabledAsync()
    {
        if (await IsEnabledAsync()) return;
        throw new ApiException(409, await DisabledMessageAsync()) { Code = "AI_DISABLED" };
    }

    protected virtual async Task<string> DisabledMessageAsync()
    {
        const string genel = "Yapay zekâ özellikleri sistem yöneticisi tarafından kapatılmış.";
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
            if (!(settings?.AiEnabled ?? true)) return genel;
            return await UnitDisabledReasonAsync(db) ?? genel;
        }
        catch { return genel; }
    }

    public virtual async Task LogAsync(string feature, string model, string? modelVersion, int promptChars, int responseChars, bool success, string? errorCode,
        long durationMs = 0, string? errorMessage = null, string? apiKey = null)
    {
        try
        {
            int? userId = null;
            var user = _http.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated == true) userId = user.UserId();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AiRequestLogs.Add(new AiRequestLog
            {
                At = DateTime.UtcNow, UserId = userId, Feature = feature, Model = model, ModelVersion = modelVersion,
                PromptChars = promptChars, ResponseChars = responseChars, Success = success, ErrorCode = errorCode,
                Ip = RequestInfo.Ip(_http.HttpContext), UserAgent = RequestInfo.Agent(_http.HttpContext),
                RequestPath = _http.HttpContext == null ? null : $"{_http.HttpContext.Request.Method} {_http.HttpContext.Request.Path}",
                DurationMs = durationMs,
                ApiKey = apiKey == null ? null : apiKey.Length > 120 ? apiKey[..120] : apiKey,
                ErrorMessage = errorMessage == null ? null : errorMessage.Length > 2000 ? errorMessage[..2000] : errorMessage,
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "YZ isteği kaydı yazılamadı");   // kayıt hatası YZ işlemini engellemez
        }
    }
}
