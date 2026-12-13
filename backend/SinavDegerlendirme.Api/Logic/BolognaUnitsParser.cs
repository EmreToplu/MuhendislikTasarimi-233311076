using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bologna "Birimler" sayfasındaki bir program (sistemde bir bölüm olarak karşılanır).</summary>
/// <param name="DepartmentName">Birimler ağacındaki bölüm adı (programın üst düğümü).</param>
/// <param name="ProgramName">Programın adı (çoğu zaman bölüm adıyla aynıdır).</param>
/// <param name="ProgramType">Lisans, Önlisans, Lisans (İngilizce)…</param>
/// <param name="DerslerUrl">Programın "Dersler" sayfası; ders kataloğu ve öğrenme çıktıları buradan çekilir.</param>
public record BolognaProgram(string DepartmentName, string ProgramName, string ProgramType, string DerslerUrl);

/// <summary>Birimler sayfasındaki bir birim (fakülte, meslek yüksekokulu, yüksekokul, konservatuvar).</summary>
public record BolognaUnit(string Name, List<BolognaProgram> Programs);

/// <summary>
/// [YONETIM] Bologna "Birimler" sayfasını (https://bologna.selcuk.edu.tr/tr/Birimler) okur: birim → bölüm → program ağacı.
/// Enstitüler alınmaz (yalnızca lisansüstü programları var; sistem lisansüstüne göre kurulmadı).
/// </summary>
public static class BolognaUnitsParser
{
    public const string DefaultUrl = "https://bologna.selcuk.edu.tr/tr/Birimler";

    public static string? ValidateUrl(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url)) return "Birimler sayfasının adresi zorunludur.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            return "Geçerli bir adres girin (https://bologna.selcuk.edu.tr/tr/Birimler).";
        if (!u.Host.Equals("bologna.selcuk.edu.tr", StringComparison.OrdinalIgnoreCase))
            return "Adres bologna.selcuk.edu.tr alanında olmalıdır.";
        uri = u;
        return null;
    }

    /// <summary>
    /// Gerçek Birimler sayfası birim listesini içermez: sayfa açıldıktan sonra betik
    /// "/{dil}/partialBirimListele/?id={id}" adresinden listeyi ayrıca yükler. Sayfada bu betik varsa
    /// listenin adresini döner, yoksa null. Dil ve kimlik betikteki "var lang = 'tr'" ve "var id = ''" satırlarından,
    /// bulunamazsa dil sayfa adresinin ilk parçasından (yoksa "tr") alınır.
    /// </summary>
    public static Uri? PartialListUri(string html, Uri pageUri)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains("partialBirimListele", StringComparison.OrdinalIgnoreCase)) return null;
        var lang = Regex.Match(html, @"var\s+lang\s*=\s*['""]([A-Za-z]{2})['""]").Groups[1].Value;
        if (string.IsNullOrEmpty(lang))
        {
            var first = pageUri.AbsolutePath.Trim('/').Split('/')[0];
            lang = Regex.IsMatch(first, "^[A-Za-z]{2}$") ? first : "tr";
        }
        var id = Regex.Match(html, @"var\s+id\s*=\s*['""]([^'""]*)['""]").Groups[1].Value;
        return new Uri(pageUri, $"/{lang.ToLowerInvariant()}/partialBirimListele/?id={Uri.EscapeDataString(id)}");
    }

    public static bool IsInstitute(string unitName) =>
        unitName.Contains("Enstitü", StringComparison.CurrentCultureIgnoreCase) || unitName.Contains("ENSTİTÜ", StringComparison.Ordinal);

    public static List<BolognaUnit> Parse(string html, Uri? baseUri = null)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var root = doc.DocumentNode.SelectNodes("//ol[contains(concat(' ', normalize-space(@class), ' '), ' dd-list ')]")
            ?.FirstOrDefault(ol => !ol.Ancestors("ol").Any(a => a.GetAttributeValue("class", "").Contains("dd-list")));
        var units = new List<BolognaUnit>();
        if (root == null) return units;

        foreach (var unitLi in root.Elements("li"))
        {
            var unitName = HandleText(unitLi);
            if (string.IsNullOrWhiteSpace(unitName) || IsInstitute(unitName)) continue;
            var programs = new List<BolognaProgram>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var handle in unitLi.Descendants("div").Where(d => d.GetAttributeValue("class", "").Contains("dd-handle")))
            {
                var link = handle.Descendants("a").Select(a => a.GetAttributeValue("href", ""))
                    .FirstOrDefault(h => h.Contains("/Dersler/", StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrEmpty(link)) continue;
                var url = System.Net.WebUtility.HtmlDecode(link).Trim();
                if (baseUri != null && Uri.TryCreate(baseUri, url, out var abs)) url = abs.ToString();
                if (!seen.Add(url)) continue;

                var programLi = handle.ParentNode;
                var programName = Normalize(handle.Element("text")?.InnerText ?? "");
                var type = Normalize(handle.Element("span")?.InnerText ?? "").Trim('(', ')', ' ');
                type = BalanceParens(type);
                // bölüm: programın bir üstündeki li (birimin kendisi değilse)
                var deptLi = programLi.Ancestors("li").FirstOrDefault();
                var deptName = deptLi != null && deptLi != unitLi ? HandleText(deptLi) : programName;
                if (string.IsNullOrWhiteSpace(programName)) programName = deptName;
                programs.Add(new BolognaProgram(deptName, programName, string.IsNullOrWhiteSpace(type) ? "Lisans" : type, url));
            }
            if (programs.Count > 0) units.Add(new BolognaUnit(unitName, programs));
        }
        return units;
    }

    /// <summary>
    /// Sistemde açılacak bölüm adı: program adı; aynı birimde aynı adlı birden fazla program varsa türü parantezle eklenir
    /// (ör. "İktisat (Lisans (İngilizce))" yerine "İktisat (İngilizce)").
    /// </summary>
    public static string DepartmentNameFor(BolognaProgram p, IEnumerable<BolognaProgram> siblings)
    {
        var same = siblings.Count(s => string.Equals(s.ProgramName, p.ProgramName, StringComparison.CurrentCultureIgnoreCase));
        if (same <= 1) return p.ProgramName;
        var t = p.ProgramType;
        var inner = Regex.Match(t, @"\(([^()]+)\)");
        return $"{p.ProgramName} ({(inner.Success ? inner.Groups[1].Value : t)})";
    }

    private static string HandleText(HtmlNode li)
    {
        var h = li.Elements("div").FirstOrDefault(d => d.GetAttributeValue("class", "").Contains("dd-handle"));
        return Normalize(h?.Element("text")?.InnerText ?? "");
    }

    private static string BalanceParens(string s)
    {
        var open = s.Count(c => c == '(');
        var close = s.Count(c => c == ')');
        return open > close ? s + new string(')', open - close) : s;
    }

    private static string Normalize(string s) => Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
}
