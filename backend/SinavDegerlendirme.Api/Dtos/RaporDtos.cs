using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Dtos;

// [RAPOR] Rapor, soru bankası ve sürekli iyileştirme DTO'ları

/// <summary>
/// Madde analizi satırı. Status: "Tamam", "Yetersiz veri" (katılan &lt; 20), "İptal" (iptal soru, analiz dışı),
/// "Eşleşmedi" ("Tümü"de diğer kitapçıkla eşleşmeyen soru). Tamam dışındaki durumlarda sayılar null'dır.
/// </summary>
/// CorrectRate/WrongRate/BlankRate (%): çoktan seçmelide doğru/yanlış/boş oranı; açık uçluda CorrectRate = ortalama puanın soru puanına oranı, diğerleri null.
public record ItemStatDto(int QuestionNo, int Participants, double CorrectRate, double? WrongRate, double? BlankRate,
    double? P, double? D, double? RPbis, string? PLabel, string? DLabel, string Status);

/// <summary>
/// Açık uçlu soru puan dağılımı. Zero/Partial/Full: 0, kısmi ve tam puan alan öğrenci sayısı.
/// Histogram: soru puanının %0–20, 20–40, 40–60, 60–80, 80–100 dilimlerindeki öğrenci sayısı.
/// </summary>
public record OpenDistDto(int QuestionNo, double Mean, double StdDev, int Zero, int Partial, int Full, int[] Histogram);

/// <summary>Örnek kâğıtlar: öğrenci numaraları (ekranda yetkili kullanıcıya açık; dışa aktarmada gizlenir).</summary>
public record ExemplarsDto(string? High, string? Mid, string? Low);

/// <summary>Çıktıyı ölçen soru sayısı, toplam puan ve ilişkili öğrenci sayısı. Status: "Ölçüldü" / "Yetersiz veri".</summary>
public record OutcomeExtraDto(string Code, int QuestionCount, double TotalPoints, int StudentCount, string Status);

/// <summary>Bu sınavda hiçbir soruyla eşleştirilmeyen ("Ölçülmedi") ders çıktısı.</summary>
public record UnmeasuredOutcomeDto(string Code, string Description);

// ---------------------------------------------------------------- Soru bankası
public record QuestionBankUsageDto(int ExamId, string AcademicYear, Semester Semester, ExamType ExamType, int QuestionNo,
    string Booklet, double CorrectRate, double? Difficulty, double? Discrimination, string[] OutcomeCodes);

public record QuestionBankItemDto(int Id, string Stem, List<string> Options, int UsageCount, double AverageCorrectRate,
    string FirstUsed, List<QuestionBankUsageDto> Usages);

public record QuestionBankDto(string CourseCode, string CourseName, int ItemCount, int ReusedCount, List<QuestionBankItemDto> Items);

// ---------------------------------------------------------------- Sürekli iyileştirme
public record ImprovementActionDto(int Id, string CourseCode, string AcademicYear, Semester Semester, int? ExamId,
    string? ExamLabel, string? OutcomeCode, string Problem, string Action, string DecidedBy, DateTime DecidedAt,
    ImprovementStatus Status, string EffectNote, double? BaselineRate, double? FollowUpRate,
    double? SuggestedFollowUpRate, bool OpenFromPreviousTerm);

public record SaveImprovementRequest(int? ExamId, string? OutcomeCode, string Problem, string Action,
    ImprovementStatus Status, string? EffectNote, double? BaselineRate, double? FollowUpRate);

/// <summary>Bu dersin sınavlarının (çıktı kodu seçimi için) listesi ile mevcut dönemde çıktı başarıları.</summary>
public record ImprovementExamOptionDto(int Id, ExamType Type, bool Completed);
public record ImprovementOutcomeRateDto(string Code, double Rate);

public record ImprovementDto(string CourseCode, string CourseName, string AcademicYear, Semester Semester,
    List<ImprovementActionDto> Actions, List<ImprovementExamOptionDto> Exams, List<string> OutcomeCodes,
    List<ImprovementOutcomeRateDto> CurrentRates);
