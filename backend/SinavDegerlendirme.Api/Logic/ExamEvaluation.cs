using System.Text.Json;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YZ] Sınavın genel değerlendirmesi. 13.12.2026'dan beri (tasarım A) yalnızca iki metin yazılır: GenelBasari = "Yorum",
/// IyilestirmeOnerileri = "İyileştirme". Sayılar, çıktılar ve zor sorular metne değil karta sistemce yazılır
/// (Logic/EvaluationFacts.cs). Diğer üç alan eski kayıtlar için durur; gösterilmez, yeni kayıtta boş yazılır.
/// </summary>
public record EvaluationSections(string GenelBasari = "", string ZorlanilanKonular = "", string BasariliCiktilar = "",
    string EksikKazanimlar = "", string IyilestirmeOnerileri = "")
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(GenelBasari) && string.IsNullOrWhiteSpace(ZorlanilanKonular) &&
        string.IsNullOrWhiteSpace(BasariliCiktilar) && string.IsNullOrWhiteSpace(EksikKazanimlar) && string.IsNullOrWhiteSpace(IyilestirmeOnerileri);

    public const string YorumTitle = "Yorum", IyilestirmeTitle = "İyileştirme";

    /// <summary>(başlık, metin) çiftleri: Yorum ve İyileştirme; boş olan atlanır.</summary>
    public List<(string Title, string Text)> NonEmpty() => new[] { (YorumTitle, GenelBasari), (IyilestirmeTitle, IyilestirmeOnerileri) }
        .Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => (x.Item1, x.Item2.Trim())).ToList();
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
        if (string.IsNullOrWhiteSpace(t.GenelBasari) && string.IsNullOrWhiteSpace(t.IyilestirmeOnerileri))
            return "Yorum ya da iyileştirme alanlarından en az biri doldurulmalıdır.";
        if (new[] { t.GenelBasari, t.ZorlanilanKonular, t.BasariliCiktilar, t.EksikKazanimlar, t.IyilestirmeOnerileri }.Any(x => x.Length > MaxChars))
            return $"Her bölüm en fazla {MaxChars} karakter olabilir.";
        return null;
    }

    /// <summary>Excel kutusu için kısa başlıklı birleşik metin (satır başına bir bölüm).</summary>
    public static List<string> ExcelLines(EvaluationSections s)
    {
        return s.NonEmpty().Select(x => $"{x.Title}: {x.Text}").ToList();
    }

    public static string Brief(string? s, int n = 120) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n].TrimEnd() + "…";
}
