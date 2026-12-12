using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [KABUL] Yedek listesi, yedek alma, indirme, dosya yükleme, geri yükleme ve otomatik yedek ayarı.
/// [YONETIM] Dekanlıktan yönetim paneline taşındı: yalnızca sistem yöneticisi (geri yükleme tüm veriyi değiştirir).
/// </summary>
[ApiController]
[SysAdminAuth]
[Route("api/sysadmin/backups")]
public class BackupController : ControllerBase
{
    private readonly CourseAccessService _access;
    private readonly BackupService _backups;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public BackupController(CourseAccessService access, BackupService backups, AppDbContext db, AuditService audit)
    {
        _access = access;
        _backups = backups;
        _db = db;
        _audit = audit;
    }

    // [YONETIM] Yetki [SysAdminAuth] özniteliğiyle denetlenir (yalnızca yönetim paneli oturumu).
    private static Task RequireDeanAsync() => Task.CompletedTask;

    private async Task RequireAvailableAsync()
    {
        var reason = await _backups.UnavailableReasonAsync();
        if (reason != null) throw new ApiException(503, reason) { Code = "BACKUP_UNAVAILABLE" };
    }

    private string PathOf(string name)
    {
        if (!BackupLogic.IsBackupName(name)) throw ApiException.NotFound("Yedek dosyası bulunamadı.");
        var path = Path.Combine(_backups.Directory, name);
        if (!System.IO.File.Exists(path)) throw ApiException.NotFound("Yedek dosyası bulunamadı.");
        return path;
    }

    [HttpGet]
    public async Task<BackupStatusDto> List()
    {
        await RequireDeanAsync();
        var settings = await Seed.SettingsAsync(_db);
        var schedule = new BackupScheduleDto(settings.BackupIntervalHours, settings.BackupTime, settings.BackupRetentionDays);
        var next = BackupLogic.NextSlotUtc(DateTime.UtcNow, settings.BackupIntervalHours, settings.BackupTime);

        var reason = await _backups.UnavailableReasonAsync();
        var files = !Directory.Exists(_backups.Directory) ? new List<BackupFileDto>()
            : new DirectoryInfo(_backups.Directory).EnumerateFiles("*.dump")
                .Where(f => BackupLogic.IsBackupName(f.Name))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(200)
                .Select(f => new BackupFileDto(f.Name, f.Length, DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc), BackupLogic.KindOf(f.Name)))
                .ToList();
        var last = files.Count > 0 ? files[0].CreatedAt : (DateTime?)null;
        var staleAfter = TimeSpan.FromHours(settings.BackupIntervalHours * 1.5);
        var (stale, hours, warning) = BackupLogic.Evaluate(last, DateTime.UtcNow, staleAfter < BackupLogic.StaleAfter ? BackupLogic.StaleAfter : staleAfter);
        return new BackupStatusDto(reason == null, files, last, hours, stale, reason ?? warning, BackupLogic.RestoreHelp, schedule,
            reason == null ? next : null);
    }

    [HttpPost]
    public async Task<BackupFileDto> Create(CancellationToken ct)
    {
        await RequireDeanAsync();
        await RequireAvailableAsync();
        var name = await _backups.CreateAsync("elle", ct);
        await _audit.LogAsync(AuditActions.BackupCreated, "Backup", name, null, new { Dosya = name }, null);
        return Describe(name);
    }

    [HttpGet("{name}/download")]
    public async Task<IActionResult> Download(string name)
    {
        await RequireDeanAsync();
        var path = PathOf(name);
        return PhysicalFile(path, "application/octet-stream", name);
    }

    [HttpPost("{name}/restore")]
    public async Task<object> Restore(string name, CancellationToken ct)
    {
        await RequireDeanAsync();
        await RequireAvailableAsync();
        PathOf(name);
        var who = User.Identity?.Name;
        var before = await _backups.RestoreAsync(name, ct);
        await LogRestoreAsync(name, before, who);
        return new { before };
    }

    /// <summary>Bilgisayardan seçilen .dump dosyasını doğrular, yedekler arasına kaydeder ve geri yükler.</summary>
    [HttpPost("upload")]
    [RequestSizeLimit(2L * 1024 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024)]
    public async Task<object> Upload(IFormFile file, [FromForm] bool restore, CancellationToken ct)
    {
        await RequireDeanAsync();
        await RequireAvailableAsync();
        if (file == null || file.Length == 0) throw ApiException.BadRequest("Dosya seçilmedi.");
        string name;
        await using (var s = file.OpenReadStream()) name = await _backups.SaveUploadAsync(s, ct);
        await _audit.LogAsync(AuditActions.BackupUploaded, "Backup", name, null, new { Dosya = name, Kaynak = file.FileName }, null);
        if (!restore) return new { name, before = (string?)null };
        var who = User.Identity?.Name;
        var before = await _backups.RestoreAsync(name, ct);
        await LogRestoreAsync(name, before, who);
        return new { name, before };
    }

    [HttpPut("schedule")]
    public async Task<BackupScheduleDto> SaveSchedule(BackupScheduleDto req)
    {
        await RequireDeanAsync();
        if (!BackupLogic.AllowedIntervals.Contains(req.IntervalHours)) throw ApiException.BadRequest("Geçersiz yedek aralığı.");
        var minutes = BackupLogic.ParseTime(req.Time) ?? throw ApiException.BadRequest("Saat SS:dd biçiminde olmalı.");
        if (req.RetentionDays is < 1 or > 365) throw ApiException.BadRequest("Saklama süresi 1-365 gün olmalı.");
        var time = $"{minutes / 60:00}:{minutes % 60:00}";
        var s = await Seed.SettingsAsync(_db);
        var old = new BackupScheduleDto(s.BackupIntervalHours, s.BackupTime, s.BackupRetentionDays);
        s.BackupIntervalHours = req.IntervalHours;
        s.BackupTime = time;
        s.BackupRetentionDays = req.RetentionDays;
        await _db.SaveChangesAsync();
        var now = new BackupScheduleDto(s.BackupIntervalHours, s.BackupTime, s.BackupRetentionDays);
        await _audit.LogAsync(AuditActions.BackupScheduleChanged, "Backup", null, old, now, null);
        return now;
    }

    private async Task LogRestoreAsync(string name, string before, string? who)
    {
        // Geri yüklenen veritabanında oturumdaki kullanıcı bulunmayabilir; kayıt yalnızca adla yazılır
        try { await _audit.LogAsync(AuditActions.BackupRestored, "Backup", name, null, new { Dosya = name, OncekiHal = before }, null, null, who); }
        catch { /* geri yükleme yapıldı; kayıt yazılamaması işlemi bozmasın */ }
    }

    private BackupFileDto Describe(string name)
    {
        var f = new FileInfo(Path.Combine(_backups.Directory, name));
        return new BackupFileDto(name, f.Length, DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc), BackupLogic.KindOf(name));
    }
}
