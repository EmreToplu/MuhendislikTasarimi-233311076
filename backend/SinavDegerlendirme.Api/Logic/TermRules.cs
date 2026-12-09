using System.Text.Json;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

// [SINAV] Değerlendirme planı, sürümlü kurallar ve dönem sonucu anlık görüntüsü (saf mantık).

public record RangeJson(string Letter, int Min, int Max, string Description, double Coefficient);

public record RuleVersionInfo(int Id, string Kind, string JsonValue, string EffectiveYear, Semester EffectiveSemester,
    DateTime EffectiveFrom, DateTime CreatedAt);

/// <summary>Plan bileşeni: Key ("Vize", "Final", "Proje", "Odev", "Uygulama", "KisaSinav"), Label, Weight.</summary>
public record PlanComponent(string Key, string Label, double Weight);

/// <summary>Kesinleştirme anındaki plan: kullanılan ağırlıklar, bütünleme kuralı, harf aralıkları ve bileşenler.</summary>
public record TermPlanSnapshot(string Year, Semester Semester, Dictionary<string, double> Weights, MakeupRule MakeupRule,
    List<RangeJson> Ranges, List<PlanComponent> Components, bool HasMakeup);

public static class EvaluationPlans
{
    public static readonly string[] Keys = { "Vize", "Final", "Proje", "Odev", "Uygulama", "KisaSinav" };

    public static string Label(string key) => key switch
    {
        "Vize" => "Vize", "Final" => "Final", "Proje" => "Proje", "Odev" => "Ödev", "Uygulama" => "Uygulama", "KisaSinav" => "Kısa Sınav", _ => key
    };

    /// <summary>Sınav türünün plandaki bileşen anahtarı. Bütünleme finalin yerine geçer, ayrı bileşen değildir (null).</summary>
    public static string? KeyOf(ExamType t) => t switch
    {
        ExamType.Vize => "Vize",
        ExamType.Final => "Final",
        ExamType.Proje => "Proje",
        ExamType.Odev => "Odev",
        ExamType.Uygulama => "Uygulama",
        ExamType.KisaSinav => "KisaSinav",
        _ => null
    };

    /// <summary>Vize/Final/Bütünleme bir derste tek; diğer bileşenler birden fazla olabilir.</summary>
    public static bool IsSingle(ExamType t) => t is ExamType.Vize or ExamType.Final or ExamType.Butunleme;

    public static readonly Dictionary<string, double> DefaultWeights = new() { ["Vize"] = 40, ["Final"] = 60 };

    /// <summary>Ağırlıklar geçerli mi (anahtarlar tanımlı, negatif değil, toplam 100)? Hata yoksa null.</summary>
    public static string? Validate(IReadOnlyDictionary<string, double> weights)
    {
        if (weights.Count == 0) return "En az bir bileşen için ağırlık girilmelidir.";
        foreach (var (k, v) in weights)
        {
            if (!Keys.Contains(k)) return $"Bilinmeyen bileşen: {k}.";
            if (v < 0 || double.IsNaN(v)) return "Ağırlıklar negatif olamaz.";
        }
        var sum = weights.Values.Sum();
        if (Math.Abs(sum - 100) > 0.0001) return $"Ağırlıkların toplamı 100 olmalıdır (şu an {Math.Round(sum, 2)}).";
        return null;
    }

    public static Dictionary<string, double> ParseWeights(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, double>>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public static string SerializeWeights(IReadOnlyDictionary<string, double> w)
        => JsonSerializer.Serialize(Keys.Where(w.ContainsKey).ToDictionary(k => k, k => w[k]));

    public static List<PlanComponent> Components(IReadOnlyDictionary<string, double> w)
        => Keys.Where(w.ContainsKey).Select(k => new PlanComponent(k, Label(k), w[k])).ToList();

    /// <summary>
    /// Dönem değerlendirmesi açılabilir mi? Planda ağırlığı olan her bileşen türünden en az bir sınav tamamlanmış olmalı
    /// ("Final" için Final ya da Bütünleme).
    /// </summary>
    public static bool CanEvaluate(IEnumerable<Exam> exams, IReadOnlyDictionary<string, double> weights)
    {
        var list = exams.ToList();
        // Ana sınav, bağlı bileşenleriyle birlikte tamamlanınca hazır sayılır; bir ana sınava bağlı bileşenler ayrı plan grubu değildir.
        var done = list.Where(e => e.ParentType == null && e.CompletedStep >= 5 && (!ComponentMix.IsMain(e.Type) || ComponentMix.IsReady(e, list))).ToList();
        foreach (var (key, w) in weights)
        {
            if (w <= 0) continue;
            bool ok = key == "Final"
                ? done.Any(e => e.Type is ExamType.Final or ExamType.Butunleme)
                : done.Any(e => KeyOf(e.Type) == key);
            if (!ok) return false;
        }
        return weights.Any(x => x.Value > 0);
    }
}

public static class RuleVersioning
{
    public const string KindWeights = "Weights", KindGradeScale = "GradeScale", KindMakeup = "MakeupRule";
    public static readonly string[] Kinds = { KindWeights, KindGradeScale, KindMakeup };

    /// <summary>Dönem sıralaması: akademik yıl başlangıcı × 3 + dönem (Güz &lt; Bahar &lt; Yaz).</summary>
    public static int PeriodOrder(string? academicYear, Semester sem)
    {
        int start = 0;
        if (!string.IsNullOrEmpty(academicYear) && academicYear.Length >= 4 && int.TryParse(academicYear[..4], out var y)) start = y;
        return start * 3 + (int)sem;
    }

    /// <summary>
    /// Bir derse (yıl/dönem) uygulanacak sürüm: yürürlük dönemi dersin dönemine eşit ya da öncesi olanların en yenisi
    /// (aynı dönemde birden fazla varsa en son eklenen). Hiçbiri yoksa en eski sürüm.
    /// </summary>
    public static RuleVersionInfo? Resolve(IEnumerable<RuleVersionInfo> all, string kind, string academicYear, Semester sem)
    {
        var list = all.Where(v => v.Kind == kind).ToList();
        if (list.Count == 0) return null;
        int target = PeriodOrder(academicYear, sem);
        var applicable = list.Where(v => PeriodOrder(v.EffectiveYear, v.EffectiveSemester) <= target).ToList();
        if (applicable.Count > 0)
            return applicable.OrderByDescending(v => PeriodOrder(v.EffectiveYear, v.EffectiveSemester))
                .ThenByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).First();
        return list.OrderBy(v => PeriodOrder(v.EffectiveYear, v.EffectiveSemester)).ThenBy(v => v.Id).First();
    }

    public static string SerializeRanges(IEnumerable<GradeRange> ranges)
        => JsonSerializer.Serialize(ranges.OrderByDescending(r => r.Min)
            .Select(r => new RangeJson(r.Letter, r.Min, r.Max, r.Description ?? "", r.Coefficient)).ToList());

    public static List<GradeRange> ParseRanges(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<RangeJson>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            return list.OrderByDescending(r => r.Min)
                .Select(r => new GradeRange { Letter = r.Letter, Min = r.Min, Max = r.Max, Description = r.Description, Coefficient = r.Coefficient }).ToList();
        }
        catch (JsonException) { return new(); }
    }

    public static string SerializeMakeup(MakeupRule r) => JsonSerializer.Serialize(r.ToString());

    public static MakeupRule? ParseMakeup(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<string>(json);
            return Enum.TryParse<MakeupRule>(s, out var r) ? r : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Kesinleşmiş dönem sonucunun saklanması ve doğrulanması.</summary>
public static class TermSnapshots
{
    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    public static string SerializePlan(TermPlanSnapshot p) => JsonSerializer.Serialize(p);
    public static TermPlanSnapshot? DeserializePlan(string json)
    {
        try { return JsonSerializer.Deserialize<TermPlanSnapshot>(json, Opts); } catch (JsonException) { return null; }
    }

    public static string SerializeRows(IEnumerable<TermRow> rows) => JsonSerializer.Serialize(rows);
    public static List<TermRow> DeserializeRows(string json)
    {
        try { return JsonSerializer.Deserialize<List<TermRow>>(json, Opts) ?? new(); } catch (JsonException) { return new(); }
    }

    /// <summary>
    /// Kesinleştirmeden sonra not değişikliği oldu mu? Aynı plan ve aralıklarla canlı hesaplanan sonuç, saklanan sonuçtan
    /// (dönem puanı ya da harf) farklıysa, ya da öğrenci kümesi değiştiyse fark vardır. Fark yoksa boş döner.
    /// </summary>
    public static List<string> Differences(IReadOnlyList<TermRow> snapshot, IReadOnlyList<TermRow> live)
    {
        var diffs = new List<string>();
        var snap = snapshot.ToDictionary(r => r.StudentNo);
        foreach (var l in live)
        {
            if (!snap.TryGetValue(l.StudentNo, out var s)) { diffs.Add(l.StudentNo); continue; }
            if (s.TermScore != l.TermScore || s.Letter != l.Letter) diffs.Add(l.StudentNo);
        }
        diffs.AddRange(snap.Keys.Where(k => live.All(l => l.StudentNo != k)));
        return diffs.Distinct().ToList();
    }
}
