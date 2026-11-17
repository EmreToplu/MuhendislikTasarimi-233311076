using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YZ] Yapay zekâya giden istem metnini kimliksizleştirir: 8 ve daha çok haneli sayılar (öğrenci numarası) → [NO];
/// verilen sınıf listesindeki adlar (her sıralamada, büyük/küçük harf ve Türkçe harf farkı gözetmeden) → [ÖĞRENCİ].
/// </summary>
public static class Anonymizer
{
    private static readonly Regex Digits = new(@"(?<![\p{L}\p{N}])\d{8,}(?![\p{L}\p{N}])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly CultureInfo Tr = new("tr-TR");

    public static string Clean(string text, IEnumerable<string>? studentNames = null)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var result = text;
        if (studentNames != null)
        {
            var patterns = NamePatterns(studentNames).ToList();
            foreach (var p in patterns) result = p.Replace(result, "[ÖĞRENCİ]");
        }
        return Digits.Replace(result, "[NO]");
    }

    private static IEnumerable<Regex> NamePatterns(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names.OrderByDescending(n => n?.Length ?? 0))
        {
            var tokens = (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length < 2 || tokens.Sum(t => t.Length) < 4) continue;
            var orders = tokens.Length <= 4 ? Permutations(tokens) : new List<string[]> { tokens, tokens.Reverse().ToArray() };
            foreach (var order in orders)
            {
                var body = string.Join(@"\s+", order.Select(Fold));
                if (!seen.Add(body)) continue;
                yield return new Regex(@"(?<![\p{L}\p{N}])" + body + @"(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
            }
        }
    }

    /// <summary>Her harfi küçük/büyük (Türkçe i/İ/ı/I dahil) eşleyen karakter sınıfına çevirir.</summary>
    private static string Fold(string token)
    {
        var sb = new StringBuilder();
        foreach (var ch in token)
        {
            var set = new HashSet<char> { ch, char.ToLower(ch, Tr), char.ToUpper(ch, Tr), char.ToLowerInvariant(ch), char.ToUpperInvariant(ch) };
            if (ch is 'i' or 'İ' or 'ı' or 'I') { set.Add('i'); set.Add('İ'); set.Add('ı'); set.Add('I'); }
            if (set.Count == 1) sb.Append(Regex.Escape(ch.ToString()));
            else sb.Append('[').Append(string.Concat(set.Select(c => Regex.Escape(c.ToString())))).Append(']');
        }
        return sb.ToString();
    }

    private static List<string[]> Permutations(string[] items)
    {
        var res = new List<string[]>();
        void Go(List<string> cur, List<string> rest)
        {
            if (rest.Count == 0) { res.Add(cur.ToArray()); return; }
            for (int i = 0; i < rest.Count; i++)
            {
                var r = new List<string>(rest); var x = r[i]; r.RemoveAt(i);
                cur.Add(x); Go(cur, r); cur.RemoveAt(cur.Count - 1);
            }
        }
        Go(new List<string>(), items.ToList());
        return res;
    }
}
