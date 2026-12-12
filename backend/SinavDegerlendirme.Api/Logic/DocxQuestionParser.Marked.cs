using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YZ] Biçim işaretli belge metni: cevap anahtarını soru kitapçığından ayrıştırmak için (doğru şık kalın, altı çizili,
/// vurgulu, renkli yazılmış ya da işaretlenmiş olabilir). Metin etiketlerle sarılır; yapay zekâ biçimi bu etiketlerden görür.
/// </summary>
public static partial class DocxQuestionParser
{
    public const string TagBold = "KALIN", TagUnderline = "ALTI_ÇİZİLİ", TagHighlight = "VURGU", TagColor = "RENK", TagBorder = "ÇERÇEVE";

    /// <summary>Koşunun (w:r) etkin biçimi. null: bu katmanda belirtilmemiş.</summary>
    private sealed record Fmt(bool? Bold = null, bool? Underline = null, bool? Shade = null, string? Color = null, bool? Border = null)
    {
        public static readonly Fmt Empty = new();
        /// <summary>Üstteki katman (daha özel) alttakinin üzerine yazar.</summary>
        public Fmt Over(Fmt? baseFmt) => baseFmt == null ? this : new(
            Bold ?? baseFmt.Bold, Underline ?? baseFmt.Underline, Shade ?? baseFmt.Shade, Color ?? baseFmt.Color, Border ?? baseFmt.Border);
        public (bool B, bool U, bool S, string? C, bool R) Key =>
            (Bold == true, Underline == true, Shade == true, Color is null or "auto" ? null : Color, Border == true);
    }

    private sealed record Seg(string Text, (bool B, bool U, bool S, string? C, bool R) Key);

    /// <summary>styles.xml: stil kimliği → (temel stil, koşu biçimi, paragraf zemini).</summary>
    private sealed class StyleSheet
    {
        private readonly Dictionary<string, (string? BasedOn, Fmt Run, bool? ParaShade)> _styles = new();
        public Fmt Defaults = Fmt.Empty;
        public string? DefaultPara;

        public StyleSheet(XDocument styles)
        {
            var root = styles.Root;
            if (root == null) return;
            var dd = root.Element(W + "docDefaults")?.Element(W + "rPrDefault")?.Element(W + "rPr");
            Defaults = ReadRPr(dd);
            foreach (var s in root.Elements(W + "style"))
            {
                var id = s.Attribute(W + "styleId")?.Value;
                if (id == null) continue;
                if (s.Attribute(W + "type")?.Value == "paragraph" && OnOff(s.Attribute(W + "default")?.Value)) DefaultPara = id;
                _styles[id] = (s.Element(W + "basedOn")?.Attribute(W + "val")?.Value, ReadRPr(s.Element(W + "rPr")),
                    s.Element(W + "pPr")?.Element(W + "shd") is { } shd ? IsShaded(shd) : null);
            }
        }

        public Fmt Run(string? styleId)
        {
            Fmt acc = Fmt.Empty;
            for (int depth = 0; styleId != null && depth < 20 && _styles.TryGetValue(styleId, out var s); depth++)
            {
                acc = acc.Over(s.Run);
                styleId = s.BasedOn;
            }
            return acc;
        }

        public bool ParaShade(string? styleId)
        {
            for (int depth = 0; styleId != null && depth < 20 && _styles.TryGetValue(styleId, out var s); depth++)
            {
                if (s.ParaShade is { } v) return v;
                styleId = s.BasedOn;
            }
            return false;
        }
    }

    private static bool OnOff(string? val) => val == null || !(val is "0" or "false" or "off" or "none");

    private static bool IsWhiteOrAuto(string? hex) =>
        string.IsNullOrEmpty(hex) || hex.Equals("auto", StringComparison.OrdinalIgnoreCase) || hex.Equals("FFFFFF", StringComparison.OrdinalIgnoreCase);

    private static bool IsShaded(XElement shd)
    {
        var fill = shd.Attribute(W + "fill")?.Value;
        if (!IsWhiteOrAuto(fill)) return true;
        var val = shd.Attribute(W + "val")?.Value ?? "clear";
        return val is not ("clear" or "nil") && !IsWhiteOrAuto(shd.Attribute(W + "color")?.Value);
    }

    /// <summary>Yazı rengi: siyah/otomatik ya da siyaha çok yakın koyu gri → "auto"; aksi hâlde "#RRGGBB".</summary>
    private static string? NormColor(string? val)
    {
        if (val == null) return null;
        if (val.Equals("auto", StringComparison.OrdinalIgnoreCase)) return "auto";
        if (!Regex.IsMatch(val, "^[0-9A-Fa-f]{6}$")) return null;
        int r = Convert.ToInt32(val[..2], 16), g = Convert.ToInt32(val[2..4], 16), b = Convert.ToInt32(val[4..], 16);
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max <= 0x40 || (max <= 0x60 && max - min <= 0x18)) return "auto";
        return "#" + val.ToUpperInvariant();
    }

    private static Fmt ReadRPr(XElement? rPr)
    {
        if (rPr == null) return Fmt.Empty;
        bool? bold = rPr.Element(W + "b") is { } b ? OnOff(b.Attribute(W + "val")?.Value) : null;
        bool? under = rPr.Element(W + "u") is { } u ? OnOff(u.Attribute(W + "val")?.Value) : null;
        bool? shade = null;
        if (rPr.Element(W + "highlight") is { } hl) shade = OnOff(hl.Attribute(W + "val")?.Value);
        if (rPr.Element(W + "shd") is { } shd && IsShaded(shd)) shade = true;
        var color = NormColor(rPr.Element(W + "color")?.Attribute(W + "val")?.Value);
        bool? border = rPr.Element(W + "bdr") is { } bdr ? OnOff(bdr.Attribute(W + "val")?.Value) : null;
        return new Fmt(bold, under, shade, color, border);
    }

    // Sembol yazı tiplerindeki işaret karakterleri (Wingdings ü = ✓ …)
    private static readonly Dictionary<char, string> Wingdings = new()
    {
        ['ü'] = "✓", ['û'] = "✗", ['þ'] = "☑", ['ý'] = "☒", ['l'] = "●", ['n'] = "■", ['¨'] = "☐", ['o'] = "☐", ['J'] = "☺",
    };
    private static readonly Dictionary<char, string> Wingdings2 = new()
    {
        ['P'] = "✓", ['O'] = "✗", ['R'] = "☑", ['T'] = "☒", ['Q'] = "☒", ['£'] = "☐",
    };

    private static string SymbolText(string font, string text)
    {
        var f = font.ToLowerInvariant();
        var map = f.Contains("wingdings 2") ? Wingdings2 : f.Contains("wingdings") ? Wingdings : null;
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            var c = (char)(ch >= 0xF000 ? ch - 0xF000 : ch);
            sb.Append(map != null && map.TryGetValue(c, out var m) ? m : "[İŞARET]");
        }
        return sb.ToString();
    }

    private sealed class MarkedWriter
    {
        private readonly StyleSheet _styles;
        private readonly Numbering _numbering;
        public MarkedWriter(StyleSheet styles, Numbering numbering) { _styles = styles; _numbering = numbering; }

        /// <summary>Gövde düzeyi: paragraf, tablo; diğer kapsayıcılara (sdt, customXml) inilir.</summary>
        public void Block(XElement container, List<string> lines, bool cellShade)
        {
            foreach (var c in container.Elements())
            {
                if (c.Name == W + "p") { var t = Paragraph(c, cellShade); if (t.Length > 0) lines.Add(t); }
                else if (c.Name == W + "tbl") Table(c, lines);
                else if (c.Name == W + "sectPr" || c.Name == W + "tblPr" || c.Name == W + "tblGrid") continue;
                else Block(c, lines, cellShade);
            }
        }

        private void Table(XElement tbl, List<string> lines)
        {
            lines.Add("[TABLO]");
            foreach (var tr in tbl.Elements(W + "tr"))
            {
                var cells = new List<string>();
                foreach (var tc in tr.Elements(W + "tc"))
                {
                    var shade = tc.Element(W + "tcPr")?.Element(W + "shd") is { } shd && IsShaded(shd);
                    var inner = new List<string>();
                    Block(tc, inner, shade);
                    cells.Add(string.Join(" / ", inner).Replace("\n", " / "));
                }
                lines.Add("| " + string.Join(" | ", cells) + " |");
            }
            lines.Add("[/TABLO]");
        }

        private string Paragraph(XElement p, bool cellShade)
        {
            var pPr = p.Element(W + "pPr");
            var pStyle = pPr?.Element(W + "pStyle")?.Attribute(W + "val")?.Value ?? _styles.DefaultPara;
            var paraShade = cellShade || (pPr?.Element(W + "shd") is { } shd ? IsShaded(shd) : _styles.ParaShade(pStyle));
            var paraFmt = _styles.Run(pStyle).Over(_styles.Defaults);
            var (_, num, letter) = _numbering.Next(p);
            var segs = new List<Seg>();
            Inline(p, segs, paraFmt, paraShade);
            var body = Render(segs).Replace(' ', ' ').Trim();
            if (body.Length == 0) return "";
            var prefix = num != null ? $"{num}. " : letter != null ? $"{letter}) " : "";
            return prefix + body;
        }

        private static readonly (bool, bool, bool, string?, bool) Plain = (false, false, false, null, false);

        private void Inline(XElement e, List<Seg> segs, Fmt paraFmt, bool paraShade)
        {
            foreach (var c in e.Elements())
            {
                var n = c.Name;
                if (n == W + "r") Run(c, segs, paraFmt, paraShade);
                else if (n == W + "pPr" || n == W + "rPr" || n == W + "del" || n == W + "moveFrom") continue;
                else if (n == M + "oMath")
                    segs.Add(new Seg("[DENKLEM: " + string.Concat(c.Descendants(M + "t").Select(t => t.Value)) + "]", Plain));
                else if (n == Mc + "AlternateContent")
                {
                    var choice = c.Element(Mc + "Choice") ?? c.Element(Mc + "Fallback");
                    if (choice != null) Inline(choice, segs, paraFmt, paraShade);
                }
                else Inline(c, segs, paraFmt, paraShade);
            }
        }

        private void Run(XElement r, List<Seg> segs, Fmt paraFmt, bool paraShade)
        {
            var rPr = r.Element(W + "rPr");
            var fmt = ReadRPr(rPr).Over(_styles.Run(rPr?.Element(W + "rStyle")?.Attribute(W + "val")?.Value)).Over(paraFmt);
            if (paraShade) fmt = fmt with { Shade = true };
            var key = fmt.Key;
            var fonts = rPr?.Element(W + "rFonts");
            var font = fonts?.Attribute(W + "ascii")?.Value ?? fonts?.Attribute(W + "hAnsi")?.Value ?? "";
            var symbolFont = font.Contains("wingdings", StringComparison.OrdinalIgnoreCase) || font.Contains("symbol", StringComparison.OrdinalIgnoreCase)
                || font.Contains("webdings", StringComparison.OrdinalIgnoreCase);
            foreach (var c in r.Elements())
            {
                var n = c.Name;
                if (n == W + "t") segs.Add(new Seg(symbolFont ? SymbolText(font, c.Value) : c.Value, key));
                else if (n == W + "sym")
                {
                    var ch = c.Attribute(W + "char")?.Value;
                    var symFont = c.Attribute(W + "font")?.Value ?? "";
                    segs.Add(new Seg(ch != null && int.TryParse(ch, System.Globalization.NumberStyles.HexNumber, null, out var code)
                        ? SymbolText(symFont, ((char)code).ToString()) : "[İŞARET]", key));
                }
                else if (n == W + "tab") segs.Add(new Seg(" ", key));
                else if (n == W + "br" || n == W + "cr") segs.Add(new Seg("\n", Plain));
                else if (n == W + "drawing" || n == W + "pict" || n == W + "object") segs.Add(new Seg(Drawing(c), Plain));
                else if (n == Mc + "AlternateContent")
                {
                    var choice = c.Element(Mc + "Choice") ?? c.Element(Mc + "Fallback");
                    if (choice != null) segs.Add(new Seg(choice.Elements().Select(Drawing).FirstOrDefault() ?? "", Plain));
                }
            }
        }

        /// <summary>Resim → [GÖRSEL]; metin kutusu → içindeki metin (biçimiyle).</summary>
        private string Drawing(XElement d)
        {
            var box = d.Descendants(W + "txbxContent").FirstOrDefault();
            if (box == null) return "[GÖRSEL]";
            var inner = new List<string>();
            Block(box, inner, false);
            return inner.Count == 0 ? "[GÖRSEL]" : "[KUTU] " + string.Join(" / ", inner) + " [/KUTU]";
        }

        /// <summary>Aynı biçimli komşu parçaları birleştirir ve etiketlerle sarar. Boşluklar biçimi bölmez.</summary>
        private static string Render(List<Seg> segs)
        {
            // Yalnızca boşluk olan parça: iki yanı aynı biçimdeyse o biçimi alır, değilse düz sayılır
            var fixedSegs = new List<Seg>();
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                if (s.Text.Length > 0 && string.IsNullOrWhiteSpace(s.Text) && s.Text != "\n")
                {
                    var prev = fixedSegs.LastOrDefault(x => !string.IsNullOrWhiteSpace(x.Text));
                    var next = segs.Skip(i + 1).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Text));
                    s = s with { Key = prev != null && next != null && prev.Key == next.Key ? prev.Key : Plain };
                }
                if (fixedSegs.Count > 0 && fixedSegs[^1].Key == s.Key) fixedSegs[^1] = fixedSegs[^1] with { Text = fixedSegs[^1].Text + s.Text };
                else fixedSegs.Add(s);
            }
            var sb = new StringBuilder();
            foreach (var s in fixedSegs)
            {
                var k = s.Key;
                if (k == Plain || string.IsNullOrWhiteSpace(s.Text)) { sb.Append(s.Text); continue; }
                // baştaki/sondaki boşluklar etiketin dışında kalır
                var core = s.Text.Trim();
                var lead = s.Text[..(s.Text.Length - s.Text.TrimStart().Length)];
                var trail = s.Text[s.Text.TrimEnd().Length..];
                var open = new StringBuilder();
                var close = new List<string>();
                if (k.C != null) { open.Append($"[{TagColor}:{k.C}]"); close.Insert(0, $"[/{TagColor}]"); }
                if (k.S) { open.Append($"[{TagHighlight}]"); close.Insert(0, $"[/{TagHighlight}]"); }
                if (k.R) { open.Append($"[{TagBorder}]"); close.Insert(0, $"[/{TagBorder}]"); }
                if (k.U) { open.Append($"[{TagUnderline}]"); close.Insert(0, $"[/{TagUnderline}]"); }
                if (k.B) { open.Append($"[{TagBold}]"); close.Insert(0, $"[/{TagBold}]"); }
                sb.Append(lead).Append(open).Append(core).Append(string.Concat(close)).Append(trail);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// [YZ] Belge metni, biçim etiketleriyle: [KALIN]…[/KALIN], [ALTI_ÇİZİLİ]…[/ALTI_ÇİZİLİ], [VURGU]…[/VURGU] (fosforlu/zemin rengi,
    /// paragraf ve hücre zemini dahil), [RENK:#C00000]…[/RENK] (siyah dışı yazı rengi), [ÇERÇEVE]…[/ÇERÇEVE].
    /// Doğrudan biçim ve stilden gelen biçim (styles.xml) okunur. Tablolar [TABLO] … [/TABLO] arasında "| hücre | hücre |" satırlarıyla,
    /// Word otomatik numaraları ve şık harfleri önek olarak yazılır. Cevap anahtarını kitapçıktan ayrıştırmak için.
    /// </summary>
    public static string ExtractMarkedText(byte[] docx)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read); }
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
            var styles = Load("word/styles.xml");
            var writer = new MarkedWriter(new StyleSheet(styles), new Numbering(Load("word/numbering.xml"), styles));
            var body = Load("word/document.xml").Root?.Element(W + "body");
            if (body == null) return "";
            var lines = new List<string>();
            writer.Block(body, lines, false);
            return string.Join("\n", lines);
        }
    }

    // ------------------------------------------------------------------ cevap işareti var mı?
    /// <summary>Şık yanına konmuş işaret karakterleri (✓, ✔, ☑, ✗, ✘, ☒, ●, ■, ★, daire içinde harf, (*), (X)).</summary>
    public static readonly Regex MarkChars = new(@"[✓✔☑✗✘☒●■◉★☛☞➔➜Ⓐ-Ⓗⓐ-ⓗ]|\[İŞARET\]|\(\s*\*\s*\)|\(\s*[xX]\s*\)|\[\s*[xX]\s*\]", RegexOptions.CultureInvariant);
    /// <summary>"1-A 2-C", "1.B", "3) D" gibi cevap ızgarası parçası (şık satırı "1. A) …" sayılmaz).</summary>
    public static readonly Regex KeyGridItem = new(@"(?<![\w.])\d{1,3}\s*[-–.):]\s*[A-H](?![\w).])", RegexOptions.CultureInvariant);
    private static readonly Regex AnswerWord = new(@"CEVAP|YANIT|ANAHTAR", RegexOptions.CultureInvariant);

    /// <summary>
    /// [YZ] Biçim işaretli metinde doğru cevabı belirtebilecek herhangi bir iz var mı (biçim, işaret karakteri, "cevap"/"anahtar"
    /// sözcüğü, cevap ızgarası)? Yoksa yapay zekâya gidilmez: cevap uydurmasının önüne geçilir.
    /// </summary>
    public static bool HasAnswerHints(string marked)
    {
        if (string.IsNullOrWhiteSpace(marked)) return false;
        if (marked.Contains($"[{TagBold}]") || marked.Contains($"[{TagUnderline}]") || marked.Contains($"[{TagHighlight}]")
            || marked.Contains($"[{TagColor}:") || marked.Contains($"[{TagBorder}]")) return true;
        if (MarkChars.IsMatch(marked)) return true;
        if (AnswerWord.IsMatch(Fold(marked))) return true;
        return KeyGridItem.Matches(marked).Count >= 3;
    }
}
