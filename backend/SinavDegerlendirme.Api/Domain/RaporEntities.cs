using System.Text.Json;

namespace SinavDegerlendirme.Api.Domain;

// [RAPOR] Soru bankası, sürekli iyileştirme (MÜDEK) ve program çıktısı modeli

/// <summary>Sınav sihirbazının "Sınav ile Otomatik Eşleştir" adımında Word'den okunan soru metni.</summary>
public class ExamQuestionText
{
    public int ExamId { get; set; }
    public string Booklet { get; set; } = "A";
    public int QuestionNo { get; set; }
    public string Stem { get; set; } = "";
    /// <summary>Şıklar (JSON dizisi).</summary>
    public string OptionsJson { get; set; } = "[]";

    public List<string> GetOptions() => JsonSerializer.Deserialize<List<string>>(OptionsJson) ?? new();
    public void SetOptions(IEnumerable<string> o) => OptionsJson = JsonSerializer.Serialize(o);
}

/// <summary>Ders koduna bağlı benzersiz soru. Fingerprint: normalize kök + şıkların hash'i.</summary>
public class QuestionBankItem
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    /// <summary>Soru kökünün kısa metni.</summary>
    public string Stem { get; set; } = "";
    public string OptionsJson { get; set; } = "[]";
    public int? FirstUsedExamId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<string> GetOptions() => JsonSerializer.Deserialize<List<string>>(OptionsJson) ?? new();
    public void SetOptions(IEnumerable<string> o) => OptionsJson = JsonSerializer.Serialize(o);
    public List<QuestionBankUsage> Usages { get; set; } = new();
}

/// <summary>Bir sorunun bir sınavdaki kullanımı (başarı ve madde analizi değerleriyle).</summary>
public class QuestionBankUsage
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public QuestionBankItem Item { get; set; } = null!;
    public int ExamId { get; set; }
    public string AcademicYear { get; set; } = "";
    public Semester Semester { get; set; }
    public ExamType ExamType { get; set; }
    public int QuestionNo { get; set; }
    public string Booklet { get; set; } = "A";
    /// <summary>Doğru cevap oranı (%) — açık uçluda ortalama/maks yüzdesi.</summary>
    public double CorrectRate { get; set; }
    /// <summary>Güçlük indeksi p (0–1); yetersiz veri / iptal ise null.</summary>
    public double? Difficulty { get; set; }
    /// <summary>Ayırt edicilik D; yetersiz veri / iptal ise null.</summary>
    public double? Discrimination { get; set; }
    /// <summary>Soruyu ölçen öğrenme çıktısı kodları (virgülle).</summary>
    public string OutcomeCodes { get; set; } = "";
}

public enum ImprovementStatus { Planned = 0, Applied = 1, Evaluated = 2 }

/// <summary>Kararlaştırılan iyileştirme önlemi ve sonraki dönemdeki etkisi (MÜDEK sürekli iyileştirme).</summary>
public class ImprovementAction
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = "";
    public string AcademicYear { get; set; } = "";
    public Semester Semester { get; set; }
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
