using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Dtos;

// [ROLLER] Asistan, organizasyon, dönem, denetim ve bölüm paneli DTO'ları.

// ---------------------------------------------------------------- Asistan
public record AssistantDto(int UserId, string DisplayName, string Email, string StaffNo, string? DepartmentName,
    DateTime AssignedAt, string? AssignedBy);
public record AddAssistantRequest(int UserId);
public record AssistantCandidateDto(int UserId, string DisplayName, string Email, string StaffNo, string? DepartmentName);

// ---------------------------------------------------------------- Fakülte / bölüm
public record FacultyDto(int Id, string Name, string Code);
public record DepartmentDto(int Id, int FacultyId, string Name, string Code, int? HeadUserId, string? HeadName, int CourseCount, int UserCount, string? BolognaUrl = null, bool IsActive = true,
    string? SyncState = null, string? SyncError = null, int SyncDone = 0, int SyncTotal = 0, string? SyncPhase = null);
public record OrganizationDto(FacultyDto Faculty, List<DepartmentDto> Departments);
public record SaveFacultyRequest(string Name, string? Code);
public record SaveDepartmentRequest(string Name, string? Code, string? BolognaUrl = null, bool? IsActive = null);
/// <summary>[ROLLER] Bologna'dan çekilmiş bölüm ders kataloğu satırı.</summary>
public record CatalogOutcomeDto(string Code, string Description, string Contribution);
public record DepartmentCatalogDto(int Id, string Code, string Name, int CurriculumSemester, double Ects, string CourseType, string Coordinator,
    bool IsEdited, List<CatalogOutcomeDto> Outcomes, bool IsActive = true, bool MissingFromBologna = false);
/// <summary>13.12.2026: Bölüm başkanı katalog derslerini açar/kapatır (kodla).</summary>
public record SetCatalogActiveRequest(List<int>? Ids, bool IsActive);
/// <summary>Bölüm başkanının katalog dersi düzenlemesi (çıktılar listesi tamamen yenilenir).</summary>
public record SaveCatalogCourseRequest(string? Code, string? Name, int CurriculumSemester, double Ects, string? CourseType, string? Coordinator,
    List<CatalogOutcomeInput>? Outcomes);
public record CatalogOutcomeInput(string? Code, string? Description, string? Contribution);
public record SaveBolognaUrlRequest(string? Url, bool OverwriteEdited = false);
/// <summary>Öğrenim çıktıları okunamayan katalog derslerinin kodları (yalnızca bunların çıktıları yeniden getirilir).</summary>
public record RetryOutcomesRequest(List<string>? Codes);
/// <summary>Bologna aktarımı sonucu: eklenen ders, korunan (elle düzenlenmiş) ders, çıktısı okunamayan ders kodları.</summary>
/// <summary>Arka plandaki Bologna aktarımı: State = Idle | Running | Succeeded | Failed; Done/Total ders ayrıntısı ilerlemesi.</summary>
/// <param name="Phase">Running iken: null = ders listesi okunuyor, "outcomes" = dersler yazıldı, öğrenim çıktıları çekiliyor.</param>
public record BolognaSyncStatusDto(string State, string? Kind, DateTime? StartedAt, DateTime? FinishedAt, string? Error, int Done, int Total, CatalogSyncResultDto? Result, string? Phase = null);
public record CatalogSyncResultDto(DepartmentCatalogResponse Catalog, int Added, int KeptEdited, List<string> OutcomeFailures, List<string>? Missing = null);
/// <summary>Bölüm ders kataloğu: veritabanındaki kayıtlar ve son Bologna aktarım zamanı.</summary>
public record DepartmentCatalogResponse(int DepartmentId, string DepartmentName, string? BolognaUrl, DateTime? SyncedAt, List<DepartmentCatalogDto> Courses);
public record SetHeadRequest(int? UserId);
/// <summary>Bölüm başkanı atanabilecek kullanıcılar (öğretim elemanları).</summary>
public record HeadCandidateDto(int UserId, string DisplayName, string Email, UserRole Role, int? DepartmentId);

// ---------------------------------------------------------------- Akademik dönem
public record AcademicTermDto(int Id, string Year, Semester Semester, int? DepartmentId, TermStatus Status, DateTime OpenedAt,
    DateTime? ClosedAt, DateTime? ArchivedAt, int CourseCount);
/// <summary>Bir bölümün seçili yıl/yarıyıl dönemi. Kaydı yoksa Status = Open (varsayılan).</summary>
public record TermDepartmentDto(int DepartmentId, string DepartmentName, string DepartmentCode, int? TermId, TermStatus Status,
    DateTime? ClosedAt, DateTime? ArchivedAt, int CourseCount);
/// <summary>Seçili bölümler için toplu durum değişikliği. Status: Open (aç), Closed (kapat), Archived (arşivle).</summary>
public record BulkTermRequest(string Year, Semester Semester, List<int> DepartmentIds, TermStatus Status, string? Reason);
public record BulkTermResult(int Changed, List<string> Skipped);
public record SetTermStatusRequest(TermStatus Status, string? Reason);

// ---------------------------------------------------------------- Denetim kaydı
public record AuditLogDto(long Id, DateTime At, int? UserId, string UserName, string Action, string Entity, string? EntityId,
    string? OldValue, string? NewValue, string? Reason, string? Ip, int? DepartmentId,
    string? EntityName = null, List<AuditDetailDto>? Details = null, int? CourseId = null, string? CourseName = null,
    string? UserRole = null, string? UserAgent = null, string? RequestPath = null, string? DepartmentName = null);
/// <summary>İşlem kaydı ayrıntısının okunur satırı: alan adı, önceki ve yeni değer (yoksa null).</summary>
public record AuditDetailDto(string Label, string? Old, string? New);
public record AuditOptionDto(string Value, string Label);
public record AuditCourseOptionDto(int Id, string Label);
public record AuditFiltersDto(List<AuditOptionDto> Actions, List<AuditCourseOptionDto> Courses, List<AuditCourseOptionDto> Departments);
public record PagedDto<T>(List<T> Items, int Total, int Page, int PageSize);

// ---------------------------------------------------------------- Bölüm paneli (/bolum)
public record DeptInstructorDto(int UserId, string DisplayName, string Email, CourseRole Role);
public record DeptExamDto(int ExamId, ExamType Type, ExamMethod Method, int CompletedStep, bool IsCompleted, int StudentCount, double? Average,
    ReportStatus ReportStatus = ReportStatus.Draft, DateTime? ReportSubmittedAt = null, bool CanOpenReport = true); // [RAPOR]
/// <summary>TermClosed: dersin dönemi dekanlıkça kapatılmış ya da arşivlenmiş ("kapalı ders"). CurriculumSemester: müfredat yarıyılı.</summary>
public record DeptCourseDto(int Id, string Code, string Name, string AcademicYear, Semester Semester, string ClassLevel,
    List<DeptInstructorDto> Instructors, List<DeptExamDto> Exams, bool CanEvaluateTerm, int? CurriculumSemester = null, bool TermClosed = false, bool CourseClosed = false);
public record DeptPersonDto(int UserId, string DisplayName, string Email, UserRole Role);
/// <summary>13.12.2026: Fakültedeki öğretim elemanı (başka bölümden sorumlu atama için).</summary>
public record FacultyPersonDto(int UserId, string DisplayName, string Email, UserRole Role, int? DepartmentId, string DepartmentName);
public record DeptOverviewDto(DepartmentDto Department, string FacultyName, string Year, List<string> Years,
    List<DeptCourseDto> Courses, List<DeptPersonDto> People, bool CanAssign, string Semester = "all",
    List<DeptCatalogPendingDto>? Pending = null, List<DeptTermOptionDto>? Terms = null);
/// <summary>Dönem süzgeci seçeneği: sistemde dersi ya da dönem kaydı olan (ve içinde bulunulan yılın Güz/Bahar) dönemler.</summary>
public record DeptTermOptionDto(string Year, Semester Semester, int CourseCount, bool IsCurrent);
/// <summary>
/// [ROLLER] Bölüm kataloğunda olup seçili yıl/dönemde sistemde henüz açılmamış ders (Güz: tek, Bahar: çift müfredat dönemleri).
/// Coordinator: Bologna'daki koordinatör adı; MatchedUserId: adı eşleşen bölüm hesabı (yoksa null).
/// </summary>
public record DeptCatalogPendingDto(int CatalogCourseId, string Code, string Name, Semester Semester, int CurriculumSemester, double Ects,
    string CourseType, string Coordinator, int? MatchedUserId, string? MatchedName, string Year = "", bool TermClosed = false, bool CourseClosed = false);
/// <summary>Bölüm başkanının elle yeni ders açması. Dönem yarıyıldan çıkar (tek: Güz, çift: Bahar). Öğretim elemanı seçimi isteğe bağlı.</summary>
public record CreateDeptCourseRequest(string? Year, string? Code, string? Name, int CurriculumSemester, double? Ects,
    List<int>? UserIds = null, List<int>? AssistantUserIds = null);
/// <summary>Katalog dersini seçili yıl/dönemde açıp öğretim elemanı atama.</summary>
public record OpenCatalogCourseRequest(string Year, Semester Semester, List<int> UserIds, List<int>? AssistantUserIds = null);
public record OpenMatchedRequest(string Year, Semester? Semester);
public record OpenMatchedResultDto(int Opened, int Skipped, List<string> Errors);
/// <summary>Bölüm başkanı ders ataması: sorumlu öğretim elemanları ve (isteğe bağlı) asistan hesapları birlikte seçilir.</summary>
public record SetCourseInstructorsRequest(List<int> UserIds, List<int>? AssistantUserIds = null);
