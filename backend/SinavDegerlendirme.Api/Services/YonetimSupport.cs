using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

// [YONETIM] Yönetim paneli için ortak altyapı: ayar önbelleği (şifre politikası, bakım modu, duyuru), bakım ara katmanı,
// yönetici yetki özniteliği ve güvenlik olayı kaydı.

/// <summary>Sık okunan sistem ayarlarının bellek kopyası. Açılışta ve panelden her kayıtta yenilenir.</summary>
public static class SystemSettingsCache
{
    public sealed record Snapshot(bool Maintenance, string MaintenanceMessage, string Announcement);
    private static volatile Snapshot _current = new(false, "", "");
    public static Snapshot Current => _current;

    public static async Task LoadAsync(AppDbContext db)
    {
        var s = await db.SystemSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (s == null) return;
        Apply(s);
    }

    public static void Apply(SystemSettings s)
    {
        _current = new Snapshot(s.MaintenanceMode, s.MaintenanceMessage ?? "", s.Announcement ?? "");
        PasswordPolicy.Apply(PasswordPolicy.From(s.PasswordMinLength, s.TempPasswordHours, s.LockoutThreshold, s.ExtraCommonPasswords));
    }
}

/// <summary>
/// Bakım modunda ana sitenin uçları 503 (MAINTENANCE) döner. Yönetim paneli uçları, sistem durumu ve sağlık ucu açık kalır.
/// </summary>
public class MaintenanceMiddleware
{
    private readonly RequestDelegate _next;
    public MaintenanceMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        var snap = SystemSettingsCache.Current;
        if (snap.Maintenance
            && path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/sysadmin", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/system/status", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.StatusCode = 503;
            var msg = string.IsNullOrWhiteSpace(snap.MaintenanceMessage)
                ? "Sistem bakımda. Kısa süre sonra yeniden deneyin."
                : snap.MaintenanceMessage;
            await ctx.Response.WriteAsJsonAsync(new { message = msg, code = "MAINTENANCE" });
            return;
        }
        await _next(ctx);
    }
}

/// <summary>
/// Yönetim paneli uçlarının özniteliği: yalnızca yönetici şemasıyla doğrulanmış oturum. Şifresini değiştirmesi gereken
/// yönetici yalnızca auth uçlarını kullanabilir.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class SysAdminAuthAttribute : AuthorizeAttribute, IAsyncActionFilter
{
    public SysAdminAuthAttribute() { AuthenticationSchemes = TokenService.SysAdminScheme; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var allowAnon = context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any();
        var path = context.HttpContext.Request.Path.Value ?? "";
        if (!allowAnon && user.FindFirst(TokenService.MustChangeClaim)?.Value == "1"
            && !path.StartsWith("/api/sysadmin/auth", StringComparison.OrdinalIgnoreCase))
        {
            context.Result = new ObjectResult(new { message = "Devam etmeden önce şifrenizi değiştirmelisiniz.", code = "MUST_CHANGE_PASSWORD" }) { StatusCode = 403 };
            return;
        }
        await next();
    }
}

public static class SysAdminClaims
{
    public static int SysAdminId(this System.Security.Claims.ClaimsPrincipal user)
        => int.TryParse(user.FindFirst(TokenService.SysAdminIdClaim)?.Value, out var id) ? id : throw new ApiException(401, "Yönetici oturumu bulunamadı.");
}

/// <summary>Güvenlik olaylarını yazar (hata olursa isteği bozmaz).</summary>
public static class SecurityLog
{
    public static async Task WriteAsync(AppDbContext db, HttpContext? ctx, SecurityEventType type, string account, int? userId, string detail)
    {
        try
        {
            db.SecurityEvents.Add(new SecurityEvent
            {
                At = DateTime.UtcNow,
                Type = type,
                Account = account.Length > 200 ? account[..200] : account,
                UserId = userId,
                Ip = RequestInfo.Ip(ctx) ?? "",
                Path = ctx?.Request.Path.Value ?? "",
                Detail = detail.Length > 500 ? detail[..500] : detail,
            });
            await db.SaveChangesAsync();
        }
        catch { /* güvenlik kaydı yazılamazsa asıl işlem sürer */ }
    }

    /// <summary>Ayrı bir kapsamda yazar (izlenen varlıkları kirletmemek için; ara katmanlardan çağrılır).</summary>
    public static async Task WriteIsolatedAsync(HttpContext ctx, SecurityEventType type, string account, int? userId, string detail)
    {
        try
        {
            using var scope = ctx.RequestServices.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await WriteAsync(db, ctx, type, account, userId, detail);
        }
        catch { }
    }
}

/// <summary>[YONETIM] Kayıtlar için istek bilgileri: IP (ters vekil arkasında X-Forwarded-For'dan), tarayıcı, rol adı.</summary>
public static class RequestInfo
{
    public static string? Ip(HttpContext? ctx) => ctx?.Connection.RemoteIpAddress?.ToString();

    public static string? Agent(HttpContext? ctx)
    {
        var ua = ctx?.Request.Headers.UserAgent.ToString();
        return string.IsNullOrWhiteSpace(ua) ? null : ua.Length > 400 ? ua[..400] : ua;
    }

    public static string? Role(System.Security.Claims.ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return null;
        if (user.FindFirst(TokenService.SysAdminIdClaim) != null) return "Sistem yöneticisi";
        return user.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value switch
        {
            "Dean" => "Dekan",
            "DepartmentHead" => "Bölüm başkanı",
            "Instructor" => "Öğretim elemanı",
            "Assistant" => "Asistan",
            var r => r,
        };
    }
}
