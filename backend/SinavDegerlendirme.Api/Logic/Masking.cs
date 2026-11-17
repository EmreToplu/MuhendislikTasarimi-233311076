using System.Globalization;
using System.Text;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Toplu raporlarda öğrenci kimliğini gizleyen saf fonksiyonlar. Ekranda yetkili kullanıcıya açık gösterilir.</summary>
public static class Masking
{
    private static readonly CultureInfo Tr = new("tr-TR");

    /// <summary>
    /// Öğrenci numarasının ilk iki ve son iki hanesi kalır: "211234576" → "21*****76".
    /// 5 haneden kısa numaralarda yalnızca ilk hane kalır.
    /// </summary>
    public static string StudentNo(string? no)
    {
        var s = (no ?? "").Trim();
        if (s.Length == 0) return "";
        if (s.Length <= 4) return s[..1] + new string('*', s.Length - 1);
        return s[..2] + new string('*', s.Length - 4) + s[^2..];
    }

    /// <summary>Ad soyad baş harflere indirilir: "Emre Toplu" → "E. T."; çok parçalı adlarda her parça.</summary>
    public static string Name(string? fullName)
    {
        var parts = (fullName ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            var first = p.TrimStart('(', '"', '\'').FirstOrDefault(char.IsLetter);
            if (first == default) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(char.ToUpper(first, Tr)).Append('.');
        }
        return sb.ToString();
    }
}
