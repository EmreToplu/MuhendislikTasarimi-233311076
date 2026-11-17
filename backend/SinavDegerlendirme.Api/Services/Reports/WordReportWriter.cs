using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>[RAPOR] ReportDocument → Word (.docx, DocumentFormat.OpenXml). Çubuk grafikler tablo + metin çubuk olarak yazılır.</summary>
public static class WordReportWriter
{
    private const string Accent = "F97316";
    private const string Zebra = "F5F5F4";
    private const string LineColor = "D6D3D1";
    private const string MutedColor = "78716C";

    public static byte[] Write(ReportDocument doc)
    {
        using var ms = new MemoryStream();
        using (var wd = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = wd.AddMainDocumentPart();
            main.Document = new Document();
            var body = main.Document.AppendChild(new Body());

            body.Append(Para(doc.Header.Title, size: 32, bold: true));
            body.Append(Para("Selçuk Üniversitesi", size: 18, color: MutedColor));
            body.Append(HeaderTable(doc.Header));

            foreach (var s in doc.Sections)
            {
                body.Append(Para(s.Title, size: 26, bold: true, color: Accent, before: 240, after: 80));
                foreach (var b in s.Blocks)
                    foreach (var el in Block(b)) body.Append(el);
            }
            if (doc.Footnote != null) body.Append(Para(doc.Footnote, size: 16, italic: true, color: MutedColor, before: 200));

            var w = doc.Landscape ? 16838u : 11906u;
            var h = doc.Landscape ? 11906u : 16838u;
            body.Append(new SectionProperties(
                new PageSize { Width = w, Height = h, Orient = doc.Landscape ? PageOrientationValues.Landscape : PageOrientationValues.Portrait },
                new PageMargin { Top = 720, Bottom = 720, Left = 720, Right = 720, Header = 360, Footer = 360 }));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static Paragraph Para(string text, int size = 20, bool bold = false, bool italic = false, string? color = null,
        int before = 0, int after = 60, JustificationValues? align = null)
    {
        var rp = new RunProperties(new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" }, new FontSize { Val = size.ToString() });
        if (bold) rp.Append(new Bold());
        if (italic) rp.Append(new Italic());
        if (color != null) rp.Append(new Color { Val = color });
        var pp = new ParagraphProperties(new SpacingBetweenLines { Before = before.ToString(), After = after.ToString() });
        if (align != null) pp.Append(new Justification { Val = align });
        return new Paragraph(pp, new Run(rp, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static IEnumerable<OpenXmlElement> Block(ReportBlock b)
    {
        switch (b)
        {
            case ParagraphBlock p:
                yield return Para(p.Text, size: p.Muted ? 18 : 20, bold: p.Bold, color: p.Muted ? MutedColor : null);
                break;
            case KeyValueBlock kv:
                if (kv.Title != null) yield return Para(kv.Title, bold: true, before: 80);
                yield return Grid(null, new[] { "Gösterge", "Değer" }, kv.Items.Select(i => new[] { i.Key, i.Value }).ToList(), new[] { false, true });
                break;
            case TableBlock t:
                if (t.Title != null) yield return Para(t.Title, bold: true, before: 80);
                yield return Grid(null, t.Columns, t.Rows.Select(r => r.Select(c => c.Text).ToArray()).ToList(), t.RightAlign);
                break;
            case BarChartBlock c:
                yield return Para(c.Title, bold: true, before: 80);
                if (c.Note != null) yield return Para(c.Note, size: 16, color: MutedColor);
                double max = c.Max > 0 ? c.Max : Math.Max(1, c.Bars.Select(x => x.Value).DefaultIfEmpty(1).Max());
                // Metin çubuk: değer oranında dolu blok karakteri
                yield return Grid(null, new[] { "Aralık", "Dağılım", "Değer" },
                    c.Bars.Select(x => new[] { x.Label, new string('█', (int)Math.Round(Math.Clamp(x.Value / max, 0, 1) * 30)), x.Display }).ToList(),
                    new[] { false, false, true });
                break;
        }
    }

    private static Table HeaderTable(ReportHeader h)
    {
        var fields = h.Fields.ToList();
        var table = NewTable();
        for (int i = 0; i < fields.Count; i += 2)
        {
            var row = new TableRow();
            for (int j = i; j < i + 2; j++)
            {
                if (j < fields.Count)
                {
                    row.Append(Cell(fields[j].Key, bold: true, fill: Zebra, width: 1800));
                    row.Append(Cell(fields[j].Value, width: 3000));
                }
                else { row.Append(Cell("", width: 1800)); row.Append(Cell("", width: 3000)); }
            }
            table.Append(row);
        }
        return table;
    }

    private static Table Grid(string? _, string[] columns, List<string[]> rows, bool[]? right)
    {
        var table = NewTable();
        var head = new TableRow(new TableRowProperties(new TableHeader()));
        for (int i = 0; i < columns.Length; i++)
            head.Append(Cell(columns[i], bold: true, fill: Accent, color: "FFFFFF", right: right != null && right[i]));
        table.Append(head);
        for (int r = 0; r < rows.Count; r++)
        {
            var row = new TableRow(new TableRowProperties(new CantSplit()));
            for (int i = 0; i < columns.Length; i++)
                row.Append(Cell(i < rows[r].Length ? rows[r][i] : "", fill: r % 2 == 1 ? Zebra : null, right: right != null && right[i]));
            table.Append(row);
        }
        return table;
    }

    private static Table NewTable()
    {
        var table = new Table();
        var border = (BorderValues v) => v;
        table.Append(new TableProperties(
            new TableWidth { Type = TableWidthUnitValues.Pct, Width = "5000" },
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = LineColor },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = LineColor },
                new LeftBorder { Val = BorderValues.Single, Size = 4, Color = LineColor },
                new RightBorder { Val = BorderValues.Single, Size = 4, Color = LineColor },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = LineColor },
                new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = LineColor })));
        return table;
    }

    private static TableCell Cell(string text, bool bold = false, string? fill = null, string? color = null, bool right = false, int? width = null)
    {
        var rp = new RunProperties(new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" }, new FontSize { Val = "18" });
        if (bold) rp.Append(new Bold());
        if (color != null) rp.Append(new Color { Val = color });
        var pp = new ParagraphProperties(new SpacingBetweenLines { Before = "20", After = "20" });
        if (right) pp.Append(new Justification { Val = JustificationValues.Right });
        var tcp = new TableCellProperties();
        if (width != null) tcp.Append(new TableCellWidth { Type = TableWidthUnitValues.Dxa, Width = width.Value.ToString() });
        if (fill != null) tcp.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = fill, Color = "auto" });
        return new TableCell(tcp, new Paragraph(pp, new Run(rp, new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
    }
}
