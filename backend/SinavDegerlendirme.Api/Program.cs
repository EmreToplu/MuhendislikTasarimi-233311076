using Microsoft.AspNetCore.DataProtection;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- Veritabanı
// SplitQuery: sınav yüklenirken 5 alt tablo (anahtar, optik, sonuç, soru-çıktı, proje) tek JOIN yerine
// ayrı sorgularla gelir. Tek JOIN'de satır sayısı bu tabloların çarpımı kadar büyüyordu (kartezyen patlama).
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default"),
        npg => npg.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

// ---------------------------------------------------------------- Kimlik doğrulama (JWT)
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key en az 32 karakter olmalıdır (appsettings.json veya Jwt__Key ortam değişkeni).");
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = true;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Issuer,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        // [KABUL] Yedekten geri yüklemeden önce verilmiş oturumlar geçersiz (kullanıcılar yeniden giriş yapar)
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = ctx =>
            {
                var backups = ctx.HttpContext.RequestServices.GetRequiredService<BackupService>();
                if (!backups.IsTokenValid(ctx.Principal?.FindFirst("iat")?.Value))
                    ctx.Fail("Oturum geri yüklemeden önce açılmış.");
                return Task.CompletedTask;
            },
        };
        // [SIFRE] Şifre değişimi/sıfırlamasından önce açılmış oturumlar geçersiz
        var prev = o.Events.OnTokenValidated;
        o.Events.OnTokenValidated = async ctx =>
        {
            await prev(ctx);
            if (ctx.Result != null || ctx.Principal == null) return;
            var sp = ctx.HttpContext.RequestServices;
            var idStr = ctx.Principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!int.TryParse(idStr, out var uid)) return;
            var ok = await sp.GetRequiredService<SessionGate>()
                .IsTokenValidAsync(sp.GetRequiredService<SinavDegerlendirme.Api.Data.AppDbContext>(), uid, ctx.Principal.FindFirst("iat")?.Value);
            if (!ok) ctx.Fail("Şifre değiştirildiği için oturum sonlandırıldı.");
        };
    });
// [YONETIM] Yönetim paneli şeması (ayrı hedef + türetilmiş anahtar). Yalnızca [SysAdminAuth] uçlarında kullanılır.
builder.Services.AddAuthentication().AddJwtBearer(TokenService.SysAdminScheme, o =>
{
    o.MapInboundClaims = true;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwt.Issuer,
        ValidateAudience = true,
        ValidAudience = TokenService.SysAdminAudience(jwt),
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(TokenService.SysAdminKey(jwt)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
    };
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var idStr = ctx.Principal?.FindFirst(TokenService.SysAdminIdClaim)?.Value;
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (!int.TryParse(idStr, out var id)) { ctx.Fail("Geçersiz yönetici oturumu."); return; }
            var a = await db.SystemAdmins.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (a == null || !a.IsActive) { ctx.Fail("Yönetici hesabı pasif."); return; }
            if (a.SessionsValidAfter != null && long.TryParse(ctx.Principal!.FindFirst("iat")?.Value, out var iat)
                && iat < new DateTimeOffset(DateTime.SpecifyKind(a.SessionsValidAfter.Value, DateTimeKind.Utc)).ToUnixTimeSeconds())
                ctx.Fail("Şifre değiştirildiği için oturum sonlandırıldı.");
        },
    };
});

// [YETKI] Varsayılan politika: [AllowAnonymous] olmayan her uç oturum ister (yeni bir uçta [Authorize] unutulsa bile).
builder.Services.AddAuthorization(o =>
{
    o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

// Girişe basit hız sınırı: aynı IP'den dakikada 20 deneme
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "bilinmiyor",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

// ---------------------------------------------------------------- Servisler
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<SessionGate>();   // [SIFRE]
builder.Services.AddScoped<CourseAccessService>();
builder.Services.AddScoped<ExamService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<TermService>();
builder.Services.AddScoped<ExcelReportService>();
builder.Services.AddScoped<AutoMatchService>();
builder.Services.AddScoped<ExamAnalysisService>();
// [ROLLER]
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuditPresenter>();
builder.Services.AddScoped<TermGuard>();
builder.Services.AddScoped<OrganizationService>();
// [YZ] Bologna aktarımı (kaynak soyutlaması: şimdilik CSV), YZ cevap anahtarı, YZ kaydı/denetimi
builder.Services.AddSingleton<IBolognaSource, CsvBolognaSource>();
builder.Services.AddScoped<BolognaService>();
builder.Services.AddHttpClient<SinavDegerlendirme.Api.Services.BolognaCatalogService>();
builder.Services.AddSingleton<SinavDegerlendirme.Api.Services.BolognaSyncJobs>();
builder.Services.AddSingleton<SinavDegerlendirme.Api.Services.BolognaImportJobs>();   // [YONETIM] Birimler sayfasından toplu aktarım
builder.Services.AddHttpClient("bologna", c =>
{
    c.Timeout = TimeSpan.FromSeconds(40);
    c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (SinavDegerlendirme; Bologna birimler)");
});
builder.Services.AddScoped<AnswerKeyAiService>();
builder.Services.AddSingleton<QuestionFileStore>(); // soru dosyaları yalnızca bellekte (veritabanına yazılmaz)
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<AiSupport>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService<BackupScheduler>();
// [RAPOR]
builder.Services.AddScoped<SinavDegerlendirme.Api.Services.Reports.ReportExportService>();
builder.Services.AddScoped<ImprovementService>();
builder.Services.AddScoped<TermReportService>(); // [RAPOR2]
builder.Services.AddScoped<OrgReportService>();   // [RAPOR2]
builder.Services.AddScoped<ReportCenterService>();   // [RAPOR] başkan/dekan rapor merkezi
builder.Services.AddScoped<ReportFlowService>();  // [RAPOR] gönderim akışı
builder.Services.AddScoped<OpticalLayoutService>();   // [YONETIM]

// Google Gemini (öğrenme çıktısı otomatik eşleştirme). Anahtar: .env → GEMINI_API_KEY (bkz. README)
builder.Services.AddSingleton(builder.Configuration.GetSection("Gemini").Get<GeminiOptions>() ?? new GeminiOptions());
builder.Services.AddHttpClient<GeminiService>();
builder.Services.AddScoped<AiKeyStore>();
builder.Services.AddScoped<IAiKeySource>(sp => sp.GetRequiredService<AiKeyStore>());
builder.Services.AddScoped<AiModelStore>();
builder.Services.AddScoped<IAiModelSource>(sp => sp.GetRequiredService<AiModelStore>());
// [YZ] Gemini anahtarları DataProtection ile şifrelenir; anahtar halkası konteyner yeniden kurulunca kaybolmasın diye kalıcı yerde tutulur.
// [CANLI] DataProtection:KeysDirectory verilmişse (Docker Compose) klasöre, verilmemişse (Render gibi diski kalıcı olmayan ortam) veritabanına yazılır.
var dpBuilder = builder.Services.AddDataProtection(); // uygulama adı değiştirilmez: mevcut şifreli anahtarlar okunabilir kalsın
var dpDir = builder.Configuration["DataProtection:KeysDirectory"];
if (!string.IsNullOrWhiteSpace(dpDir))
    dpBuilder.PersistKeysToFileSystem(new DirectoryInfo(dpDir));
else
{
    var dpConn = builder.Configuration.GetConnectionString("Default")!;
    builder.Services.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlRepository = new DbXmlRepository(dpConn));
}

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ---------------------------------------------------------------- Veritabanını hazırla
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    for (int attempt = 1; ; attempt++)
    {
        try
        {
            await db.Database.EnsureCreatedAsync();
            await SchemaUpgrade.RunAsync(db, logger);
            await Seed.RunAsync(db, logger);
            await SinavDegerlendirme.Api.Services.SystemSettingsCache.LoadAsync(db);   // [YONETIM] şifre politikası, bakım modu
            break;
        }
        catch (Exception ex) when (attempt < 15)
        {
            logger.LogWarning("Veritabanına bağlanılamadı ({Attempt}/15): {Message}. 3 sn sonra tekrar denenecek.", attempt, ex.Message);
            await Task.Delay(3000);
        }
    }
}

// ---------------------------------------------------------------- HTTP hattı
var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
forwarded.KnownNetworks.Clear();
forwarded.KnownProxies.Clear();
app.UseForwardedHeaders(forwarded);

app.UseMiddleware<ErrorHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseMiddleware<MaintenanceMiddleware>();   // [YONETIM] bakım modunda akademik uçlar 503
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

app.Run();

public partial class Program { }
