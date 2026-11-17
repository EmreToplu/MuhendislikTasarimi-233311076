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
    List<string> Instructors, List<ExamSummaryDto> Exams, bool CanEvaluateTerm, bool IsMine,
    double? Credit = null, double? Ects = null, int? CurriculumSemester = null, double? OutcomeThreshold = null); // [YZ]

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
    List<BookletKeyDto> OpticalKeys, double[] QuestionPoints, int DetectedQuestionCount, int DetectedChoiceCount,
    List<QuestionFileDto>? QuestionFiles = null, bool AiSourced = false, DateTime? ApprovedAt = null); // [YZ]

public record SaveAnswerKeyRequest(double TotalPoints, int QuestionCount, int BookletCount, List<BookletKeyDto> Keys,
    double[]? QuestionPoints,
    string? KeySource = null, bool? Approved = null); // [YZ] KeySource: "ai" | "manual"; Approved: YZ anahtarı onaylandı mı

public record OpticalRecordDto(int Id, string StudentNo, string Name, string Booklet);

public record MatchingRowDto(int ResultId, string StudentNo, string FullName, int? RecordId, MatchStatus MatchType,
    string? RecordStudentNo, string? RecordName, string? MatchNote, List<OpticalRecordDto> Suggestions);

/// <summary>AllRecords: optikteki tüm öğrenci kayıtları (anahtar satırları hariç); bir öğrenci "girmedi" yapılınca serbest kalan kayıt buradan gösterilir.</summary>
public record MatchingDto(int TotalStudents, int ExactCount, int FuzzyCount, int ManualCount, int UnmatchedCount,
    List<MatchingRowDto> Students, List<OpticalRecordDto> UnusedRecords, List<OpticalRecordDto> AllRecords);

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

public record OutcomeDto(int Id, string Code, string Description, int Version = 1, bool IsActive = true); // [YZ] sürüm
public record CreateOutcomeRequest(string Code, string Description);
public record CourseOutcomesDto(string CourseCode, List<OutcomeDto> Outcomes, int BolognaAvailable, double? OutcomeThreshold = null); // [YZ] OutcomeThreshold: derse özel eşik
/// <summary>Bir kitapçıktaki bir sorunun bağlı olduğu çıktılar. Booklet boşsa "A" kabul edilir.</summary>
public record QuestionOutcomeMapDto(int QuestionNo, int[] OutcomeIds, string? Booklet = null,
    List<OutcomeLinkDto>? Links = null); // [YZ] Links: ilişki türü / ağırlık / gerekçe / kaynak / onay
/// <summary>Booklets: sınavın kitapçıkları (cevap anahtarından; açık uçluda ["A"]).</summary>
/// <summary>Links: kitapçıklar arası soru karşılıkları (ilk kitapçık soru no → diğer kitapçık soru no); bilinmiyorsa boş.</summary>
public record OutcomesDto(string CourseCode, int QuestionCount, List<OutcomeDto> Outcomes, int BolognaAvailable,
    List<QuestionOutcomeMapDto> Map, List<string> Booklets, Dictionary<string, Dictionary<int, int>> Links,
    List<RetiredLinkDto>? Retired = null); // [YZ] eski (pasif) sürümlere bağlı eşleştirmeler
/// <summary>Links null ise kayıtlı karşılıklar değişmez.</summary>
public record SaveOutcomesRequest(List<QuestionOutcomeMapDto> Map, Dictionary<string, Dictionary<int, int>>? Links = null);

// ---------------------------------------------------------------- Rapor
public record QuestionStatDto(int QuestionNo, string CorrectAnswer, double CorrectRate,
    Dictionary<string, int> Choices, double MaxPoints, double AverageScore);

public record BookletStatsDto(string Booklet, int StudentCount, List<QuestionStatDto> Questions);

/// <summary>Questions: ilk kitapçığa (A) göre soru numaraları. BookletQuestions: her kitapçıktaki soru numaraları.</summary>
public record OutcomeStatDto(string Code, string Description, int[] Questions, double SuccessRate,
    Dictionary<string, int[]> BookletQuestions,
    // [YZ] sürüm, durum (Ok | NotMeasured | InsufficientData), ölçen soru sayısı, toplam puan, ilişkili öğrenci sayısı, hesap ayrıntısı
    int OutcomeId = 0, int Version = 1, bool IsActive = true, string Status = "Ok", int MeasuringQuestions = 0,
    double TotalPoints = 0, int RelatedStudents = 0, List<OutcomeContribution>? Details = null);

public record StudentAnswerDto(int QuestionNo, string Given, string Correct, string Status, double Score, double MaxPoints);

public record ReportStudentDto(string StudentNo, string FullName, bool Absent, string? Booklet,
    int Correct, int Wrong, int Blank, double FinalScore, List<StudentAnswerDto> Answers);

/// <summary>
/// AllBooklets: çok kitapçıkta tüm öğrencilerin soru istatistikleri, ilk kitapçığın (A) soru sırasına göre ("Tümü").
/// AllNotes: "Tümü" ile ilgili açıklamalar (eşleştirilmeyen sorular, katılmayan kitapçıklar).
/// AllMissing: diğer kitapçıklarla eşleştirilmediği için "Tümü"nde analiz edilmeyen (0 gösterilen) ilk kitapçık soruları.
/// </summary>
public record ReportDto(ExamDto Exam, ScoreSummary Summary, int AbsentCount, List<HistogramBin> Histogram,
    List<BookletStatsDto> Booklets, List<OutcomeStatDto> Outcomes, List<ReportStudentDto> Students,
    string ChoiceLetters, BookletStatsDto? AllBooklets = null, List<string>? AllNotes = null, List<int>? AllMissing = null,
    ExamAnalysisDto? Analysis = null,
    // [YZ] iyileştirme önerileri, öğretim elemanının değerlendirmesi, çıktı başarı eşiği (%), YZ açık mı
    List<SuggestionDto>? Suggestions = null, string? InstructorEvaluation = null, double OutcomeThreshold = 60, bool AiEnabled = true);

/// <summary>Yapay zekâ sınav analizi. Stale: analizden sonra sınav verisi değişti. Edited: öğretim üyesi metni düzenledi.</summary>
public record ExamAnalysisDto(string Summary, string Action, DateTime GeneratedAt, bool Stale, bool Edited,
    string? Model = null, List<string>? Notes = null);
public record SaveExamAnalysisRequest(string Summary, string Action);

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

// ---------------------------------------------------------------- Sınav ile otomatik eşleştirme (Word + Gemini)
public record AutoQuestionDto(int No, string Stem, List<string> Options);

/// <summary>Yüklenen dosyadan okunan kitapçık. Key: ekrandaki sırası (0,1,…); harf kullanıcı tarafından değiştirilebilir.</summary>
public record AutoBookletDto(int Key, string FileName, string? Letter, string? LetterSource, List<AutoQuestionDto> Questions, List<string> Warnings);

/// <summary>Başvuru kitapçığındaki (Key 0) soru ile diğer kitapçıktaki sorunun eşleşmesi.</summary>
public record AutoPairDto(int OtherKey, int RefNo, int OtherNo, double Score, string Method);

public record AutoParseResultDto(List<AutoBookletDto> Booklets, List<AutoPairDto> Matched, List<AutoPairDto> Suggestions,
    List<string> ExamBooklets, int ExamQuestionCount, bool GeminiConfigured, List<string> Warnings);

/// <summary>Benzersiz (ana) soru: Mappings = kitapçık harfi → o kitapçıktaki soru no.</summary>
public record MasterQuestionDto(int Id, string Text, Dictionary<string, int> Mappings);

public record AutoOutcomeRequest(List<MasterQuestionDto> Questions);

public record AutoOutcomeItemDto(
    [property: System.Text.Json.Serialization.JsonPropertyName("master_question_id")] int MasterQuestionId,
    [property: System.Text.Json.Serialization.JsonPropertyName("booklet_mappings")] Dictionary<string, int> BookletMappings,
    [property: System.Text.Json.Serialization.JsonPropertyName("matched_lo_codes")] List<string> MatchedLoCodes,
    [property: System.Text.Json.Serialization.JsonPropertyName("confidence_reason")] string ConfidenceReason,
    [property: System.Text.Json.Serialization.JsonPropertyName("outcome_ids")] List<int> OutcomeIds,
    // [YZ] birincil / ikincil çıktı ve gerekçe (matched_lo_codes / outcome_ids = birincil + ikincil, eski istemciler için)
    [property: System.Text.Json.Serialization.JsonPropertyName("primary_lo")] string? PrimaryLo = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("secondary_los")] List<string>? SecondaryLos = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("rationale")] string? Rationale = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("primary_outcome_id")] int? PrimaryOutcomeId = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("secondary_outcome_ids")] List<int>? SecondaryOutcomeIds = null);

public record AutoOutcomeResultDto(List<AutoOutcomeItemDto> Items, List<string> Warnings, string Model, List<string> Notes);

/// <summary>Açıkta kalan soruları Gemini'ye eşleştirme (isteğe bağlı, tek istek).</summary>
public record AutoAiPairRequest(List<AutoAiBookletDto> Booklets);
public record AutoAiBookletDto(int Key, List<AutoQuestionDto> Questions);
public record AutoAiPairResultDto(List<AutoPairDto> Pairs, string Model, List<string> Notes);
