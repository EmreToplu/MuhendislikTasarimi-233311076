namespace SinavDegerlendirme.Api.Dtos;

// [KABUL] Not değişikliğini geri alma ve yedek bilgisi

public record UndoGradeChangeRequest(string? Reason);
public record UndoGradeChangeResultDto(Guid BatchId, int Reverted);

public record BackupFileDto(string Name, long SizeBytes, DateTime CreatedAt);
/// <summary>Dekanlık paneli "Yedekler" bilgisi. Available=false: yedek klasörü bağlı değil (geliştirme ortamı). Stale: son yedek 36 saatten eski ya da yok.</summary>
public record BackupStatusDto(bool Available, List<BackupFileDto> Files, DateTime? LastBackupAt, double? HoursSinceLast, bool Stale, string? Warning, string RestoreHelp);
