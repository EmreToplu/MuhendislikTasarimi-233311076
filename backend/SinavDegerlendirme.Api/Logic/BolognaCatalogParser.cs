using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[ROLLER] Bologna "Dersler" sayfasındaki bir ders satırı.</summary>
public record CatalogCourseRow(string Code, string Name, int CurriculumSemester, double Ects, string CourseType, string Coordinator);

/// <summary>
/// [ROLLER] Bologna "Dersler" sayfasının HTML'ini ayrıştırır. Sayfa her dönem için bir tablo üretir: başlık hücresi "Dönem N",
/// satırlar sırayla Dersin Kodu · Ders Adı · AKTS · Tür · Koordinatör Adı. Saf mantık; ağ çağrısı içermez.
/// </summary>
public static class BolognaCatalogParser
{
    private static readonly Regex SemesterRx = new(@"Dönem\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CodeRx = new(@"^\d[\dA-Za-z\-\.]*$", RegexOptions.CultureInvariant);

    /// <summary>Adres yalnızca Selçuk Üniversitesi Bologna sitesinin "Dersler" sayfası olabilir.</summary>
    public static string? ValidateUrl(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url)) return "Bologna ders sayfası adresi zorunludur.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            return "Geçerli bir Bologna adresi girin (https://bologna.selcuk.edu.tr/...).";
        if (!u.Host.Equals("bologna.selcuk.edu.tr", StringComparison.OrdinalIgnoreCase))
            return "Adres bologna.selcuk.edu.tr alanında olmalıdır.";
        if (!u.AbsolutePath.Contains("/dersler/", StringComparison.OrdinalIgnoreCase))
            return "Adres bir Bologna \"Dersler\" sayfası olmalıdır (…/tr/Dersler/…).";
        uri = u;
        return null;
    }

    public static List<CatalogCourseRow> Parse(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var list = new List<CatalogCourseRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var table in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
        {
            var header = table.SelectSingleNode(".//thead//th");
            var m = header == null ? null : SemesterRx.Match(Normalize(header.InnerText));
            if (m == null || !m.Success) continue;
            var semester = int.Parse(m.Groups[1].Value);

            foreach (var tr in table.SelectNodes(".//tbody/tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var td = tr.SelectNodes("./td");
                if (td == null || td.Count < 5) continue;
                var code = Normalize(td[0].InnerText);
                if (!CodeRx.IsMatch(code) || !seen.Add(code)) continue;

                var name = Normalize(td[1].InnerText);
                var ects = ParseNumber(Normalize(td[2].InnerText));
                var type = Normalize(td[3].InnerText).Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) ? "Seçmeli" : "Zorunlu";
                var coordinator = Normalize(td[4].InnerText);
                list.Add(new CatalogCourseRow(code.ToUpperInvariant(), name, semester, ects, type, coordinator));
            }
        }
        return list;
    }

    private static string Normalize(string s) => Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();

    private static double ParseNumber(string s) =>
        double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
}
