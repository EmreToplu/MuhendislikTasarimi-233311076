using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[ROLLER] Bologna "Dersler" sayfasındaki bir ders satırı.</summary>
public record CatalogCourseRow(string Code, string Name, int CurriculumSemester, double Ects, string CourseType, string Coordinator, string? BolognaId = null);

/// <summary>[ROLLER] Bologna ders ayrıntısındaki "DERS ÖĞRENİM ÇIKTILARI" satırı.</summary>
/// <param name="Pc">İlişkili program çıktısı numaraları, virgülle ("1,2,10"); ders ayrıntısındaki "DERS ÖĞRENİM ÇIKTILARI VE PROGRAM
/// ÇIKTILARI İLİŞKİLERİ" tablosundan. İlişki yoksa ya da tablo yoksa null.</param>
public record CatalogOutcomeRow(string Code, string Description, string Contribution, string? Pc = null);

/// <summary>Programın bir çıktısı (Bologna "Program Çıktıları" sayfası): numara, kod ("P.Ç. 1") ve açıklama.</summary>
public record ProgramOutcomeRow(int No, string Code, string Description);

/// <summary>
/// [ROLLER] Bologna "Dersler" sayfasının HTML'ini ayrıştırır. Sayfa her dönem için bir tablo üretir: başlık hücresi "Dönem N",
/// satırlar sırayla Dersin Kodu · Ders Adı · AKTS · Tür · Koordinatör Adı. Saf mantık; ağ çağrısı içermez.
/// </summary>
public static class BolognaCatalogParser
{
    private static readonly Regex SemesterRx = new(@"Dönem\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CodeRx = new(@"^\d[\dA-Za-z\-\.]*$", RegexOptions.CultureInvariant);
    private static readonly Regex DetailIdRx = new(@"sDgetir\(\s*'?(\d+)'?\s*\)", RegexOptions.CultureInvariant);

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

    /// <summary>
    /// Ders ayrıntısı adresi. Dersler sayfası bir dersi "/Home/IDersAyrinti?id=…&amp;lang=tr&amp;programId=…" ile yükler;
    /// lang ve programId Dersler adresinden (…/tr/Dersler/{programId}) alınır.
    /// </summary>
    public static Uri DetailUri(Uri dersler, string bolognaId)
    {
        var parts = dersler.AbsolutePath.Trim('/').Split('/');
        var idx = Array.FindIndex(parts, p => p.Equals("Dersler", StringComparison.OrdinalIgnoreCase));
        var lang = idx > 0 ? parts[idx - 1] : "tr";
        var program = idx >= 0 && idx + 1 < parts.Length ? parts[idx + 1] : "";
        return new Uri(dersler, $"/Home/IDersAyrinti?id={Uri.EscapeDataString(bolognaId)}&lang={Uri.EscapeDataString(lang)}&programId={Uri.EscapeDataString(program)}");
    }

    /// <summary>Ders ayrıntısındaki "DERS ÖĞRENİM ÇIKTILARI" tablosu (program çıktısı ilişki tablosu hariç).</summary>
    public static List<CatalogOutcomeRow> ParseOutcomes(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var list = new List<CatalogOutcomeRow>();
        foreach (var table in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
        {
            var title = Normalize(table.SelectSingleNode(".//thead//th")?.InnerText ?? "");
            var upper = title.ToUpper(new System.Globalization.CultureInfo("tr-TR"));
            if (!upper.Contains("ÖĞRENİM ÇIKTILARI") || upper.Contains("PROGRAM")) continue;
            foreach (var tr in table.SelectNodes(".//tbody/tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var td = tr.SelectNodes("./td");
                if (td == null || td.Count < 2) continue;
                var code = Normalize(td[0].InnerText);
                var desc = Normalize(td[1].InnerText);
                if (code.Length == 0 || desc.Length == 0) continue;
                list.Add(new CatalogOutcomeRow(code, desc, td.Count > 2 ? Normalize(td[2].InnerText) : ""));
            }
            break;
        }
        // DÖÇ ↔ PÇ ilişkisi: satırlar "PÇ n", sütunlar "DÖÇ m"; işaretli kutu ilişki var demek
        var map = ParseOutcomeProgramMap(doc);
        for (var i = 0; i < list.Count; i++)
            if (map.TryGetValue(i + 1, out var pcs) && pcs.Count > 0)
                list[i] = list[i] with { Pc = string.Join(",", pcs.OrderBy(x => x)) };
        return list;
    }

    private static readonly Regex NumRx = new(@"(\d+)\s*$", RegexOptions.Compiled);

    /// <summary>DÖÇ sırası (1'den) → ilişkili PÇ numaraları.</summary>
    private static Dictionary<int, List<int>> ParseOutcomeProgramMap(HtmlDocument doc)
    {
        var result = new Dictionary<int, List<int>>();
        foreach (var table in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
        {
            var upper = Normalize(table.SelectSingleNode(".//thead//th")?.InnerText ?? "").ToUpper(new System.Globalization.CultureInfo("tr-TR"));
            if (!upper.Contains("PROGRAM ÇIKTILARI") || !upper.Contains("İLİŞKİ")) continue;
            var headRows = table.SelectNodes(".//thead/tr");
            if (headRows == null || headRows.Count < 2) break;
            var cols = new List<int>();   // sütun sırası → DÖÇ numarası
            var ths = headRows[1].SelectNodes("./th")?.Skip(1).ToList() ?? new();
            for (var j = 0; j < ths.Count; j++)
            {
                var m = NumRx.Match(Normalize(ths[j].InnerText));
                cols.Add(m.Success ? int.Parse(m.Groups[1].Value) : j + 1);
            }
            foreach (var tr in table.SelectNodes(".//tbody/tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var td = tr.SelectNodes("./td");
                if (td == null || td.Count < 2) continue;
                var pm = NumRx.Match(Normalize(td[0].InnerText));
                if (!pm.Success) continue;
                var pc = int.Parse(pm.Groups[1].Value);
                for (var j = 1; j < td.Count && j - 1 < cols.Count; j++)
                {
                    var box = td[j].SelectSingleNode(".//input");
                    if (box == null || box.Attributes["checked"] == null) continue;
                    var doc_ = cols[j - 1];
                    if (!result.TryGetValue(doc_, out var l)) result[doc_] = l = new List<int>();
                    if (!l.Contains(pc)) l.Add(pc);
                }
            }
            break;
        }
        return result;
    }

    /// <summary>Programın "Program Çıktıları" sayfası adresi: Dersler adresindeki "/Dersler/" yerine "/ProgramCikti/".</summary>
    public static Uri ProgramOutcomesUri(Uri dersler) =>
        new(Regex.Replace(dersler.ToString(), "/Dersler/", "/ProgramCikti/", RegexOptions.IgnoreCase));

    /// <summary>"Program Çıktıları" sayfasındaki tablo: NO ("P.Ç. 1") ve açıklama.</summary>
    public static List<ProgramOutcomeRow> ParseProgramOutcomes(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var list = new List<ProgramOutcomeRow>();
        foreach (var table in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
        {
            var head = string.Join(" ", (table.SelectNodes(".//thead//th") ?? Enumerable.Empty<HtmlNode>()).Select(t => Normalize(t.InnerText)))
                .ToUpper(new System.Globalization.CultureInfo("tr-TR"));
            if (!head.Contains("PROGRAM ÇIKTILARI") || head.Contains("İLİŞKİ")) continue;
            foreach (var tr in table.SelectNodes(".//tbody/tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var td = tr.SelectNodes("./td");
                if (td == null || td.Count < 2) continue;
                var code = Normalize(td[0].InnerText);
                var m = NumRx.Match(code);
                var desc = Normalize(td[1].InnerText);
                if (!m.Success || desc.Length == 0) continue;
                list.Add(new ProgramOutcomeRow(int.Parse(m.Groups[1].Value), code, desc));
            }
            break;
        }
        return list;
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
                var onclick = td[1].SelectSingleNode(".//a[@onclick]")?.GetAttributeValue("onclick", "") ?? "";
                var dm = DetailIdRx.Match(onclick);
                list.Add(new CatalogCourseRow(code.ToUpperInvariant(), name, semester, ects, type, coordinator, dm.Success ? dm.Groups[1].Value : null));
            }
        }
        return list;
    }

    private static string Normalize(string s) => Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();

    private static double ParseNumber(string s) =>
        double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
}
