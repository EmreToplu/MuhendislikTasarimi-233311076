using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Dtos;

// ---------------------------------------------------------------- Kimlik
public record LoginRequest(string Email, string Password);
public record UserInfo(int Id, string FullName, string Email, string StaffNo, string Title, UserRole Role, bool MustChangePassword);
public record LoginResponse(string Token, UserInfo User);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record ForgotPasswordRequest(string Email);
public record MessageResponse(string Message);

// ---------------------------------------------------------------- Dersler
public record ExamSummaryDto(int Id, ExamType Type, ExamMethod Method, int CompletedStep, bool IsCompleted,
    int StudentCount, double? Average, DateTime UpdatedAt);

public record CourseDto(int Id, string Code, string Name, string AcademicYear, Semester Semester,
    string Department, string EducationType, string ClassLevel,
    List<string> Instructors, List<ExamSummaryDto> Exams, bool CanEvaluateTerm, bool IsMine);

/// <summary>Ders ekleme/düzenleme. Title: dersi açan öğretim üyesinin unvanı (kullanıcıya kaydedilir).</summary>
public record CreateCourseRequest(string Code, string Name, string AcademicYear, Semester Semester,
    string? Department, string? EducationType, string? ClassLevel, string? Title);
public record CreateExamRequest(ExamType Type, ExamMethod Method);

// ---------------------------------------------------------------- Sınav
public record ExamDto(int Id, int CourseId, string CourseCode, string CourseName, string AcademicYear,
    ExamType Type, ExamMethod Method, int CompletedStep, double TotalPoints, int QuestionCount, int BookletCount,
    double[] QuestionPoints, double CommonBonus,
    string? OpticalFileName, string? ClassListFileName, string? ExamTypeWarning);

public record UploadResultDto(int StudentCount, int OpticalRecordCount, int AnswerKeyCount, int DetectedQuestionCount,
    string? EncodingName, List<string> Warnings, string? ExamTypeWarning);

public record BookletKeyDto(string Booklet, string[] Answers);

public record AnswerKeyDto(double TotalPoints, int QuestionCount, int BookletCount, List<BookletKeyDto> Keys,
    List<BookletKeyDto> OpticalKeys, double[] QuestionPoints, int DetectedQuestionCount, int DetectedChoiceCount);

public record SaveAnswerKeyRequest(double TotalPoints, int QuestionCount, int BookletCount, List<BookletKeyDto> Keys,
    double[]? QuestionPoints);

public record OpticalRecordDto(int Id, string StudentNo, string Name, string Booklet);

public record MatchingRowDto(int ResultId, string StudentNo, string FullName, int? RecordId, MatchStatus MatchType,
    string? RecordStudentNo, string? RecordName, string? MatchNote, List<OpticalRecordDto> Suggestions);

public record MatchingDto(int TotalStudents, int ExactCount, int FuzzyCount, int ManualCount, int UnmatchedCount,
    List<MatchingRowDto> Students, List<OpticalRecordDto> UnusedRecords);

public record MatchEditDto(int ResultId, int? RecordId);
public record SaveMatchingRequest(List<MatchEditDto> Matches);

public record GradeRowDto(int ResultId, string StudentNo, string FullName, bool Absent, string? Booklet,
    int Correct, int Wrong, int Blank, double RawScore, double Bonus,
    Dictionary<int, double?> ProjectScores, double FinalScore, double[] QuestionScores);

public record ExamProjectDto(int Id, string Name, ProjectMode Mode, double Weight, bool IsActive, int ScoreCount);

public record GradesDto(ExamMethod Method, int QuestionCount, double[] QuestionPoints, double TotalPoints,
    double CommonBonus, List<ExamProjectDto> Projects, List<GradeRowDto> Rows);

/// <summary>Bonus: öğrenciye özel bonus (ortak bonusa ek). Absent null ise değiştirilmez.</summary>
public record GradeEditDto(int ResultId, double Bonus, double[]? QuestionScores, bool? Absent);

public record SaveGradesRequest(List<GradeEditDto> Rows, double CommonBonus);

public record SaveProjectRequest(string Name, ProjectMode Mode, double Weight, bool IsActive);

public record ProjectImportResultDto(int Matched, List<string> Unmatched, ExamProjectDto Project);

public record OutcomeDto(int Id, string Code, string Description);
public record CreateOutcomeRequest(string Code, string Description);
public record CourseOutcomesDto(string CourseCode, List<OutcomeDto> Outcomes, int BolognaAvailable);
public record QuestionOutcomeMapDto(int QuestionNo, int[] OutcomeIds);
public record OutcomesDto(string CourseCode, int QuestionCount, List<OutcomeDto> Outcomes, int BolognaAvailable,
    List<QuestionOutcomeMapDto> Map);
public record SaveOutcomesRequest(List<QuestionOutcomeMapDto> Map);

// ---------------------------------------------------------------- Rapor
public record QuestionStatDto(int QuestionNo, string CorrectAnswer, double CorrectRate,
    Dictionary<string, int> Choices, double MaxPoints, double AverageScore);

public record BookletStatsDto(string Booklet, int StudentCount, List<QuestionStatDto> Questions);

public record OutcomeStatDto(string Code, string Description, int[] Questions, double SuccessRate);

public record StudentAnswerDto(int QuestionNo, string Given, string Correct, string Status, double Score, double MaxPoints);

public record ReportStudentDto(string StudentNo, string FullName, bool Absent, string? Booklet,
    int Correct, int Wrong, int Blank, double FinalScore, List<StudentAnswerDto> Answers);

public record ReportDto(ExamDto Exam, ScoreSummary Summary, int AbsentCount, List<HistogramBin> Histogram,
    List<BookletStatsDto> Booklets, List<OutcomeStatDto> Outcomes, List<ReportStudentDto> Students,
    string ChoiceLetters);

// ---------------------------------------------------------------- Dönem
public record GradeRangeDto(string Letter, int Min, int Max, string Description, double Coefficient);
public record LetterCountDto(string Letter, int Count);

public record TermDto(bool Available, string? Reason, double MidtermWeight, double FinalWeight, MakeupRule MakeupRule,
    bool HasMakeup, List<GradeRangeDto> Ranges, List<TermRow> Rows, List<LetterCountDto> LetterCounts);

// ---------------------------------------------------------------- Yönetim
public record PasswordRequestDto(int Id, int UserId, string FullName, string Email, string StaffNo,
    ResetStatus Status, DateTime CreatedAt, DateTime? ResolvedAt);

public record ApproveResultDto(string NewPassword);

public record AdminUserDto(int Id, string FullName, string Email, string StaffNo, string Title, UserRole Role, bool IsActive,
    bool MustChangePassword, List<int> CourseIds);

public record SaveUserRequest(string FullName, string Email, string StaffNo, UserRole Role, string? Title);
public record CreateUserResultDto(AdminUserDto User, string InitialPassword);
public record SetRoleRequest(UserRole Role);
public record SetCoursesRequest(List<int> CourseIds);
public record DeleteUserResultDto(bool Deactivated);

public record AdminCourseDto(int Id, string Code, string Name, string AcademicYear, Semester Semester);

public record GradingSchemeDto(int Id, string Name, bool IsActive, List<GradeRangeDto> Ranges);
public record GradingDto(double MidtermWeight, double FinalWeight, MakeupRule MakeupRule, List<GradingSchemeDto> Schemes);
public record SaveWeightsRequest(double MidtermWeight, double FinalWeight, MakeupRule MakeupRule);
public record SaveSchemeRequest(string Name, List<GradeRangeDto> Ranges);
