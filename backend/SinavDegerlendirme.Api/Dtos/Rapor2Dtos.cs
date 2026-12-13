using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Dtos;

// [RAPOR2] Dönem değerlendirme raporu, dönemler arası karşılaştırma, bölüm ve fakülte raporu DTO'ları.
// PDF/Word/Excel yazıcıları ve ekran aynı DTO'yu okur.

/// <summary>Dönem sonu birleşik çıktı başarısı satırı. Status: Ok | NotMeasured | InsufficientData.</summary>
public record TermOutcomeDto(string Code, string Description, int Version, double? Rate, string Status, int ExamCount,
    double TotalPoints, int RelatedStudents, int MeasuringQuestions, bool BelowThreshold);

public record TermSummaryDto(int Total, int Graded, double? Average, int? Min, int? Max, int Passed, int Failed, double? PassRate, double? FailRate);

/// <summary>
/// Dönem değerlendirme raporu: Term = ekrandaki /term DTO'su (kesinleşmişse snapshot'tan); çıktılar kesinleşmişse
/// kesinleştirme anında saklanan değerlerden okunur (OutcomesFromSnapshot).
/// </summary>
public record TermReportDto(int CourseId, string CourseCode, string CourseName, string AcademicYear, Semester Semester,
    string Department, string Instructors, DateTime ReportDate, TermDto Term, TermSummaryDto Summary,
    List<TermOutcomeDto> Outcomes, double OutcomeThreshold, bool OutcomesFromSnapshot, int CompletedExamCount, int ExamCount,
    ComparisonDto Comparison, string Viewer = "Writer", TermFlowDto? Flow = null);

// ---------------------------------------------------------------- dönemler arası karşılaştırma
public record ComparisonLetterDto(string Letter, int Count, double Rate, bool Failing);

/// <summary>Karşılaştırma sütunu: bir dönemdeki aynı kodlu ders. Average/PassRate: dönem değerlendirmesi açılmadıysa null.</summary>
public record ComparisonTermDto(int CourseId, string AcademicYear, Semester Semester, string Label, bool IsCurrent, bool Finalized,
    int Students, double? Average, double? PassRate, List<ComparisonLetterDto> Letters);

/// <summary>Bir çıktının bir dönemdeki hücresi. Rate null = o dönemde yok/ölçülmedi.</summary>
public record ComparisonCellDto(int CourseId, double? Rate, string Status, int Version, string? Description);

/// <summary>Çıktı satırı: Changed = açıklaması dönemler arasında farklı; ChangeNote "ÖÇ2 tanımı değişti (s1 → s2)" notlarını içerir.</summary>
public record ComparisonOutcomeDto(string Code, string Description, bool Changed, List<string> ChangeNotes, List<ComparisonCellDto> Cells);

public record ComparisonChangeDto(string Code, int FromVersion, int ToVersion, string FromTerm, string ToTerm, DateTime? ToValidFrom, string Note);

public record ComparisonDto(string CourseCode, string CourseName, List<ComparisonTermDto> Terms, List<string> LetterOrder,
    List<ComparisonOutcomeDto> Outcomes, List<ComparisonChangeDto> Changes, double OutcomeThreshold);

// ---------------------------------------------------------------- bölüm / fakülte raporu
public record OrgCourseRowDto(int CourseId, string Code, string Name, string AcademicYear, Semester Semester, string Instructors,
    int ExamCount, int CompletedExamCount, bool TermAvailable, bool TermFinalized, int Students, int Passed, double? Average, double? PassRate,
    double? OutcomeAverage, int MeasuredOutcomes, int BelowThreshold, int Improvements);

public record OrgTotalsDto(int CourseCount, int CompletedCourseCount, int Students, double? Average, double? PassRate,
    double? OutcomeAverage, int BelowThreshold, int Improvements);

/// <summary>Bölüm raporu. Semester null = yılın tüm dönemleri; Year "all" = tüm yıllar.</summary>
public record DepartmentReportDto(int DepartmentId, string DepartmentName, string FacultyName, string Year, Semester? Semester,
    DateTime ReportDate, List<OrgCourseRowDto> Courses, OrgTotalsDto Totals);

public record FacultyDepartmentDto(int DepartmentId, string DepartmentName, string? HeadName, List<OrgCourseRowDto> Courses, OrgTotalsDto Totals);

public record FacultyReportDto(int FacultyId, string FacultyName, string Year, Semester? Semester, DateTime ReportDate,
    List<FacultyDepartmentDto> Departments, OrgTotalsDto Totals);
