using System.Text.Json;

namespace SinavDegerlendirme.Api.Domain;

// [RAPOR] Sürekli iyileştirme (MÜDEK) ve program çıktısı modeli. Soru metinleri veritabanında saklanmaz.

public enum ImprovementStatus { Planned = 0, Applied = 1, Evaluated = 2 }

/// <summary>Kararlaştırılan iyileştirme önlemi ve sonraki dönemdeki etkisi (MÜDEK sürekli iyileştirme).</summary>
public class ImprovementAction
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = "";
    public string AcademicYear { get; set; } = "";
    public Semester Semester { get; set; }
    /// <summary>[RAPOR] Kaydın bağlı olduğu ders. Eski kayıtlarda boş olabilir (bkz. ImprovementAccessRules).</summary>
    public int? CourseId { get; set; }
    public int? ExamId { get; set; }
    public string? OutcomeCode { get; set; }
    public string Problem { get; set; } = "";
    public string Action { get; set; } = "";
    public string DecidedBy { get; set; } = "";
    public DateTime DecidedAt { get; set; } = DateTime.UtcNow;
    public ImprovementStatus Status { get; set; } = ImprovementStatus.Planned;
    public string EffectNote { get; set; } = "";
    /// <summary>Önlem alınırken çıktının başarı oranı (%).</summary>
    public double? BaselineRate { get; set; }
    /// <summary>Sonraki dönemde aynı çıktının başarı oranı (%).</summary>
    public double? FollowUpRate { get; set; }
}

/// <summary>Program çıktısı (ileriye dönük model; arayüzü yok).</summary>
public class ProgramOutcome
{
    public int Id { get; set; }
    public string DepartmentName { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>Ders öğrenme çıktısı ↔ program çıktısı ilişkisi (Level 1–5).</summary>
public class OutcomeProgramMap
{
    public int LearningOutcomeId { get; set; }
    public int ProgramOutcomeId { get; set; }
    public int Level { get; set; } = 3;
}
