using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Dtos;

// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezi (sekmeli). Bkz. Services/ReportCenterService.cs.

/// <summary>Gelen rapor: Kind "Exam" (vize/final/bütünleme...) ya da "Term" (dönem değerlendirmesi).</summary>
public record InboxItemDto(string Kind, int CourseId, int? ExamId, string CourseCode, string CourseName, string AcademicYear, Semester Semester,
    int? DepartmentId, string DepartmentName, string Label, string Instructors, ReportStatus Status, DateTime? SubmittedAt, string? SubmittedBy,
    string? ReviewNote, DateTime? ReviewedAt, bool CanRequestRevision);

/// <summary>Gönderilmeyi bekleyen (taslak) dönem raporlarının ders sayısı, bilgi için.</summary>
public record InboxDto(List<InboxItemDto> Items, int PendingTermReports, int PendingExamReports);

// ---------------------------------------------------------------- MÜDEK / akreditasyon kanıt dosyası

public record ProgramOutcomeDto(int No, string Code, string Description);
public record AccOutcomeDto(string Code, string Description, double? Rate, string Status, List<int> ProgramOutcomes, bool BelowThreshold);
public record AccCourseDto(int CourseId, string Code, string Name, string AcademicYear, Semester Semester, string Instructors,
    double Threshold, List<AccOutcomeDto> Outcomes, bool MappingMissing);
public record AccProgramRowDto(int No, string Code, string Description, double? Rate, int OutcomeCount, int CourseCount, bool BelowThreshold,
    List<string> Courses);
/// <summary>Courses: bölüm başkanı için dolu; dekan özeti için boş. ProgramSource: PÇ listesi nereden (Bologna aktarımı).</summary>
public record AccreditationDto(int DepartmentId, string DepartmentName, string Year, Semester? Semester, DateTime ReportDate,
    List<AccProgramRowDto> Programs, List<AccCourseDto> Courses, double Threshold, bool HasProgramOutcomes, int CoursesWithoutMapping);

// ---------------------------------------------------------------- tutarlılık

public record SectionRowDto(int CourseId, string Instructors, int Students, double? Average, double? PassRate, bool TermAvailable);
public record SectionGroupDto(string Code, string Name, string AcademicYear, Semester Semester, List<SectionRowDto> Sections, bool Inconsistent);
public record TrendPointDto(int CourseId, string Label, double? Average, double? PassRate, int Students);
public record TrendRowDto(string Code, string Name, List<TrendPointDto> Points, double? Change, bool Flag);
public record ConsistencyDto(List<SectionGroupDto> Sections, List<TrendRowDto> Trends, double SectionAverageSpread, double SectionPassSpread, double TrendChange);

// ---------------------------------------------------------------- müfredat önerileri

public record CurriculumItemDto(string CourseCode, string CourseName, string OutcomeCode, string Description, string FirstTerm, double FirstRate,
    string SecondTerm, double SecondRate, string Suggestion);
public record CurriculumDto(List<CurriculumItemDto> Items, double Threshold);

// ---------------------------------------------------------------- uyarılar

public record AlertDto(string Level, string Code, string Message, int CourseId, int? ExamId, string CourseCode, string CourseName,
    string Label, string DepartmentName);
public record AlertsDto(List<AlertDto> Items);

// ---------------------------------------------------------------- dekan: bölüm karşılaştırma, darboğaz, takvim

public record DeptCompareRowDto(int DepartmentId, string DepartmentName, int Courses, int Students, double? Gno, double? FailRate,
    double? PassRate, double? Average, double? ProgramOutcomeAverage, int ProgramOutcomesBelow);
public record DeptTrendDto(int DepartmentId, string DepartmentName, List<TrendPointDto> Points);
public record FacultyCompareDto(string Year, Semester? Semester, List<DeptCompareRowDto> Departments, List<DeptTrendDto> Trends, List<string> TrendLabels);

public record BottleneckDto(int CourseId, string Code, string Name, string DepartmentName, string Instructors, string AcademicYear, Semester Semester,
    int Students, double? FailRate, double? Average);
public record BottlenecksDto(double Threshold, List<BottleneckDto> Items);

public record KpiCourseDto(int CourseId, string Code, string Name, string Instructors, int Exams, int ExamReportsSent, ReportStatus TermStatus,
    DateTime? TermSubmittedAt, string Timeliness);
public record KpiDeptDto(int DepartmentId, string DepartmentName, DateTime? ClosedAt, int Courses, int Exams, int ExamReportsSent, int TermReportsSent,
    int OnTime, int Late, int Missing, double CompletionRate, List<KpiCourseDto> Items);
public record KpiDto(string Year, Semester? Semester, List<KpiDeptDto> Departments);
