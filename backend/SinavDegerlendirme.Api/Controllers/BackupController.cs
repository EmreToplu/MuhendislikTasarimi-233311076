using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>[KABUL] Dekanlık paneli: son yedeklerin listesi (yedekler klasörü API konteynerine salt okunur bağlanır).</summary>
[ApiController]
[Authorize]
[Route("api/admin/backups")]
public class BackupController : ControllerBase
{
    private readonly CourseAccessService _access;
    private readonly IConfiguration _config;

    public BackupController(CourseAccessService access, IConfiguration config)
    {
        _access = access;
        _config = config;
    }

    [HttpGet]
    public async Task<BackupStatusDto> List()
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !AccessRules.IsDean(s.Value.Role))
            throw ApiException.Forbidden("Yedek bilgisine yalnızca dekanlık yönetimi erişebilir.");

        var dir = _config["Backup:Directory"] ?? "/backups";
        if (!Directory.Exists(dir))
            return new BackupStatusDto(false, new(), null, null, false,
                "Yedek klasörü bu ortamda bağlı değil (docker compose ile çalıştırıldığında ./yedekler klasörü görünür).", BackupLogic.RestoreHelp);

        var files = new DirectoryInfo(dir).EnumerateFiles("*.dump")
            .Where(f => BackupLogic.IsBackupName(f.Name))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(30)
            .Select(f => new BackupFileDto(f.Name, f.Length, DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc)))
            .ToList();
        var last = files.Count > 0 ? files[0].CreatedAt : (DateTime?)null;
        var (stale, hours, warning) = BackupLogic.Evaluate(last, DateTime.UtcNow);
        return new BackupStatusDto(true, files, last, hours, stale, warning, BackupLogic.RestoreHelp);
    }
}
