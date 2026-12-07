using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [ROLLER] Bologna'daki koordinatör adını ("DR. ÖĞRETİM ÜYESİ SEMA  SERVİ", "DOÇ.DR. ADEM GÖLCÜK") sistemdeki kullanıcı adıyla
/// karşılaştırır: unvanlar ve noktalama atılır, Türkçe harfler sadeleştirilir, büyük-küçük harf fark etmez.
/// </summary>
public static class PersonNameMatcher
{
    private static readonly HashSet<string> Titles = new(StringComparer.Ordinal)
    {
        "PROF", "DR", "DOC", "DOCENT", "OGR", "OGRETIM", "UYESI", "UYE", "GOR", "GOREVLISI", "ARS", "ARAS", "ARASTIRMA",
        "OKUTMAN", "OKT", "UZM", "UZMAN", "YRD", "YARDIMCI", "PROFESOR", "OGRT",
    };
    private static readonly CultureInfo Tr = new("tr-TR");

    /// <summary>Karşılaştırma anahtarı: unvansız, sade harfli, tek boşluklu ad. Boş ad için "".</summary>
    public static string Key(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var upper = name.ToUpper(Tr)
            .Replace('Ç', 'C').Replace('Ğ', 'G').Replace('İ', 'I').Replace('I', 'I').Replace('Ö', 'O').Replace('Ş', 'S').Replace('Ü', 'U').Replace('Â', 'A').Replace('Î', 'I').Replace('Û', 'U');
        var sb = new StringBuilder();
        foreach (var ch in upper.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        var words = Regex.Split(sb.ToString(), @"[^A-Z0-9]+").Where(w => w.Length > 0 && !Titles.Contains(w));
        return string.Join(' ', words);
    }

    /// <summary>Adı eşleşen tek kullanıcıyı döner; hiç yoksa ya da birden fazlaysa null.</summary>
    public static T? Match<T>(string? coordinator, IEnumerable<T> people, Func<T, string> nameOf) where T : class
    {
        var key = Key(coordinator);
        if (key.Length == 0) return null;
        var hits = people.Where(p => Key(nameOf(p)) == key).Take(2).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }
}
