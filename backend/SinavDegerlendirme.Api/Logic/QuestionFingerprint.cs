using System.Security.Cryptography;
using System.Text;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[RAPOR] Soru bankası için soru parmak izi ve kısa metin yardımcıları (saf).</summary>
public static class QuestionFingerprint
{
    /// <summary>Soru bankasında saklanan/karşılaştırılan kök uzunluğu (karakter).</summary>
    public const int MaxStemChars = 500;

    /// <summary>Kök kısaltılır; kısaltılmış metin hem saklanır hem benzerlikte kullanılır (tutarlılık için).</summary>
    public static string ShortStem(string stem)
    {
        var s = (stem ?? "").Trim();
        return s.Length <= MaxStemChars ? s : s[..MaxStemChars];
    }

    /// <summary>
    /// Normalize kök + (sıradan bağımsız) normalize şıkların SHA-256 özeti. Biçim, büyük/küçük harf ve noktalama farkı özeti değiştirmez.
    /// </summary>
    public static string Compute(string stem, IEnumerable<string> options)
    {
        var norm = QuestionMatcher.Normalize(ShortStem(stem));
        var opts = options.Select(QuestionMatcher.Normalize).Where(o => o.Length > 0).OrderBy(o => o, StringComparer.Ordinal);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(norm + "\n" + string.Join("\n", opts)));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
