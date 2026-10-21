using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Word dosyasından okunan bir soru.</summary>
public record ParsedQuestion(int No, string Stem, List<string> Options)
{
    /// <summary>Soru kökü + şıklar, tek metin (Gemini'ye ve ekrana gönderilir).</summary>
    public string FullText => Options.Count == 0
        ? Stem
        : Stem + "\n" + string.Join("\n", Options.Select((o, i) => $"{(char)('A' + i)}) {o}"));
}

/// <summary>Bir dosyadan (ya da tek dosyanın bir bölümünden) okunan kitapçık.</summary>
public record ParsedBooklet(
    string FileName,
    string? Letter,
    /// <summary>Harfin nereden bulunduğu: "content" (dosya içi başlık), "filename", null (bulunamadı).</summary>
    string? LetterSource,
    List<ParsedQuestion> Questions,
    List<string> Warnings);

public class DocxParseException : Exception
{
    public DocxParseException(string message) : base(message) { }
}

/// <summary>
/// .docx içindeki soruları ayrıştırır.
///
/// Soru başlangıcı adayları: paragraf başında "1.", "1)", "1-", "1:", "Soru 1", "S1." gibi yazılmış numaralar
/// ya da Word'ün otomatik numaralı listesi. Soru metninin içinde de "1." gibi ifadeler geçebileceğinden
/// her aday kabul edilmez: her numara biçimi için ayrı ayrı 1, 2, 3 … diye kesintisiz ilerleyen en uzun zincir
/// dinamik programlamayla bulunur; eşit uzunluktaki zincirlerde, iki soru başlangıcı arasında şık satırları
/// bulunan (gerçek soruya benzeyen) zincir seçilir. En uzun zinciri veren biçim kullanılır.
///
/// Tek dosyada birden fazla kitapçık: "A KİTAPÇIĞI", "KİTAPÇIK TÜRÜ: B", "C GRUBU" gibi kısa başlık satırları
/// bölücü sayılır. Başlık yoksa numaranın yeniden 1'den başladığı yerler kitapçık sınırı kabul edilir.
/// </summary>
public static class DocxQuestionParser
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly CultureInfo Tr = new("tr-TR");

    // ------------------------------------------------------------------ paragraf modeli
    private sealed record Para(int Index, string Text, string? AutoStyle, int? AutoNumber, char? AutoLetter);

    private sealed record Candidate(int Para, int Number, string Style, string Rest);

    // "Soru 12", "SORU-12", "S.12", "S12" (+ isteğe bağlı noktalama)
    private static readonly Regex SoruPrefix = new(@"^\s*(?:soru|s)\s*[\.\-:]?\s*(\d{1,3})(?!\d)\s*[\.\)\-:–—]?\s*(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    // "12.", "12)", "12-", "12:", "12–"   (12.5 gibi ondalıkları dışarıda bırakır)
    private static readonly Regex NumPrefix = new(@"^\s*\(?(\d{1,3})(?!\d)\s*([\.\)\-:–—])(?!\d)\s*(.*)$",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);
    // Şık satırı: "A) ...", "a. ...", "(B) ..."
    private static readonly Regex OptionStart = new(@"^\s*\(?([A-Ha-h])\s*[\)\.]\s*(.*)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    // Aynı satırdaki şıkları ayırmak için: "A) 5   B) 6   C) 7"
    private static readonly Regex InlineOption = new(@"(?:^|\s)\(?([A-Ha-h])\s*\)\s*", RegexOptions.CultureInvariant);

    // Kitapçık başlıkları (büyük harfe çevrilmiş, Türkçe karakterleri sadeleştirilmiş metinde aranır)
    private static readonly Regex[] BookletMarkers =
    {
        new(@"\b([A-D])\s*KITAPCIG[I]?\b"),
        new(@"\bKITAPCIK\s*(?:TURU|TIPI|GRUBU)?\s*[:\-–]?\s*\(?([A-D])\)?(?![A-Z])"),
        new(@"\b([A-D])\s*GRUBU\b"),
        new(@"\bGRUP\s*[:\-–]?\s*\(?([A-D])\)?(?![A-Z])"),
    };

    public static List<ParsedBooklet> Parse(byte[] docx, string fileName)
    {
        var paras = ReadParagraphs(docx, out var headerText);
        if (paras.Count == 0 || paras.All(p => string.IsNullOrWhiteSpace(p.Text)))
            throw new DocxParseException($"\"{fileName}\" dosyasında metin bulunamadı. Dosya boş olabilir ya da sorular resim olarak eklenmiş olabilir.");

        // 1) Kitapçık başlıklarına göre böl
        var markers = new List<(int Para, string Letter)>();
        foreach (var p in paras)
        {
            var letter = MarkerLetter(p.Text);
            if (letter != null && (markers.Count == 0 || markers[^1].Letter != letter))
                markers.Add((p.Index, letter));
        }

        var segments = new List<(int From, int To, string? Letter, string? Source)>();
        if (markers.Count > 0)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                int from = markers[i].Para + 1;
                int to = i + 1 < markers.Count ? markers[i + 1].Para : paras.Count;
                segments.Add((from, to, markers[i].Letter, "content"));
            }
            // İlk başlıktan önce soru varsa (ör. başlık sayfanın altında kalmış) onu da ilk bölüme kat
            if (markers[0].Para > 0 && FindChain(paras, 0, markers[0].Para).Count >= 3)
                segments[0] = (0, segments[0].To, segments[0].Letter, segments[0].Source);
        }
        else
        {
            var letter = MarkerLetter(headerText) ?? LetterFromFileName(fileName);
            var source = MarkerLetter(headerText) != null ? "content" : letter != null ? "filename" : null;
            foreach (var (from, to) in SplitByRestart(paras))
                segments.Add((from, to, letter, source));
            if (segments.Count > 1)
            {
                // Başlıksız ama numarası yeniden başlayan bölümler: harf bilinmiyor
                segments = segments.Select((s, i) => (s.From, s.To, (string?)null, (string?)null)).ToList();
            }
        }

        var result = new List<ParsedBooklet>();
        foreach (var seg in segments)
        {
            var warnings = new List<string>();
            var chain = FindChain(paras, seg.From, seg.To);
            if (chain.Count == 0) continue;
            var questions = BuildQuestions(paras, chain, seg.To);
            if (questions.Any(q => string.IsNullOrWhiteSpace(q.Stem) && q.Options.Count == 0))
                warnings.Add("Bazı soruların metni boş okundu (soru resim olarak eklenmiş olabilir). Bu sorular otomatik eşleşmeyebilir.");
            result.Add(new ParsedBooklet(fileName, seg.Letter, seg.Source, questions, warnings));
        }

        if (result.Count == 0)
            throw new DocxParseException(
                $"\"{fileName}\" dosyasında soru bulunamadı. Soruların başında 1, 2, 3 … biçiminde sıra numarası olmalıdır " +
                "(ör. \"1.\", \"1)\", \"Soru 1\" ya da Word'ün numaralı listesi).");
        return result;
    }

    // ------------------------------------------------------------------ docx okuma
    private static List<Para> ReadParagraphs(byte[] docx, out string headerText)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            throw new DocxParseException("Dosya geçerli bir Word (.docx) dosyası değil. Eski .doc biçimindeyse Word'de \"Farklı Kaydet → .docx\" ile kaydedin.");
        }

        using (zip)
        {
            XDocument Load(string name)
            {
                var e = zip.GetEntry(name);
                if (e == null) return new XDocument();
                using var s = e.Open();
                try { return XDocument.Load(s); }
                catch (Exception ex) { throw new DocxParseException($"Word dosyasının içi okunamadı ({name}: {ex.Message})."); }
            }

            if (zip.GetEntry("word/document.xml") == null)
                throw new DocxParseException("Dosya geçerli bir Word (.docx) dosyası değil (word/document.xml bulunamadı).");

            var doc = Load("word/document.xml");
            var numbering = new Numbering(Load("word/numbering.xml"), Load("word/styles.xml"));

            headerText = string.Join("\n", zip.Entries
                .Where(e => e.FullName.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"))
                .SelectMany(e => Load(e.FullName).Descendants(W + "p").Select(ParaText)));

            var list = new List<Para>();
            var body = doc.Root?.Element(W + "body");
            if (body == null) return list;
            foreach (var p in body.Descendants(W + "p"))
            {
                var text = ParaText(p);
                var (style, num, letter) = numbering.Next(p);
                list.Add(new Para(list.Count, text, style, num, letter));
            }
            return list;
        }
    }

    private static string ParaText(XElement p)
    {
        var sb = new StringBuilder();
        foreach (var e in p.Descendants())
        {
            if (e.Name == W + "t") sb.Append(e.Value);
            else if (e.Name == W + "tab") sb.Append(' ');
            else if (e.Name == W + "br" || e.Name == W + "cr") sb.Append('\n');
        }
        return sb.ToString().Replace(' ', ' ').Trim();
    }

    /// <summary>Word otomatik numaralandırması: paragrafın aldığı numarayı / harfi hesaplar.</summary>
    private sealed class Numbering
    {
        private readonly Dictionary<string, string> _numToAbstract = new();
        private readonly Dictionary<(string Abs, int Lvl), (string Fmt, int Start)> _levels = new();
        private readonly Dictionary<(string Num, int Lvl), int> _startOverride = new();
        private readonly Dictionary<string, (string NumId, int Lvl)> _styleNum = new();
        private readonly Dictionary<string, int[]> _counters = new();
        private readonly HashSet<string> _usedNums = new();

        public Numbering(XDocument numbering, XDocument styles)
        {
            var root = numbering.Root;
            if (root != null)
            {
                foreach (var a in root.Elements(W + "abstractNum"))
                {
                    var id = a.Attribute(W + "abstractNumId")?.Value ?? "";
                    foreach (var l in a.Elements(W + "lvl"))
                    {
                        int lvl = int.TryParse(l.Attribute(W + "ilvl")?.Value, out var x) ? x : 0;
                        var fmt = l.Element(W + "numFmt")?.Attribute(W + "val")?.Value ?? "decimal";
                        int start = int.TryParse(l.Element(W + "start")?.Attribute(W + "val")?.Value, out var st) ? st : 1;
                        _levels[(id, lvl)] = (fmt, start);
                    }
                }
                foreach (var n in root.Elements(W + "num"))
                {
                    var id = n.Attribute(W + "numId")?.Value ?? "";
                    _numToAbstract[id] = n.Element(W + "abstractNumId")?.Attribute(W + "val")?.Value ?? "";
                    foreach (var o in n.Elements(W + "lvlOverride"))
                    {
                        int lvl = int.TryParse(o.Attribute(W + "ilvl")?.Value, out var x) ? x : 0;
                        if (int.TryParse(o.Element(W + "startOverride")?.Attribute(W + "val")?.Value, out var st))
                            _startOverride[(id, lvl)] = st;
                    }
                }
            }
            if (styles.Root != null)
                foreach (var s in styles.Root.Elements(W + "style"))
                {
                    var np = s.Element(W + "pPr")?.Element(W + "numPr");
                    var numId = np?.Element(W + "numId")?.Attribute(W + "val")?.Value;
                    if (numId == null) continue;
                    int lvl = int.TryParse(np!.Element(W + "ilvl")?.Attribute(W + "val")?.Value, out var x) ? x : 0;
                    _styleNum[s.Attribute(W + "styleId")?.Value ?? ""] = (numId, lvl);
                }
        }

        public (string? Style, int? Number, char? Letter) Next(XElement p)
        {
            var ppr = p.Element(W + "pPr");
            var np = ppr?.Element(W + "numPr");
            string? numId = np?.Element(W + "numId")?.Attribute(W + "val")?.Value;
            int lvl = int.TryParse(np?.Element(W + "ilvl")?.Attribute(W + "val")?.Value, out var x) ? x : 0;
            if (numId == null)
            {
                var styleId = ppr?.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
                if (styleId != null && _styleNum.TryGetValue(styleId, out var sn)) { numId = sn.NumId; if (np?.Element(W + "ilvl") == null) lvl = sn.Lvl; }
            }
            if (numId == null || numId == "0" || !_numToAbstract.TryGetValue(numId, out var abs)) return (null, null, null);
            if (!_levels.TryGetValue((abs, lvl), out var def)) def = ("decimal", 1);
            if (def.Fmt is "bullet" or "none") return (null, null, null);

            if (!_counters.TryGetValue(abs, out var c)) _counters[abs] = c = new int[10];
            int start = def.Start;
            if (_startOverride.TryGetValue((numId, lvl), out var so)) start = so;
            if (_usedNums.Add(numId) && _startOverride.ContainsKey((numId, lvl))) c[lvl] = 0;   // yeni liste: baştan say
            c[lvl] = c[lvl] == 0 ? start : c[lvl] + 1;
            for (int i = lvl + 1; i < c.Length; i++) c[i] = 0;
            int value = c[lvl];

            var style = $"auto:{abs}:{lvl}";
            return def.Fmt switch
            {
                "upperLetter" or "lowerLetter" => (style, null, value is >= 1 and <= 8 ? (char)('A' + value - 1) : null),
                "decimal" or "decimalZero" => (style, value, null),
                _ => (null, null, null),
            };
        }
    }

    // ------------------------------------------------------------------ kitapçık harfi
    /// <summary>Türkçe karakterleri sadeleştirip büyük harfe çevirir (karşılaştırma için).</summary>
    public static string Fold(string s)
    {
        var up = s.ToUpper(Tr);
        var sb = new StringBuilder(up.Length);
        foreach (var ch in up)
            sb.Append(ch switch { 'İ' => 'I', 'I' => 'I', 'Ğ' => 'G', 'Ü' => 'U', 'Ş' => 'S', 'Ö' => 'O', 'Ç' => 'C', 'Â' => 'A', 'Î' => 'I', 'Û' => 'U', _ => ch });
        return sb.ToString();
    }

    /// <summary>Kısa bir başlık satırı kitapçık belirtiyorsa harfi döner ("A KİTAPÇIĞI", "Kitapçık Türü: B" …).</summary>
    public static string? MarkerLetter(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length == 0 || t.Length > 70) continue;
            var f = Fold(t);
            foreach (var re in BookletMarkers)
            {
                var m = re.Match(f);
                if (m.Success) return m.Groups[1].Value;
            }
        }
        return null;
    }

    /// <summary>Dosya adındaki tek başına duran A–D harfi: "Vize_A.docx", "kitapcik-b.docx", "Final (C).docx".</summary>
    public static string? LetterFromFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var f = Fold(name);
        var m = Regex.Match(f, @"([A-D])\s*[_\-\s]*KITAPCI");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(f, @"KITAPCI[GK]I?[_\-\s]*([A-D])(?![A-Z])");
        if (m.Success) return m.Groups[1].Value;
        var all = Regex.Matches(f, @"(?<![A-Z0-9])([A-D])(?![A-Z0-9])");
        return all.Count > 0 ? all[^1].Groups[1].Value : null;
    }

    // ------------------------------------------------------------------ soru zinciri
    private static List<Candidate> Candidates(List<Para> paras, int from, int to)
    {
        var list = new List<Candidate>();
        for (int i = from; i < to; i++)
        {
            var p = paras[i];
            if (p.AutoNumber is int an)
            {
                list.Add(new Candidate(i, an, p.AutoStyle!, p.Text));
                continue;
            }
            var t = p.Text;
            if (t.Length == 0) continue;
            var m = SoruPrefix.Match(t);
            if (m.Success)
            {
                list.Add(new Candidate(i, int.Parse(m.Groups[1].Value), "soru", m.Groups[2].Value.Trim()));
                continue;
            }
            m = NumPrefix.Match(t);
            if (m.Success)
            {
                var punct = m.Groups[2].Value switch { "." => "dot", ")" => "paren", ":" => "colon", _ => "dash" };
                list.Add(new Candidate(i, int.Parse(m.Groups[1].Value), punct, m.Groups[3].Value.Trim()));
            }
        }
        return list;
    }

    private static bool IsOptionPara(Para p) =>
        p.AutoLetter != null || OptionStart.IsMatch(p.Text) || InlineOption.Matches(p.Text).Count >= 2;

    /// <summary>[a, b) aralığında şık satırı var mı?</summary>
    private static bool HasOptions(List<Para> paras, int a, int b)
    {
        for (int i = a; i < b && i < paras.Count; i++)
            if (IsOptionPara(paras[i])) return true;
        // Soru satırının kendisinde şıklar olabilir ("1. ... A) 3 B) 4")
        return a - 1 >= 0 && a - 1 < paras.Count && InlineOption.Matches(paras[a - 1].Text).Count >= 2;
    }

    /// <summary>1,2,3… diye ilerleyen en iyi soru başlangıcı zinciri (paragraf indeksleri + numaralar).</summary>
    private static List<Candidate> FindChain(List<Para> paras, int from, int to)
    {
        var all = Candidates(paras, from, to);
        List<Candidate> best = new();
        double bestScore = -1;
        foreach (var group in all.GroupBy(c => c.Style))
        {
            var c = group.ToList();
            int n = c.Count;
            var len = new int[n];
            var score = new double[n];
            var prev = new int[n];
            for (int i = 0; i < n; i++)
            {
                prev[i] = -1;
                if (c[i].Number == 1) { len[i] = 1; score[i] = 0; }
                else len[i] = 0;
                for (int j = 0; j < i; j++)
                {
                    if (len[j] == 0 || c[j].Number != c[i].Number - 1) continue;
                    // j → i geçişi: arada şık varsa gerçek soru gibi (+1);
                    // arada atlanan, aynı biçimde ve numarası ≤ i olan her aday (başka bir zincirin sorusu) −0,5
                    int skipped = 0;
                    for (int k = j + 1; k < i; k++) if (c[k].Number <= c[i].Number) skipped++;
                    double s = score[j] + (HasOptions(paras, c[j].Para + 1, c[i].Para) ? 1 : 0) - 0.5 * skipped;
                    if (len[j] + 1 > len[i] || (len[j] + 1 == len[i] && s > score[i]))
                    {
                        len[i] = len[j] + 1;
                        score[i] = s;
                        prev[i] = j;
                    }
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (len[i] == 0) continue;
                // Son sorudan sonra da şık varsa +1
                double total = len[i] * 10 + score[i] + (HasOptions(paras, c[i].Para + 1, to) ? 1 : 0);
                if (total > bestScore)
                {
                    bestScore = total;
                    var chain = new List<Candidate>();
                    for (int k = i; k != -1; k = prev[k]) chain.Add(c[k]);
                    chain.Reverse();
                    best = chain;
                }
            }
        }
        return best;
    }

    /// <summary>Kitapçık başlığı yokken numaranın 1'den yeniden başladığı yerlerden böler.</summary>
    private static List<(int From, int To)> SplitByRestart(List<Para> paras)
    {
        var whole = new List<(int, int)> { (0, paras.Count) };
        var main = FindChain(paras, 0, paras.Count);
        if (main.Count < 3) return whole;
        var style = main[0].Style;
        var starts = Candidates(paras, 0, paras.Count).Where(c => c.Style == style && c.Number == 1).Select(c => c.Para).ToList();
        if (starts.Count < 2) return whole;

        var bounds = starts.Skip(1).ToList();
        // Kısa kalan (iç numaralı liste gibi) bölümleri birleştir
        while (true)
        {
            var segs = new List<(int From, int To)>();
            int s0 = 0;
            foreach (var b in bounds) { segs.Add((s0, b)); s0 = b; }
            segs.Add((s0, paras.Count));
            var lens = segs.Select(s => FindChain(paras, s.From, s.To).Count).ToList();
            int max = lens.Max();
            int weak = -1;
            for (int i = 0; i < segs.Count; i++)
                if (lens[i] < Math.Max(3, max * 0.6)) { weak = i; break; }
            if (weak == -1) return segs;
            // zayıf bölüm bir sonrakiyle (ilk bölümse) ya da bir öncekiyle birleştirilir
            bounds.RemoveAt(weak == 0 ? 0 : weak - 1);
            if (bounds.Count == 0) return whole;
        }
    }

    private static List<ParsedQuestion> BuildQuestions(List<Para> paras, List<Candidate> chain, int to)
    {
        var list = new List<ParsedQuestion>();
        for (int k = 0; k < chain.Count; k++)
        {
            var c = chain[k];
            int end = k + 1 < chain.Count ? chain[k + 1].Para : to;
            var lines = new List<(string Text, char? AutoLetter)> { (c.Rest, null) };
            for (int i = c.Para + 1; i < end; i++)
            {
                var p = paras[i];
                if (string.IsNullOrWhiteSpace(p.Text)) continue;
                if (MarkerLetter(p.Text) != null) continue;
                lines.Add((p.Text, p.AutoLetter));
            }

            var stem = new List<string>();
            var options = new List<string>();
            foreach (var (text, auto) in lines)
            {
                if (auto != null) { options.Add(text.Trim()); continue; }
                var parts = SplitOptions(text);
                if (parts != null)
                {
                    // satırın başında şıktan önce kalan metin varsa (ör. "1. Soru? A) x B) y") köke eklenir
                    if (parts.Value.Lead.Length > 0 && options.Count == 0) stem.Add(parts.Value.Lead);
                    options.AddRange(parts.Value.Options);
                }
                else if (options.Count > 0) options[^1] = (options[^1] + " " + text.Trim()).Trim();
                else stem.Add(text.Trim());
            }
            list.Add(new ParsedQuestion(c.Number, string.Join("\n", stem.Where(s => s.Length > 0)).Trim(), options));
        }
        return list;
    }

    /// <summary>Satırda şık(lar) varsa ayırır. "A) x" → [x]; "A) x B) y" → [x, y]; "Soru? A) x B) y" → lead + [x, y].</summary>
    private static (string Lead, List<string> Options)? SplitOptions(string text)
    {
        var m = OptionStart.Match(text);
        var inline = InlineOption.Matches(text);
        if (!m.Success && inline.Count < 2) return null;

        if (inline.Count >= 2)
        {
            // ardışık harfler mi? (A, B, C …) — değilse tek şık kabul et
            var letters = inline.Select(x => char.ToUpperInvariant(x.Groups[1].Value[0])).ToList();
            bool sequential = letters.Select((ch, i) => i == 0 || ch == letters[i - 1] + 1).All(b => b);
            if (sequential)
            {
                var lead = text[..inline[0].Index].Trim();
                var opts = new List<string>();
                for (int i = 0; i < inline.Count; i++)
                {
                    int s = inline[i].Index + inline[i].Length;
                    int e = i + 1 < inline.Count ? inline[i + 1].Index : text.Length;
                    opts.Add(text[s..e].Trim());
                }
                return (lead, opts);
            }
        }
        if (m.Success) return ("", new List<string> { m.Groups[2].Value.Trim() });
        return null;
    }
}
