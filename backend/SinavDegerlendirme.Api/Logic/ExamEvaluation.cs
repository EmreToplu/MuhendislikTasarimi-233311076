using System.Text.Json;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[YZ] Sınavın genel değerlendirmesi: beş bölüm (düz metin, boş olabilir).</summary>
public record EvaluationSections(string GenelBasari = "", string ZorlanilanKonular = "", string BasariliCiktilar = "",
    string EksikKazanimlar = "", string IyilestirmeOnerileri = "")
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(GenelBasari) && string.IsNullOrWhiteSpace(ZorlanilanKonular) &&
        string.IsNullOrWhiteSpace(BasariliCiktilar) && string.IsNullOrWhiteSpace(EksikKazanimlar) && string.IsNullOrWhiteSpace(IyilestirmeOnerileri);

    /// <summary>(başlık, metin) çiftleri; boş bölümler atlanır.</summary>
    public List<(string Title, string Text)> NonEmpty() => new[]
    {
        ("Genel başarı durumu", GenelBasari), ("Öğrencilerin zorlandığı konular", ZorlanilanKonular),
        ("Başarılı olunan öğrenme çıktıları", BasariliCiktilar), ("Eksik kalan kazanımlar", EksikKazanimlar),
        ("İyileştirme önerileri", IyilestirmeOnerileri),
    }.Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => (x.Item1, x.Item2.Trim())).ToList();
}

public static class ExamEvaluation
{
    public const int MaxChars = 2000;
    public const string SourceAi = "ai", SourceAiEdited = "ai_edited", SourceManual = "manual";

    private static readonly JsonSerializerOptions Opt = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static EvaluationSections Trim(EvaluationSections s) => new(
        (s.GenelBasari ?? "").Trim(), (s.ZorlanilanKonular ?? "").Trim(), (s.BasariliCiktilar ?? "").Trim(),
        (s.EksikKazanimlar ?? "").Trim(), (s.IyilestirmeOnerileri ?? "").Trim());

    public static string ToJson(EvaluationSections s) => JsonSerializer.Serialize(Trim(s), Opt);

    /// <summary>Bozuk/boş JSON → null.</summary>
    public static EvaluationSections? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<EvaluationSections>(json, Opt) is { } s ? Trim(s) : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>EvaluationJson varsa o; yoksa eski alanlar: AiSummary → genelBasari, AiAction → iyilestirmeOnerileri.</summary>
    public static EvaluationSections Read(string? evaluationJson, string? aiSummary, string? aiAction) =>
        Parse(evaluationJson) ?? new EvaluationSections((aiSummary ?? "").Trim(), IyilestirmeOnerileri: (aiAction ?? "").Trim());

    /// <summary>Kaynak: "ai" | "ai_edited" | "manual". Kayıtlı kaynak yoksa eski alanlardan (AiEdited) çıkarılır.</summary>
    public static string SourceOf(string? evaluationSource, bool aiEdited, bool hasContent) =>
        evaluationSource is SourceAi or SourceAiEdited or SourceManual ? evaluationSource
        : !hasContent ? SourceManual : aiEdited ? SourceAiEdited : SourceAi;

    /// <summary>
    /// Kaydetmede yeni kaynak. manualFlag: "Kendi değerlendirmemi yazacağım" ile yazıldı. changed: metin mevcut kayıttan farklı.
    /// Yapay zekâ metni hiç değiştirilmeden kaydedilirse "ai", değiştirilirse "ai_edited"; elle yazılan hep "manual".
    /// </summary>
    public static string SourceOnSave(string currentSource, bool manualFlag, bool changed) =>
        manualFlag || currentSource == SourceManual ? SourceManual
        : currentSource == SourceAiEdited || changed ? SourceAiEdited : SourceAi;

    public static string? Validate(EvaluationSections s)
    {
        var t = Trim(s);
        if (t.IsEmpty) return "En az bir bölüm doldurulmalıdır.";
        if (new[] { t.GenelBasari, t.ZorlanilanKonular, t.BasariliCiktilar, t.EksikKazanimlar, t.IyilestirmeOnerileri }.Any(x => x.Length > MaxChars))
            return $"Her bölüm en fazla {MaxChars} karakter olabilir.";
        return null;
    }

    /// <summary>Excel kutusu için kısa başlıklı birleşik metin (satır başına bir bölüm).</summary>
    public static List<string> ExcelLines(EvaluationSections s)
    {
        var short_ = new[] { "Genel başarı", "Zorlanılan konular", "Başarılı çıktılar", "Eksik kazanımlar", "İyileştirme önerileri" };
        var texts = new[] { s.GenelBasari, s.ZorlanilanKonular, s.BasariliCiktilar, s.EksikKazanimlar, s.IyilestirmeOnerileri };
        var res = new List<string>();
        for (int i = 0; i < 5; i++)
            if (!string.IsNullOrWhiteSpace(texts[i])) res.Add($"{short_[i]}: {texts[i].Trim()}");
        return res;
    }

    public static string Brief(string? s, int n = 120) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n].TrimEnd() + "…";
}
