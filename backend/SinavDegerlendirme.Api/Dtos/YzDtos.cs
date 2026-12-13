using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Dtos;

// [YZ] Bologna sürümleme, soru–çıktı eşleştirmesi, YZ cevap anahtarı, öneriler, YZ ayarları.

// ---------------------------------------------------------------- Soru–çıktı eşleştirmesi
/// <summary>
/// Priority: 1 en çok eşleşen (soruda en fazla bir), 2 ikinci (en fazla bir), 3 diğer. Weight yanıtta öncelikten hesaplanan ağırlıktır;
/// istekte yok sayılır. Priority verilmezse (eski istemci) ilişki türü + ağırlıktan türetilir. Relation: 0 birincil (öncelik 1), 1 ikincil.
/// Source: 0 elle, 1 YZ, 2 YZ düzenlendi. Approved: öneri kabul edildi mi.
/// </summary>
/// <param name="Confidence">[YZ] Yapay zekâ önerisinin güveni (0-100); elle eşleştirmede null.</param>
public record OutcomeLinkDto(int OutcomeId, int Relation, double? Weight, string? Rationale, int Source, bool Approved, int? Priority = null, int? Confidence = null);

/// <summary>Eski (pasif) çıktı sürümüne bağlı eşleştirme özeti; 5. adımda yalnızca bilgi olarak gösterilir.</summary>
public record RetiredLinkDto(string Code, int Version, string Booklet, int[] Questions);

public record CourseThresholdRequest(double? Threshold);

// ---------------------------------------------------------------- Bologna
public record BolognaCompareDto(string SourceName, int SourceCourseCount, int SourceOutcomeCount,
    List<CourseDiffItem> Courses, List<OutcomeDiffItem> Outcomes);
public record BolognaApplyRequest(List<string> Keys);
public record BolognaApplyResultDto(int AppliedCourses, int AppliedOutcomes, int Skipped, List<string> Messages);

// ---------------------------------------------------------------- Soru dosyası / YZ cevap anahtarı
public record QuestionFileDto(int Id, string Booklet, string FileName, long Size);

public record AiKeyBookletDto(string Booklet, string FileName, List<AiKeyQuestion> Questions, List<string> Warnings);
public record AiKeyParseResultDto(List<AiKeyBookletDto> Booklets, string Model, string? ModelVersion, List<string> Notes,
    int ExamQuestionCount, bool IsMultipleChoice);

// ---------------------------------------------------------------- İyileştirme önerileri
/// <summary>Status: 0 öneri, 1 kabul, 2 düzenlendi, 3 reddedildi. Evidence: "S7 · doğru oranı %32 · ÖÇ2".</summary>
public record SuggestionDto(int Id, string Kind, string Text, int[] QuestionNos, double? Rate, string[] OutcomeCodes,
    string? Note, int Status, string? InstructorText, DateTime? DecidedAt, string Model, string? ModelVersion, string Evidence);

public record DecideSuggestionRequest(int Status, string? InstructorText);
public record SaveEvaluationRequest(string? Text);

// ---------------------------------------------------------------- Yönetim ayarları
public record YzSettingsDto(double OutcomeThreshold, bool AiEnabled, bool GeminiConfigured, string Model, string FallbackModels);
public record SaveYzSettingsRequest(double OutcomeThreshold, bool AiEnabled);
public record AiStatusDto(bool Enabled, bool Configured);
/// <summary>Kayıtlı Gemini anahtarı: yalnızca son 4 karakter (Hint) gösterilir. Active: şu an kullanılan anahtar.</summary>
/// <param name="Order">1 = birincil, 2 = 1. yedek…</param>
public record AiKeyDto(int Id, string Label, string Hint, DateTime CreatedAt, bool Active, int Order = 1);
public record AiKeyOrderRequest(List<int>? Ids);
public record AddAiKeyRequest(string Label, string Key);
public record AiLogDto(long Id, DateTime At, int? UserId, string Feature, string Model, string? ModelVersion,
    int PromptChars, int ResponseChars, bool Success, string? ErrorCode);

// ---------------------------------------------------------------- [YZ] Model sırası
public record AiModelInfoDto(string Id, string Name, string Note);
public record AiModelOrderDto(string Model, string Name, bool Enabled);
public record AiModelsDto(List<AiModelInfoDto> Catalog, List<AiModelOrderDto> Order, int RetryDelaySeconds, bool IsDefault);
public record SaveAiModelItem(string Model, bool Enabled);
public record SaveAiModelsRequest(List<SaveAiModelItem> Order, int RetryDelaySeconds);
