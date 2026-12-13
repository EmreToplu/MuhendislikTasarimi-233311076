using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Dtos;

// ---------------------------------------------------------------- Kimlik
public record LoginRequest(string Email, string Password);
public record UserInfo(int Id, string FullName, string Email, string StaffNo, string Title, UserRole Role, bool MustChangePassword,
    int? DepartmentId = null /* [ROLLER] */, string? DepartmentName = null);
/// <summary>Kullanıcının kendi e-posta adresini değiştirmesi (mevcut şifreyle doğrulanır).</summary>
public record ChangeEmailRequest(string? NewEmail, string? CurrentPassword);
/// <summary>2. adım "Optikten seç" penceresi: optik dosyanın ayrıştırılmış satırları (IsAnswerKey: otomatik bulunan anahtar satırı).</summary>
public record OpticalLineDto(int LineNo, string StudentNo, string Name, string ExamType, string Booklet, string Answers, bool IsAnswerKey);
public record LoginResponse(string Token, UserInfo User);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record ForgotPasswordRequest(string Email);
public record MessageResponse(string Message);

// ---------------------------------------------------------------- Dersler
public record ExamSummaryDto(int Id, ExamType Type, ExamMethod Method, int CompletedStep, bool IsCompleted,
    int StudentCount, double? Average, DateTime UpdatedAt, string? Title = null, int Sequence = 0, // [SINAV] Title/Sequence
    ExamType? ParentType = null, double ParentWeight = 0, // [SINAV] bağlı olduğu ana sınav ve o sınavdaki yüzdesi
    List<ExamProjectSummaryDto>? Projects = null,         // 4. adımda sınava eklenen proje notları (ad, yöntem, etki)
    ReportStatus ReportStatus = ReportStatus.Draft, DateTime? ReportSubmittedAt = null, string? ReportReviewNote = null); // [RAPOR] gönderim durumu
/// <summary>4. adımdaki proje notu: Mode AddOnTop = sınav notunun üzerine eklenir, Include = sınav notuna dahil edilir; Weight = etki (%).</summary>
public record ExamProjectSummaryDto(string Name, ProjectMode Mode, double Weight, int Id = 0, ExamType Kind = ExamType.Proje, int ScoreCount = 0);

public record CourseDto(int Id, string Code, string Name, string AcademicYear, Semester Semester,
    string Department, string EducationType, string ClassLevel,
    List<string> Instructors, List<ExamSummaryDto> Exams, bool CanEvaluateTerm, bool IsMine,
    // [ROLLER] MyRole: Responsible/Assistant (dersi verenler) ya da null (yalnızca görüntüleyen: bölüm başkanı / dekanlık)
    CourseRole? MyRole = null, bool CanWrite = true, bool IsResponsible = false, int? DepartmentId = null,
    double? Credit = null, double? Ects = null, int? CurriculumSemester = null, double? OutcomeThreshold = null, // [YZ]
    bool TermClosed = false /* [ROLLER] dersin dönemi kapalı/arşivli */);

/// <summary>Ders ekleme/düzenleme. Title: dersi açan öğretim üyesinin unvanı (kullanıcıya kaydedilir).</summary>
public record CreateCourseRequest(string Code, string Name, string AcademicYear, Semester Semester,
    string? Department, string? EducationType, string? ClassLevel, string? Title,
    int? DepartmentId = null /* [ROLLER] */);
public record CreateExamRequest(ExamType Type, ExamMethod Method, string? Title = null, // [SINAV] Title: bileşen adı
    ExamType? ParentType = null, double? ParentWeight = null); // [SINAV] bileşenin bağlı olduğu ana sınav ve yüzdesi
public record SetParentWeightRequest(double ParentWeight);

// ---------------------------------------------------------------- Sınav
public record ExamDto(int Id, int CourseId, string CourseCode, string CourseName, string AcademicYear,
    ExamType Type, ExamMethod Method, int CompletedStep, double TotalPoints, int QuestionCount, int BookletCount,
    double[] QuestionPoints, double CommonBonus,
    string? OpticalFileName, string? ClassListFileName, string? ExamTypeWarning,
    string? Title = null, int Sequence = 0, int McQuestionCount = 0); // [SINAV]

public record UploadResultDto(int StudentCount, int OpticalRecordCount, int AnswerKeyCount, int DetectedQuestionCount,
    string? EncodingName, List<string> Warnings, string? ExamTypeWarning);

public record BookletKeyDto(string Booklet, string[] Answers);

public record AnswerKeyDto(double TotalPoints, int QuestionCount, int BookletCount, List<BookletKeyDto> Keys,
    List<BookletKeyDto> OpticalKeys, double[] QuestionPoints, int DetectedQuestionCount, int DetectedChoiceCount,
    int McQuestionCount = 0, List<string>? PointWarnings = null, // [SINAV]
    List<QuestionFileDto>? QuestionFiles = null, bool AiSourced = false, DateTime? ApprovedAt = null); // [YZ]

/// <summary>[SINAV] McQuestionCount: karmada çoktan seçmeli soru sayısı (K). QuestionPoints: çoktan seçmelide boşsa eşit dağıtım; karmada tüm sorular için.</summary>
public record SaveAnswerKeyRequest(double TotalPoints, int QuestionCount, int BookletCount, List<BookletKeyDto> Keys,
    double[]? QuestionPoints, int? McQuestionCount = null,
    string? KeySource = null, bool? Approved = null); // [YZ] KeySource: "ai" | "manual"; Approved: YZ anahtarı onaylandı mı

public record OpticalRecordDto(int Id, string StudentNo, string Name, string Booklet);

/// <summary>[SINAV] Suggested/SuggestedNote: şüpheli (bulanık) eşleşme önerisi; onaylanmadan uygulanmaz.</summary>
public record MatchingRowDto(int ResultId, string StudentNo, string FullName, int? RecordId, MatchStatus MatchType,
    string? RecordStudentNo, string? RecordName, string? MatchNote, List<OpticalRecordDto> Suggestions,
    OpticalRecordDto? Suggested = null, string? SuggestedNote = null);
public record InvalidRecordDto(int Id, string StudentNoRaw, string Name, string Booklet, string Reason);

/// <summary>AllRecords: optikteki tüm öğrenci kayıtları (anahtar satırları hariç); bir öğrenci "girmedi" yapılınca serbest kalan kayıt buradan gösterilir.</summary>
public record MatchingDto(int TotalStudents, int ExactCount, int FuzzyCount, int ManualCount, int UnmatchedCount,
    List<MatchingRowDto> Students, List<OpticalRecordDto> UnusedRecords, List<OpticalRecordDto> AllRecords,
    List<InvalidRecordDto>? InvalidRecords = null, int SuggestionCount = 0, int ExpectedNoLength = 0); // [SINAV]

/// <summary>Confirmed: numarası birebir olmayan (şüpheli) eşleşme kullanıcı tarafından onaylandı; yoksa sunucu 400 MATCH_UNCONFIRMED döner. [SINAV]</summary>
public record MatchEditDto(int ResultId, int? RecordId, bool Confirmed = false);
public record SaveMatchingRequest(List<MatchEditDto> Matches);

public record GradeRowDto(int ResultId, string StudentNo, string FullName, bool Absent, string? Booklet,
    int Correct, int Wrong, int Blank, double RawScore, double Bonus,
    Dictionary<int, double?> ProjectScores, double FinalScore, double[] QuestionScores,
    double McScore = 0, bool HasOptical = false); // [SINAV] karmada çoktan seçmeli puan; optik kaydı var mı

public record ExamProjectDto(int Id, string Name, ProjectMode Mode, double Weight, bool IsActive, int ScoreCount, ExamType Kind = ExamType.Proje);

/// <summary>[SINAV] Karmada QuestionCount/QuestionPoints/QuestionScores yalnızca açık uçlu kısmı kapsar; McQuestionCount ve McTotalPoints çoktan seçmeli kısım içindir.</summary>
public record GradesDto(ExamMethod Method, int QuestionCount, double[] QuestionPoints, double TotalPoints,
    double CommonBonus, List<ExamProjectDto> Projects, List<GradeRowDto> Rows, int McQuestionCount = 0, double McTotalPoints = 0);

/// <summary>Bonus: öğrenciye özel bonus (ortak bonusa ek). Absent null ise değiştirilmez.</summary>
public record GradeEditDto(int ResultId, double Bonus, double[]? QuestionScores, bool? Absent);

/// <summary>[SINAV] Reason: not değişikliği gerekçesi (sınav tamamlandıktan sonra zorunlu).</summary>
public record SaveGradesRequest(List<GradeEditDto> Rows, double CommonBonus, string? Reason = null);

public record SaveProjectRequest(string Name, ProjectMode Mode, double Weight, bool IsActive, string? Reason = null);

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
    List<RetiredLinkDto>? Retired = null, // [YZ] eski (pasif) sürümlere bağlı eşleştirmeler
    SavedAutoMatchDto? LastAutoMatch = null); // [YZ] son otomatik eşleştirme sonucu (kaydedilmemişse 5. adımda geri yüklenir)

/// <summary>[YZ] Saklanan son otomatik eşleştirme: sonuç, şık karşılıkları, zaman; Applied: 5. adım bu sonuçtan sonra kaydedildi.</summary>
public record SavedAutoMatchDto(AutoOutcomeResultDto Result, Dictionary<string, Dictionary<int, string>>? OptionMaps, DateTime At, bool Applied);
/// <summary>Links null ise kayıtlı karşılıklar değişmez.</summary>
public record SaveOutcomesRequest(List<QuestionOutcomeMapDto> Map, Dictionary<string, Dictionary<int, int>>? Links = null,
    Dictionary<string, Dictionary<int, string>>? OptionMaps = null);

// ---------------------------------------------------------------- Rapor
public record QuestionStatDto(int QuestionNo, string CorrectAnswer, double CorrectRate,
    Dictionary<string, int> Choices, double MaxPoints, double AverageScore);

// [RAPOR] Items: madde analizi (güçlük, ayırt edicilik, r_pbis); OpenDist: açık uçlu puan dağılımı (Dtos/RaporDtos.cs)
public record BookletStatsDto(string Booklet, int StudentCount, List<QuestionStatDto> Questions,
    List<ItemStatDto>? Items = null, List<OpenDistDto>? OpenDist = null);

/// <summary>Questions: ilk kitapçığa (A) göre soru numaraları. BookletQuestions: her kitapçıktaki soru numaraları.</summary>
public record OutcomeStatDto(string Code, string Description, int[] Questions, double SuccessRate,
    Dictionary<string, int[]> BookletQuestions,
    // [YZ] sürüm, durum (Ok | NotMeasured | InsufficientData), ölçen soru sayısı, toplam puan, ilişkili öğrenci sayısı, hesap ayrıntısı
    int OutcomeId = 0, int Version = 1, bool IsActive = true, string Status = "Ok", int MeasuringQuestions = 0,
    double TotalPoints = 0, int RelatedStudents = 0, List<OutcomeContribution>? Details = null,
    // [YZ] BookletPriorities: BookletQuestions ile aynı sırada her sorunun önceliği (1/2/3)
    Dictionary<string, int[]>? BookletPriorities = null);

public record StudentAnswerDto(int QuestionNo, string Given, string Correct, string Status, double Score, double MaxPoints);

public record ReportStudentDto(string StudentNo, string FullName, bool Absent, string? Booklet,
    int Correct, int Wrong, int Blank, double FinalScore, List<StudentAnswerDto> Answers,
    List<StudentOutcomeScore>? OutcomeScores = null); // [RAPOR] öğrencinin çıktı başarısı

/// <summary>
/// AllBooklets: çok kitapçıkta tüm öğrencilerin soru istatistikleri, ilk kitapçığın (A) soru sırasına göre ("Tümü").
/// AllNotes: "Tümü" ile ilgili açıklamalar (eşleştirilmeyen sorular, katılmayan kitapçıklar).
/// AllMissing: diğer kitapçıklarla eşleştirilmediği için "Tümü"nde analiz edilmeyen (0 gösterilen) ilk kitapçık soruları.
/// </summary>
public record ReportDto(ExamDto Exam, ScoreSummary Summary, int AbsentCount, List<HistogramBin> Histogram,
    List<BookletStatsDto> Booklets, List<OutcomeStatDto> Outcomes, List<ReportStudentDto> Students,
    string ChoiceLetters, BookletStatsDto? AllBooklets = null, List<string>? AllNotes = null, List<int>? AllMissing = null,
    ExamAnalysisDto? Analysis = null,
    List<QuestionStatDto>? OpenQuestions = null, List<string>? PointWarnings = null, // [SINAV] karma: açık uçlu soru istatistikleri; puan uyarıları
    // [YZ] iyileştirme önerileri, öğretim elemanının değerlendirmesi, çıktı başarı eşiği (%), YZ açık mı
    List<SuggestionDto>? Suggestions = null, string? InstructorEvaluation = null, double OutcomeThreshold = 60, bool AiEnabled = true,
    // [RAPOR] sınıf geneli analiz, örnek kâğıtlar, çıktı ek bilgileri, ölçülmeyen çıktılar
    ClassAnalysisResult? Class = null, ExemplarsDto? Exemplars = null,
    List<OutcomeExtraDto>? OutcomeExtras = null, List<UnmeasuredOutcomeDto>? Unmeasured = null,
    // [RAPOR2] Kullanıcı bu derse yazabiliyor mu (sorumlu/asistan)? Salt-okuma (bölüm başkanı, dekanlık) için false; analiz ve öneri düğmeleri gizlenir.
    bool CanWrite = true,
    ReportFlowDto? Flow = null,   // [RAPOR] gönderim durumu ve bu kullanıcının yapabilecekleri
    // [RAPOR] kritik anomaliler ve görüntüleyen (Writer | DepartmentHead | Dean; içerik buna göre kırpılır, bkz. Logic/ReportAccess.cs)
    List<ReportAnomalyDto>? Anomalies = null, string Viewer = "Writer",
    // [YZ] genel değerlendirme kartının sistemce hesaplanan sayıları (bkz. Logic/EvaluationFacts.cs)
    EvaluationFactsDto? EvaluationFacts = null);

/// <summary>[RAPOR] Sınav raporunun gönderim durumu. CanSubmit: sorumlu için gönder / düzeltip yeniden gönder; CanRequestRevision: başkan/dekan için.</summary>
public record ReportFlowDto(ReportStatus Status, DateTime? SubmittedAt, string? SubmittedBy, string? ReviewNote, DateTime? ReviewedAt,
    string? ReviewedBy, bool CanSubmit, bool CanRequestRevision);
public record ReportFlowRequest(string? Note);
/// <summary>[RAPOR] Dönem değerlendirmesi raporunun gönderim durumu. Exams: dersin sınavları ve rapor durumları (kart rozetleri);
/// BlockReason: neden henüz gönderilemiyor (sınav raporları gönderilmedi vb.).</summary>
public record TermFlowDto(ReportStatus Status, DateTime? SubmittedAt, string? SubmittedBy, string? ReviewNote, DateTime? ReviewedAt,
    string? ReviewedBy, bool CanSubmit, bool CanRequestRevision, string? BlockReason, List<ExamFlowItemDto> Exams);
public record ExamFlowItemDto(int Id, ExamType Type, int Sequence, string? Title, int CompletedStep, ReportStatus Status, DateTime? SubmittedAt);

/// <summary>Yapay zekâ sınav analizi. Stale: analizden sonra sınav verisi değişti. Edited: öğretim üyesi metni düzenledi.</summary>
public record ExamAnalysisDto(string Summary, string Action, DateTime GeneratedAt, bool Stale, bool Edited,
    string? Model = null, List<string>? Notes = null,
    // [YZ] genel değerlendirme bölümleri ve kaynak (ai | ai_edited | manual)
    SinavDegerlendirme.Api.Logic.EvaluationSections? Sections = null, string Source = "ai");
/// <summary>Eski alanlar (Summary/Action) ve yeni bölümler birlikte kabul edilir. Manual: "Kendi değerlendirmemi yazacağım".</summary>
public record SaveExamAnalysisRequest(string? Summary = null, string? Action = null,
    string? GenelBasari = null, string? ZorlanilanKonular = null, string? BasariliCiktilar = null,
    string? EksikKazanimlar = null, string? IyilestirmeOnerileri = null, bool? Manual = null);

// ---------------------------------------------------------------- Dönem
public record GradeRangeDto(string Letter, int Min, int Max, string Description, double Coefficient);
public record LetterCountDto(string Letter, int Count);

/// <summary>
/// [SINAV] Components: plan bileşenleri (anahtar, ad, ağırlık); Finalized: kesinleşmiş sonuç (snapshot'tan okunur);
/// Stale: kesinleştirmeden sonra not değişikliği oldu; StaleCount: etkilenen öğrenci sayısı; RulesInfo: kullanılan kuralların açıklaması.
/// </summary>
public record TermDto(bool Available, string? Reason, double MidtermWeight, double FinalWeight, MakeupRule MakeupRule,
    bool HasMakeup, List<GradeRangeDto> Ranges, List<TermRow> Rows, List<LetterCountDto> LetterCounts,
    List<TermComponentDto>? Components = null, bool Finalized = false, DateTime? FinalizedAt = null, string? FinalizedBy = null,
    string? FinalizeReason = null, bool Stale = false, int StaleCount = 0, bool CustomPlan = false);
public record TermComponentDto(string Key, string Label, double Weight);

// ---------------------------------------------------------------- Yönetim
public record PasswordRequestDto(int Id, int UserId, string FullName, string Email, string StaffNo,
    ResetStatus Status, DateTime CreatedAt, DateTime? ResolvedAt);

public record ApproveResultDto(string NewPassword, DateTime? ExpiresAt = null);

public record AdminUserDto(int Id, string FullName, string Email, string StaffNo, string Title, UserRole Role, bool IsActive,
    bool MustChangePassword, List<int> CourseIds, int? DepartmentId = null /* [ROLLER] */, bool HasTempPassword = false, DateTime? TempPasswordExpiresAt = null);
public record TempPasswordDto(string Password, DateTime? ExpiresAt = null);

public record SaveUserRequest(string FullName, string Email, string StaffNo, UserRole Role, string? Title, int? DepartmentId = null /* [ROLLER] */);
public record CreateUserResultDto(AdminUserDto User, string InitialPassword, DateTime? ExpiresAt = null);
public record SetRoleRequest(UserRole Role);
public record SetCoursesRequest(List<int> CourseIds);
public record DeleteUserResultDto(bool Deactivated);

public record AdminCourseDto(int Id, string Code, string Name, string AcademicYear, Semester Semester, int? DepartmentId = null /* [ROLLER] */);

public record GradingSchemeDto(int Id, string Name, bool IsActive, List<GradeRangeDto> Ranges);
public record GradingDto(double MidtermWeight, double FinalWeight, MakeupRule MakeupRule, List<GradingSchemeDto> Schemes);
/// <summary>[SINAV] EffectiveYear/EffectiveSemester: kuralın yürürlük dönemi ("2026-2027", Guz/Bahar/Yaz); yoksa içinde bulunulan dönem.</summary>
public record SaveWeightsRequest(double MidtermWeight, double FinalWeight, MakeupRule MakeupRule,
    string? EffectiveYear = null, Semester? EffectiveSemester = null);
public record SaveSchemeRequest(string Name, List<GradeRangeDto> Ranges, string? EffectiveYear = null, Semester? EffectiveSemester = null);
public record ActivateSchemeRequest(string? EffectiveYear = null, Semester? EffectiveSemester = null);

// ---------------------------------------------------------------- Sınav ile otomatik eşleştirme (Word + Gemini)
/// <param name="Figures">[YZ] Soruda Word'den okunan şekil sayısı (eşleştirmede yapay zekâya görsel olarak gider).</param>
public record AutoQuestionDto(int No, string Stem, List<string> Options, int Figures = 0);

/// <summary>Yüklenen dosyadan okunan kitapçık. Key: ekrandaki sırası (0,1,…); harf kullanıcı tarafından değiştirilebilir.</summary>
public record AutoBookletDto(int Key, string FileName, string? Letter, string? LetterSource, List<AutoQuestionDto> Questions, List<string> Warnings);

/// <summary>Başvuru kitapçığındaki (Key 0) soru ile diğer kitapçıktaki sorunun eşleşmesi.</summary>
public record AutoPairDto(int OtherKey, int RefNo, int OtherNo, double Score, string Method);

public record AutoParseResultDto(List<AutoBookletDto> Booklets, List<AutoPairDto> Matched, List<AutoPairDto> Suggestions,
    List<string> ExamBooklets, int ExamQuestionCount, bool GeminiConfigured, List<string> Warnings);

/// <summary>Benzersiz (ana) soru: Mappings = kitapçık harfi → o kitapçıktaki soru no.</summary>
public record MasterQuestionDto(int Id, string Text, Dictionary<string, int> Mappings);

public record AutoOutcomeRequest(List<MasterQuestionDto> Questions,
    Dictionary<string, Dictionary<int, string>>? OptionMaps = null); // şık karşılıkları sonuçla birlikte saklanır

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
    [property: System.Text.Json.Serialization.JsonPropertyName("secondary_outcome_ids")] List<int>? SecondaryOutcomeIds = null,
    // [YZ] outcome_ids ile aynı sırada öncelik: ilk kod 1, ikinci 2, kalanlar 3
    [property: System.Text.Json.Serialization.JsonPropertyName("priorities")] List<int>? Priorities = null,
    // [YZ] 13.12.2026: modelin bu eşleştirmeye güveni (0-100); LowConfidence altındakiler öğretim elemanına "kontrol edin" diye gösterilir
    [property: System.Text.Json.Serialization.JsonPropertyName("confidence")] int? Confidence = null,
    // [YZ] soruda şekil vardı: "sent" görsel olarak gönderildi, "pdf" PDF'in kendisi gönderildi, "unsupported" biçimi gönderilemedi
    [property: System.Text.Json.Serialization.JsonPropertyName("figure")] string? Figure = null);

/// <param name="LowConfidence">Bu değerin altındaki güven "düşük" sayılır (toplu kabulde atlanır).</param>
/// <param name="RequestsUsed">Bu eşleştirmede gönderilen yapay zekâ isteği (en fazla <see cref="Services.AiRequestBudget.DefaultMax"/>).</param>
public record AutoOutcomeResultDto(List<AutoOutcomeItemDto> Items, List<string> Warnings, string Model, List<string> Notes,
    int LowConfidence = Services.AutoMatchService.LowConfidence, int? RequestsUsed = null);

/// <summary>Açıkta kalan soruları Gemini'ye eşleştirme (isteğe bağlı, tek istek).</summary>
public record AutoAiPairRequest(List<AutoAiBookletDto> Booklets);
public record AutoAiBookletDto(int Key, List<AutoQuestionDto> Questions);
public record AutoAiPairResultDto(List<AutoPairDto> Pairs, string Model, List<string> Notes);
