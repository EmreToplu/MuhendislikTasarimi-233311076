using System.Globalization;
using System.Text;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>İki kitapçıktaki aynı soru: Ref = başvuru kitapçığındaki soru no, Other = diğer kitapçıktaki soru no.</summary>
public record QuestionPair(int RefNo, int OtherNo, double Score, bool Exact);

/// <summary>
/// Kitapçıklar arası soru eşleştirme. API çağrısı yapmaz; metin normalizasyonu + benzerlik kullanır.
/// Benzerlik: soru kökünün karakter 3-gram Dice katsayısı (%70) + şık kümesinin benzerliği (%30; şıklar
/// kitapçıklarda yer değiştirmiş olabileceği için sırasız karşılaştırılır).
/// Atama açgözlüdür: en yüksek puanlı çiftten başlanır, her soru bir kez kullanılır.
/// </summary>
public static class QuestionMatcher
{
    private static readonly CultureInfo Tr = new("tr-TR");

    /// <summary>Bu eşiğin üstü otomatik eşleşir.</summary>
    public const double AutoThreshold = 0.86;
    /// <summary>Bu eşik ile otomatik eşik arası "öneri" olarak gösterilir.</summary>
    public const double SuggestThreshold = 0.45;

    public static string Normalize(string s)
    {
        var lower = s.ToLower(Tr);
        var sb = new StringBuilder(lower.Length);
        bool space = false;
        foreach (var ch in lower)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); space = false; }
            else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Trim();
    }

    private static HashSet<string> Grams(string norm)
    {
        var set = new HashSet<string>();
        var t = " " + norm + " ";
        for (int i = 0; i + 3 <= t.Length; i++) set.Add(t.Substring(i, 3));
        return set;
    }

    private static double Dice(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 1;
        if (a.Count == 0 || b.Count == 0) return 0;
        int inter = a.Count(b.Contains);
        return 2.0 * inter / (a.Count + b.Count);
    }

    private sealed record Prepared(string Stem, HashSet<string> StemGrams, List<string> Options, HashSet<string> OptionGrams);

    private static Prepared Prepare(ParsedQuestion q)
    {
        var stem = Normalize(q.Stem);
        var opts = q.Options.Select(Normalize).Where(o => o.Length > 0).OrderBy(o => o, StringComparer.Ordinal).ToList();
        return new Prepared(stem, Grams(stem), opts, Grams(string.Join(" | ", opts)));
    }

    public static double Similarity(ParsedQuestion a, ParsedQuestion b) => Similarity(Prepare(a), Prepare(b));

    private static double Similarity(Prepared a, Prepared b)
    {
        if (a.Stem.Length == 0 && b.Stem.Length == 0 && a.Options.Count == 0 && b.Options.Count == 0) return 0;
        bool sameStem = a.Stem == b.Stem && a.Stem.Length > 0;
        bool sameOpts = a.Options.SequenceEqual(b.Options);
        if (sameStem && sameOpts) return 1;

        double stem = sameStem ? 1 : Dice(a.StemGrams, b.StemGrams);
        if (a.Options.Count == 0 && b.Options.Count == 0) return stem;
        double opts = sameOpts ? 1 : Dice(a.OptionGrams, b.OptionGrams);
        return 0.7 * stem + 0.3 * opts;
    }

    /// <summary>
    /// Başvuru kitapçığı ile diğer kitapçığı eşleştirir.
    /// Dönüş: otomatik eşleşen çiftler + açıkta kalanlar için öneriler (aynı soru tek öneride).
    /// </summary>
    public static (List<QuestionPair> Matched, List<QuestionPair> Suggestions) Match(
        IReadOnlyList<ParsedQuestion> reference, IReadOnlyList<ParsedQuestion> other)
    {
        var a = reference.Select(Prepare).ToList();
        var b = other.Select(Prepare).ToList();
        var scores = new List<(int I, int J, double S)>();
        for (int i = 0; i < a.Count; i++)
            for (int j = 0; j < b.Count; j++)
            {
                var s = Similarity(a[i], b[j]);
                if (s >= SuggestThreshold) scores.Add((i, j, s));
            }
        scores.Sort((x, y) => y.S.CompareTo(x.S));

        var usedA = new HashSet<int>();
        var usedB = new HashSet<int>();
        var matched = new List<QuestionPair>();
        foreach (var (i, j, s) in scores)
        {
            if (s < AutoThreshold) break;
            if (usedA.Contains(i) || usedB.Contains(j)) continue;
            usedA.Add(i); usedB.Add(j);
            matched.Add(new QuestionPair(reference[i].No, other[j].No, Math.Round(s, 3), s >= 0.999));
        }

        var suggestions = new List<QuestionPair>();
        foreach (var (i, j, s) in scores)
        {
            if (s >= AutoThreshold && usedA.Contains(i) && usedB.Contains(j)) continue;
            if (usedA.Contains(i) || usedB.Contains(j)) continue;
            usedA.Add(i); usedB.Add(j);
            suggestions.Add(new QuestionPair(reference[i].No, other[j].No, Math.Round(s, 3), false));
        }
        return (matched.OrderBy(m => m.RefNo).ToList(), suggestions.OrderBy(m => m.RefNo).ToList());
    }
}
