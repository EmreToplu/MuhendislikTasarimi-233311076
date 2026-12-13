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

/// <summary>
/// Hataları { message, code, detail } biçiminde JSON olarak döner. Beklenmeyen hatalarda kullanıcıya sebebi anlaşılır dille
/// yazılır; her hataya kısa bir hata numarası verilir (günlükte aynı numarayla aranabilir), teknik ayrıntı "detail" alanındadır.
/// </summary>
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
            // [YONETIM] yetkisiz istek denemesi güvenlik olaylarına yazılır
            if (ex.StatusCode == 403)
                await SecurityLog.WriteIsolatedAsync(ctx, SinavDegerlendirme.Api.Domain.SecurityEventType.Forbidden,
                    ctx.User.Identity?.Name ?? "(oturum yok)", ParseUserId(ctx), $"{ctx.Request.Method} {ctx.Request.Path}: {ex.Message}");
            // [YONETIM] sunucu taraflı (5xx) bilinen hatalar da hata kayıtlarına yazılır (ör. yapay zekâ servisi yanıt vermedi)
            if (ex.StatusCode >= 500)
                await PersistErrorAsync(ctx, Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), ex.StatusCode, ex.Code ?? "API_ERROR", ex.Message, ex);
            ctx.Response.StatusCode = ex.StatusCode;
            await ctx.Response.WriteAsJsonAsync(new { message = ex.Message, code = ex.Code, detail = ex.Detail });
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // Kullanıcı sayfadan ayrıldı; yanıt yazılmaz.
        }
        catch (Exception ex)
        {
            var id = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            _logger.LogError(ex, "Beklenmeyen hata [{ErrorId}] {Method} {Path}", id, ctx.Request.Method, ctx.Request.Path);
            var (status, code, message) = await DescribeAsync(ex, ctx);
            await PersistErrorAsync(ctx, id, status, code, message, ex);   // [YONETIM] panelde hata numarasıyla aranır
            if (ctx.Response.HasStarted) return;
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new
            {
                message = $"{message} (Hata numarası: {id})",
                code,
                detail = $"{ex.GetType().Name}: {ex.Message}{(ex.InnerException != null ? $" → {ex.InnerException.GetType().Name}: {ex.InnerException.Message}" : "")}",
            });
        }
    }

    private static int? ParseUserId(HttpContext ctx)
        => int.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>[YONETIM] Beklenmeyen hatayı ErrorLogs tablosuna yazar (veritabanı yoksa sessizce geçer).</summary>
    private async Task PersistErrorAsync(HttpContext ctx, string id, int status, string code, string message, Exception ex)
    {
        if (code == "DB_UNAVAILABLE") return;
        try
        {
            using var scope = ctx.RequestServices.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SinavDegerlendirme.Api.Data.AppDbContext>();
            var detail = ex is ApiException api && api.Detail != null ? api.Detail + "\n\n" + ex : ex.ToString();
            var query = ctx.Request.QueryString.Value;
            db.ErrorLogs.Add(new SinavDegerlendirme.Api.Domain.ErrorLog
            {
                ErrorNo = id, At = DateTime.UtcNow, Status = status, Code = code,
                Method = ctx.Request.Method, Path = ctx.Request.Path.Value ?? "", UserId = ParseUserId(ctx),
                Message = message, Detail = detail.Length > 12000 ? detail[..12000] : detail,
                Query = string.IsNullOrEmpty(query) ? null : query.Length > 1000 ? query[..1000] : query,
                Ip = RequestInfo.Ip(ctx), UserAgent = RequestInfo.Agent(ctx), UserName = ctx.User.Identity?.Name,
                UserRole = RequestInfo.Role(ctx.User), TraceId = ctx.TraceIdentifier,
            });
            await db.SaveChangesAsync();
        }
        catch (Exception logEx) { _logger.LogWarning("Hata kaydı veritabanına yazılamadı: {Message}", logEx.Message); }
    }

    /// <summary>Beklenmeyen hatayı kullanıcının anlayacağı bir açıklamaya çevirir.</summary>
    private async Task<(int Status, string Code, string Message)> DescribeAsync(Exception ex, HttpContext ctx)
    {
        var pg = ex as Npgsql.PostgresException ?? ex.InnerException as Npgsql.PostgresException;
        // Bağlantı kopması / sunucu kapanması (08xxx, 57Pxx) ya da EF'nin "geçici hata" sarmalı: veritabanına ulaşılamıyor
        var unavailable = (pg != null && (pg.SqlState.StartsWith("08") || pg.SqlState.StartsWith("57P")))
                          || (ex is InvalidOperationException && ex.Message.Contains("transient failure"));
        if (unavailable)
            return (503, "DB_UNAVAILABLE", "Veritabanına bağlanılamadı. Docker'da veritabanı (db) hizmetinin çalıştığını kontrol edin, sonra sayfayı yenileyin.");
        if (pg != null)
        {
            return pg.SqlState switch
            {
                "23505" => (409, "DB_DUPLICATE", "Aynı bilgilerle kayıtlı başka bir kayıt var; işlem yapılmadı. Bilgileri değiştirip tekrar deneyin."),
                "23503" => (409, "DB_IN_USE", "Bu kayıt başka kayıtlarla bağlantılı olduğu için işlem yapılamadı (örneğin derse bağlı sınavlar var)."),
                "23502" or "23514" => (400, "DB_INVALID", "Kaydedilmek istenen bilgilerden biri eksik ya da geçersiz."),
                "42P01" or "42703" => (500, "DB_SCHEMA", "Veritabanı yapısı uygulamanın bu sürümüyle uyuşmuyor. Uygulamayı güncelleyip (guncelle.bat) yeniden başlatın."),
                _ => (500, "DB_ERROR", "Veritabanı işlemi başarısız oldu. Sayfayı yenileyip tekrar deneyin."),
            };
        }
        if (ex is Npgsql.NpgsqlException || ex.InnerException is Npgsql.NpgsqlException || ex is System.Net.Sockets.SocketException)
            return (503, "DB_UNAVAILABLE", "Veritabanına bağlanılamadı. Docker'da veritabanı (db) hizmetinin çalıştığını kontrol edin, sonra sayfayı yenileyin.");
        if (ex is TimeoutException || ex is TaskCanceledException)
            return (504, "TIMEOUT", "İşlem zaman aşımına uğradı. Biraz sonra tekrar deneyin.");
        if (ex is InvalidOperationException && ex.Message.Contains("Sequence contains no elements"))
        {
            // Çoğunlukla: veritabanı sıfırlandı ve API yeniden başlatılmadı; varsayılan kayıtlar eksik. Eksikleri şimdi kur.
            var healed = false;
            try
            {
                using var scope = ctx.RequestServices.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SinavDegerlendirme.Api.Data.AppDbContext>();
                await SinavDegerlendirme.Api.Data.Seed.RunAsync(db, _logger);
                healed = true;
            }
            catch (Exception seedEx) { _logger.LogError(seedEx, "Eksik varsayılan kayıtlar oluşturulamadı"); }
            return healed
                ? (503, "DEFAULTS_RESTORED", "Gerekli bir varsayılan kayıt veritabanında yoktu (veritabanı sıfırlandıktan sonra API yeniden başlatılmamış olabilir). Eksik varsayılanlar şimdi oluşturuldu; sayfayı yenileyin.")
                : (500, "DEFAULTS_MISSING", "Gerekli bir varsayılan kayıt veritabanında yok. API'yi yeniden başlatın (docker compose restart api), sonra sayfayı yenileyin.");
        }
        if (ex is System.Security.Cryptography.CryptographicException)
            return (500, "CRYPTO", "Şifreli bir kayıt çözülemedi (örneğin YZ API anahtarı başka bir kurulumda eklenmiş olabilir). İlgili kaydı silip yeniden ekleyin.");
        if (ex is IOException)
            return (500, "FILE_ERROR", "Bir dosya okunamadı ya da yazılamadı. Dosyanın açık olmadığını ve diskte yer olduğunu kontrol edin.");
        return (500, "UNEXPECTED", "Sunucuda beklenmeyen bir hata oluştu. Sayfayı yenileyip tekrar deneyin; sürerse bu numarayı sistem sorumlusuna iletin.");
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

    // [YETKI] Belirteçteki rol iddiası (ClaimTypes.Role) yetki kararında kullanılmaz: rol değişince 8 saat eski kalabilir.
    // Rol her zaman veritabanından okunur (CourseAccessService.GetSubjectAsync / EnsureDeanAsync).
}
