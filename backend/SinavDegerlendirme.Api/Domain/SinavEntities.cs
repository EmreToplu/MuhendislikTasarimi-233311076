namespace SinavDegerlendirme.Api.Domain;

// [SINAV] Not değişikliği geçmişi, ders değerlendirme planı, sürümlü kurallar ve dönem sonucu anlık görüntüsü.

/// <summary>
/// Bir not alanındaki değişiklik. Field: "ManualScore" / "Bonus" / "CommonBonus" / "QuestionScore[n]" / "Absent" / "Project:&lt;ad&gt;".
/// ExamResultId, sınav düzeyindeki değişikliklerde (ortak bonus, proje) null olur.
/// </summary>
public class GradeChange
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public int? ExamResultId { get; set; }
    public string StudentNo { get; set; } = "";
    public string Field { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string? Reason { get; set; }
    // [KABUL] Aynı kaydetme işleminde yazılan satırlar aynı BatchId'yi taşır; geri alma kaydı hangi toplu değişikliği geri aldığını belirtir.
    public Guid? BatchId { get; set; }
    public Guid? UndoOfBatchId { get; set; }
}

/// <summary>Dersin değerlendirme planı: bileşen ağırlıkları ve (isteğe bağlı) bütünleme kuralı. Yoksa sistem varsayılanı kullanılır.</summary>
public class CourseEvaluationPlan
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    /// <summary>{"Vize":40,"Final":60} ya da {"Proje":50,"Final":50}. Toplam 100.</summary>
    public string WeightsJson { get; set; } = "{}";
    /// <summary>Boşsa sistem kuralı (sürümlü) kullanılır; doluysa derse özel kural.</summary>
    public MakeupRule? MakeupRule { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = "";
}

/// <summary>
/// Sürümlü merkezi kural. Kind: "Weights" | "GradeScale" | "MakeupRule". Yeni kural eklenir, eskisi silinmez;
/// bir derse, dersin yıl/dönemine yürürlükte olan en son sürüm uygulanır.
/// </summary>
public class RuleVersion
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";
    public string JsonValue { get; set; } = "";
    /// <summary>Yürürlük akademik yılı, ör. "2026-2027".</summary>
    public string EffectiveYear { get; set; } = "";
    public Semester EffectiveSemester { get; set; } = Semester.Guz;
    public DateTime EffectiveFrom { get; set; } = DateTime.UtcNow.Date;
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Kesinleştirilmiş dönem sonucu. Kullanılan plan/aralıklar ve öğrenci sonuçları JSON olarak saklanır;
/// kesinleşmiş derste dönem sayfası ve Excel buradan okunur, yeni ayarlar etkilemez. Yeniden kesinleştirmede yeni satır eklenir.
/// </summary>
public class TermResultSnapshot
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public string PlanJson { get; set; } = "{}";
    public string ResultsJson { get; set; } = "[]";
    public DateTime FinalizedAt { get; set; } = DateTime.UtcNow;
    public string FinalizedBy { get; set; } = "";
    public string? Reason { get; set; }
    /// <summary>[RAPOR2] Kesinleştirme anındaki dönem sonu birleşik çıktı başarıları (JSON); eski kayıtlarda boş.</summary>
    public string OutcomesJson { get; set; } = "";
}
