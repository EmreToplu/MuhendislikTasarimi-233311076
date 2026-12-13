namespace SinavDegerlendirme.Api.Domain;

// [YZ] Yapay zekâ, Bologna sürümleme ve soru–çıktı eşleştirmesine ait yeni varlıklar.

/// <summary>Soru–çıktı ilişki türü.</summary>
public enum OutcomeRelation { Primary = 0, Secondary = 1 }

/// <summary>Eşleştirmenin kaynağı: 0 elle, 1 yapay zekâ önerisi, 2 yapay zekâ önerisi öğretim elemanınca düzenlendi.</summary>
public enum LinkSource { Manual = 0, Ai = 1, AiEdited = 2 }

public enum SuggestionStatus { Suggested = 0, Accepted = 1, Edited = 2, Rejected = 3 }

/// <summary>Her Gemini çağrısının kaydı (kullanılan model ve sürümü, boyutlar, sonuç). İstem/yanıt metni saklanmaz.</summary>
public class AiRequestLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string Feature { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>Gemini yanıtındaki "modelVersion" alanı.</summary>
    public string? ModelVersion { get; set; }
    public int PromptChars { get; set; }
    public int ResponseChars { get; set; }
    public bool Success { get; set; }
    public string? ErrorCode { get; set; }
    /// <summary>[YONETIM] Ayrıntı: istek IP'si, tarayıcı, istek adresi, süre, hata iletisi.</summary>
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public string? RequestPath { get; set; }
    public long DurationMs { get; set; }
    public string? ErrorMessage { get; set; }
    /// <summary>İstekte kullanılan anahtarın etiketi ve son 4 karakteri ("Ana anahtar …abcd"); .env anahtarında ".env anahtarı".</summary>
    public string? ApiKey { get; set; }
}

/// <summary>Yapay zekânın ürettiği ve sunucuda gerçek istatistikle doğrulanmış iyileştirme önerisi.</summary>
public class ImprovementSuggestion
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    /// <summary>konu_tekrari | ornek_soru | soru_ifadesi | diger</summary>
    public string Kind { get; set; } = "diger";
    public string Text { get; set; } = "";
    public int[] QuestionNos { get; set; } = Array.Empty<int>();
    /// <summary>İlgili soruların gerçek doğru oranı (%); sunucu doğrular/düzeltir.</summary>
    public double? Rate { get; set; }
    public string[] OutcomeCodes { get; set; } = Array.Empty<string>();
    /// <summary>Doğrulamada yapılan düzeltme notu (ör. "oran düzeltildi").</summary>
    public string? Note { get; set; }
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Suggested;
    public string? InstructorText { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string Model { get; set; } = "";
    public string? ModelVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 1. adımda (ya da cevap anahtarı adımında) yüklenen isteğe bağlı soru dosyası (PDF/Word), kitapçık başına bir tane.
/// Veritabanına yazılmaz: yalnızca sunucu belleğinde (<see cref="Services.QuestionFileStore"/>) sınav girişi süresince tutulur.
/// </summary>
public class ExamQuestionFile
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string Booklet { get; set; } = "A";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Gemini API anahtarı (dekanlık, Yapay Zekâ sekmesinden eklenir). Anahtar veritabanında şifreli (DataProtection) tutulur;
/// ekranda yalnızca son 4 karakteri görünür. En son eklenen anahtar kullanılır; silinince sıradaki ya da .env anahtarı devreye girer.
/// </summary>
public class AiApiKey
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public string ProtectedKey { get; set; } = "";
    public string Hint { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Kullanım sırası: küçük olan önce (birincil). Eşitlikte son eklenen önce. Yeni anahtar en öne eklenir.</summary>
    public int Priority { get; set; }
}

/// <summary>[YZ] Dekanlık panelinden ayarlanan model sırası. Priority küçük olan önce denenir; Enabled=false atlanır.</summary>
public class AiModelSetting
{
    public int Id { get; set; }
    public string Model { get; set; } = "";
    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;
}
