using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YZ] GeminiService'in yardımcısı: yapay zekâ açık mı denetimi (SystemSettings.AiEnabled) ve her çağrının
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
        return settings?.AiEnabled ?? true;
    }

    /// <summary>Kapalıysa 409 AI_DISABLED.</summary>
    public async Task EnsureEnabledAsync()
    {
        if (!await IsEnabledAsync())
            throw new ApiException(409, "Yapay zekâ özellikleri yönetici tarafından kapatılmış.") { Code = "AI_DISABLED" };
    }

    public virtual async Task LogAsync(string feature, string model, string? modelVersion, int promptChars, int responseChars, bool success, string? errorCode)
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
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "YZ isteği kaydı yazılamadı");   // kayıt hatası YZ işlemini engellemez
        }
    }
}
