using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Dtos;

// [SINAV] Not değişikliği geçmişi, ders değerlendirme planı, sürümlü kurallar, dönem kesinleştirme.

public record GradeChangeDto(int Id, string StudentNo, string Field, string? OldValue, string? NewValue, string UserName, DateTime At, string? Reason,
    Guid? BatchId = null, int BatchSize = 1, bool IsUndo = false, bool Undone = false); // [KABUL] toplu değişiklik kimliği, kaç alanı kapsadığı, geri alma kaydı mı, geri alınmış mı

/// <summary>IsDefault: ders planı tanımlı değil, sistem varsayılanı gösteriliyor. DefaultWeights: sistem (sürümlü) varsayılan ağırlıkları.</summary>
public record EvaluationPlanDto(Dictionary<string, double> Weights, MakeupRule? MakeupRule, bool IsDefault,
    Dictionary<string, double> DefaultWeights, MakeupRule DefaultMakeupRule, List<PlanComponentOptionDto> Options,
    bool Finalized);
public record PlanComponentOptionDto(string Key, string Label, int ExamCount);
public record SaveEvaluationPlanRequest(Dictionary<string, double> Weights, MakeupRule? MakeupRule);

public record FinalizeTermRequest(string? Reason);
public record TermSnapshotInfoDto(int Id, DateTime FinalizedAt, string FinalizedBy, string? Reason);

public record RuleVersionDto(int Id, string Kind, string JsonValue, string EffectiveYear, Semester EffectiveSemester,
    DateTime EffectiveFrom, string CreatedBy, DateTime CreatedAt);
