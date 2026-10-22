using System.Security.Claims;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>Kullanıcıya gösterilecek, durum kodu belli hata.</summary>
public class ApiException : Exception
{
    public int StatusCode { get; }
    /// <summary>Makinece okunabilir hata kodu (ör. GEMINI_KEY_MISSING). İsteğe bağlı.</summary>
    public string? Code { get; init; }
    /// <summary>Teknik ayrıntı (sunucudan dönen ham hata vb.). Arayüzde "Teknik ayrıntı" altında gösterilir.</summary>
    public string? Detail { get; init; }
    /// <summary>Karşı sunucunun bildirdiği yeniden deneme süresi (sn), varsa (ör. Gemini kota hatası).</summary>
    public int? RetryAfterSeconds { get; init; }
    public ApiException(int statusCode, string message) : base(message) => StatusCode = statusCode;

    public static ApiException BadRequest(string m) => new(400, m);
    public static ApiException Forbidden(string m = "Bu işlem için yetkiniz yok.") => new(403, m);
    public static ApiException NotFound(string m = "Kayıt bulunamadı.") => new(404, m);
}

/// <summary>Hataları { message } biçiminde JSON olarak döner.</summary>
public class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task Invoke(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (ApiException ex)
        {
            if (ex.Code != null || ex.Detail != null)
                _logger.LogWarning("API hatası {Status} {Code}: {Message} | {Detail}", ex.StatusCode, ex.Code, ex.Message, ex.Detail);
            ctx.Response.StatusCode = ex.StatusCode;
            await ctx.Response.WriteAsJsonAsync(new { message = ex.Message, code = ex.Code, detail = ex.Detail });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Beklenmeyen hata");
            ctx.Response.StatusCode = 500;
            await ctx.Response.WriteAsJsonAsync(new { message = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin." });
        }
    }
}

/// <summary>
/// İlk girişte veya şifresi sıfırlanmış kullanıcı, şifresini değiştirene kadar
/// /api/auth dışındaki hiçbir uca erişemez.
/// </summary>
public class MustChangePasswordMiddleware
{
    private readonly RequestDelegate _next;
    public MustChangePasswordMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (ctx.User.Identity?.IsAuthenticated == true
            && ctx.User.FindFirst(TokenService.MustChangeClaim)?.Value == "1"
            && path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.StatusCode = 403;
            await ctx.Response.WriteAsJsonAsync(new { message = "Devam etmeden önce şifrenizi değiştirmelisiniz." });
            return;
        }
        await _next(ctx);
    }
}

public static class ClaimsExtensions
{
    public static int UserId(this ClaimsPrincipal user)
    {
        var v = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("nameid") ?? user.FindFirstValue("sub");
        return int.Parse(v ?? throw new ApiException(401, "Oturum bulunamadı."));
    }

    public static UserRole Role(this ClaimsPrincipal user)
    {
        var v = user.FindFirstValue(ClaimTypes.Role) ?? user.FindFirstValue("role");
        return Enum.TryParse<UserRole>(v, out var r) ? r : UserRole.Instructor;
    }
}
