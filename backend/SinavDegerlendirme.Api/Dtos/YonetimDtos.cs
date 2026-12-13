using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Dtos;

// [YONETIM] Yönetim paneli DTO'ları

public record SysAdminInfo(int Id, string Username, string FullName, bool MustChangePassword, bool IsActive, DateTime CreatedAt, DateTime? LastLoginAt);
public record SysLoginRequest(string? Username, string? Password);
public record SysLoginResponse(string Token, SysAdminInfo Admin);
public record SysChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public record SysCreateAdminRequest(string? Username, string? FullName);
public record SysTempPasswordDto(string Password, DateTime? ExpiresAt);
public record SysActiveRequest(bool Active);
public record SysEnabledRequest(bool Enabled);

public record SysHealthDto(bool DatabaseOk, string? DatabaseError, long? DatabaseSizeBytes, long? DiskFreeBytes, long? DiskTotalBytes,
    bool BackupAvailable, string? BackupProblem, DateTime? LastBackupAt, double? LastBackupHours, bool BackupStale,
    string Version, DateTime StartedAt, bool Maintenance);
public record SysCountsDto(int Users, int ActiveUsers, int Faculties, int Departments, int Courses, int Exams);
public record SysPendingDto(int PasswordRequests, int LockedAccounts, int FailedJobs, int Errors24h, int SecurityEvents24h, int AiErrors24h);
public record SysOverviewDto(SysHealthDto Health, SysCountsDto Counts, SysPendingDto Pending);

public record SysUserDto(int Id, string FullName, string Title, string Email, string StaffNo, UserRole Role, int? FacultyId, string? FacultyName,
    int? DepartmentId, string? DepartmentName, bool IsActive, bool Locked, DateTime? LockedAt, int FailedLoginCount,
    bool MustChangePassword, bool HasTempPassword, DateTime? TempPasswordExpiresAt, DateTime CreatedAt, bool IsDepartmentHead);
public record SysSaveUserRequest(string? FullName, string? Title, string? Email, string? StaffNo, UserRole Role, int? FacultyId, int? DepartmentId);
public record SysCreateUserResult(SysUserDto User, string TempPassword, DateTime? ExpiresAt);

public record SysPasswordRequestDto(int Id, int UserId, string UserName, string Email, UserRole Role, string? FacultyName, string? DepartmentName,
    ResetStatus Status, DateTime CreatedAt, DateTime? ResolvedAt);

public record SysFacultyDto(int Id, string Name, string Code, bool IsActive, bool AiEnabled, int DepartmentCount, int UserCount, int CourseCount, string? DeanNames,
    int? DeanUserId, DateTime? BolognaSyncedAt);
public record SysSetDeanRequest(int? UserId);
public record SysDeanCandidateDto(int Id, string Name, string Email, string Role, string? DepartmentName);
public record SysSaveFacultyRequest(string? Name, string? Code);
public record SysDepartmentDto(int Id, int FacultyId, string FacultyName, string Name, string Code, string? HeadName, bool IsActive, bool AiEnabled,
    int UserCount, int CourseCount);

public record SysPasswordPolicyDto(int MinLength, int TempPasswordHours, int LockoutThreshold, string ExtraCommonPasswords, int BuiltInCommonCount);
public record SysMaintenanceDto(bool MaintenanceMode, string MaintenanceMessage, string Announcement);
public record SystemStatusDto(bool Maintenance, string? MaintenanceMessage, string? Announcement, int PasswordMinLength, int TempPasswordHours);

public record SysAiGlobalDto(bool AiEnabled, bool KeyConfigured);
public record SysAiUnitDto(int Id, string Kind, string Name, int? FacultyId, bool Enabled, int Requests30d, int Errors30d);
public record SysAiUsageRowDto(string Unit, int Requests, int Errors, long PromptChars, long ResponseChars);
public record SysAiLogDto(long Id, DateTime At, string? UserName, string? Unit, string Feature, string Model, int PromptChars, int ResponseChars, bool Success, string? ErrorCode,
    string? ModelVersion, string? UserRole, string? Email, string? Ip, string? UserAgent, string? RequestPath, long DurationMs, string? ErrorMessage, string? ApiKey = null);
public record SysAiUsageDto(List<SysAiUsageRowDto> ByUnit, List<SysAiUsageRowDto> ByModel, List<SysAiLogDto> Recent, int Total30d, int Errors30d,
    int RecentTotal = 0, int Page = 1, int PageSize = 25);

public record SysErrorDto(long Id, string ErrorNo, DateTime At, int Status, string Code, string Method, string Path, int? UserId, string? UserName, string Message, string Detail,
    string? Query, string? Ip, string? UserAgent, string? UserRole, string? TraceId);
public record SysSecurityEventDto(long Id, DateTime At, SecurityEventType Type, string Account, string Ip, string Path, string Detail,
    string? Method = null, string? Query = null, string? UserAgent = null, string? Referer = null, string? TraceId = null, string? Actor = null,
    string? AccountName = null, string? AccountRole = null, string? AccountUnit = null, int? RecentFailuresAccount = null, int? RecentFailuresIp = null);
public record SysJobDto(string Kind, string Name, string State, DateTime? StartedAt, DateTime? FinishedAt, string? Error, int Done, int Total, int? DepartmentId, bool CanRestart);
public record SysPage<T>(List<T> Items, int Total, int Page, int PageSize);
