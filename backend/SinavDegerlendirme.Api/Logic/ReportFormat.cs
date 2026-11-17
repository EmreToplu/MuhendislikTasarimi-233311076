using System.Globalization;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// Rapor değerlerinin biçimlendirmesi — tek yardımcı. Ön uçtaki <c>fmt(n, digits)</c> ile aynı davranır
/// (en fazla <c>digits</c> ondalık, sondaki sıfırlar atılır, ondalık ayırıcı virgül), böylece PDF/Word/Excel
/// çıktıları ekrandakiyle aynı görünür. Kültür verisine bağlı değildir.
/// </summary>
public static class ReportFormat
{
    public const string Missing = "—";

    /// <summary>Ekrandaki fmt(n, digits): 72.5 → "72,5", 70 → "70". Varsayılan 2 hane (özet kutuları), oranlarda 1, soru yüzdesinde 0.</summary>
    public static string Num(double? n, int digits = 2)
    {
        if (n is null || double.IsNaN(n.Value) || double.IsInfinity(n.Value)) return Missing;
        var v = Math.Round(n.Value, digits, MidpointRounding.AwayFromZero);
        if (v == 0) v = 0; // "-0" olmasın
        return v.ToString("0." + new string('#', Math.Max(0, digits)), CultureInfo.InvariantCulture).TrimEnd('.').Replace('.', ',');
    }

    /// <summary>Ekrandaki "%{fmt(rate, 1)}".</summary>
    public static string Percent(double? n, int digits = 1) => n is null ? Missing : "%" + Num(n, digits);

    /// <summary>Madde analizi değerleri her zaman iki haneli gösterilir (0,45; 0,30).</summary>
    public static string Fixed2(double? n) =>
        n is null ? Missing : Math.Round(n.Value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    public static string Date(DateTime d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
