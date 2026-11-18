using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>[RAPOR] ReportDocument → PDF (QuestPDF, topluluk lisansı). Çubuk grafikler basit dikdörtgenlerle çizilir.</summary>
public static class PdfReportWriter
{
    private const string Accent = "#F97316";
    private const string Bar = "#60A5FA";
    private const string Low = "#DC2626";
    private const string Ink = "#1C1917";
    private const string Muted = "#78716C";
    private const string Line = "#D6D3D1";
    private const string Zebra = "#F5F5F4";

    /// <summary>Türkçe karakterleri (ğ ş ı İ ö ü ç) eksiksiz içeren, gömülü açık lisanslı yazı tipi (DejaVu Sans; Assets/Fonts).</summary>
    public const string FontFamily = "DejaVu Sans";

    private static bool _init;
    private static readonly object Lock = new();

    private static void Init()
    {
        lock (Lock)
        {
            if (_init) return;
            QuestPDF.Settings.License = LicenseType.Community;
            // Yazı tipi dosyaları çıktı klasöründeki Assets/Fonts altındadır (csproj ile kopyalanır; Dockerfile publish ile taşır).
            var dir = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.ttf"))
                {
                    using var s = File.OpenRead(f);
                    QuestPDF.Drawing.FontManager.RegisterFont(s);
                }
            _init = true;
        }
    }

    public static byte[] Write(ReportDocument doc)
    {
        Init();
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "selcuk-logo.png");
        byte[]? logo = File.Exists(logoPath) ? File.ReadAllBytes(logoPath) : null;

        return Document.Create(container => container.Page(page =>
        {
            page.Size(doc.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(t => t.FontFamily(FontFamily).FontSize(9).FontColor(Ink));

            page.Header().PaddingBottom(8).Column(col =>
            {
                col.Item().Row(row =>
                {
                    if (logo != null) row.ConstantItem(46).Height(46).Image(logo).FitArea();
                    row.RelativeItem().PaddingLeft(logo != null ? 10 : 0).Column(c =>
                    {
                        c.Item().Text("Selçuk Üniversitesi").FontSize(9).FontColor(Muted);
                        c.Item().Text(doc.Header.Title).FontSize(16).Bold();
                    });
                });
                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(Accent);
            });

            page.Content().Column(col =>
            {
                col.Spacing(10);
                col.Item().Element(c => HeaderBlock(c, doc.Header));
                foreach (var s in doc.Sections)
                    col.Item().Element(c => Section(c, s));
                if (doc.Footnote != null)
                    col.Item().Text(doc.Footnote).FontSize(8).Italic().FontColor(Muted);
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"{doc.Header.Course} · {doc.Header.Title} · {doc.Header.ReportDate}").FontSize(8).FontColor(Muted);
                row.ConstantItem(90).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(8).FontColor(Muted));
                    t.Span("Sayfa "); t.CurrentPageNumber(); t.Span(" / "); t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void HeaderBlock(IContainer c, ReportHeader h)
    {
        c.Background(Zebra).Padding(8).Grid(g =>
        {
            g.Columns(12);
            g.Spacing(4);
            foreach (var (k, v) in h.Fields)
                g.Item(k is "Ders" or "Öğretim elemanı" ? 6 : 3).Column(col =>
                {
                    col.Item().Text(k).FontSize(7.5f).FontColor(Muted);
                    col.Item().Text(v).SemiBold();
                });
        });
    }

    private static void Section(IContainer c, ReportSection s)
    {
        c.Column(col =>
        {
            col.Spacing(6);
            col.Item().Text(s.Title).FontSize(12).Bold().FontColor(Accent);
            foreach (var b in s.Blocks) col.Item().Element(x => Block(x, b));
        });
    }

    private static void Block(IContainer c, ReportBlock b)
    {
        switch (b)
        {
            case ParagraphBlock p:
                c.Text(p.Text).FontColor(p.Muted ? Muted : Ink).FontSize(p.Muted ? 8.5f : 9.5f).Style(p.Bold ? TextStyle.Default.Bold() : TextStyle.Default);
                break;
            case KeyValueBlock kv:
                c.Column(col =>
                {
                    if (kv.Title != null) col.Item().PaddingBottom(2).Text(kv.Title).Bold();
                    col.Item().Grid(g =>
                    {
                        g.Columns(12);
                        g.Spacing(4);
                        foreach (var (k, v) in kv.Items)
                            g.Item(4).Border(0.5f).BorderColor(Line).Padding(5).Column(x =>
                            {
                                x.Item().Text(k).FontSize(7.5f).FontColor(Muted);
                                x.Item().Text(v).FontSize(11).SemiBold();
                            });
                    });
                });
                break;
            case TableBlock t:
                Table(c, t);
                break;
            case BarChartBlock chart:
                Chart(c, chart);
                break;
        }
    }

    private static void Table(IContainer c, TableBlock t)
    {
        c.Column(col =>
        {
            if (t.Title != null) col.Item().PaddingBottom(3).Text(t.Title).Bold();
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cd =>
                {
                    for (int i = 0; i < t.Columns.Length; i++)
                    {
                        if (t.Weights is { } w && w.Length == t.Columns.Length) { cd.RelativeColumn(Math.Max(1, w[i])); continue; } // [RAPOR2]
                        int len = Math.Max(t.Columns[i].Length * 9 / 10, t.Rows.Count == 0 ? 1 : t.Rows.Max(r => i < r.Length ? Math.Min(r[i].Text.Length, 45) : 0));
                        cd.RelativeColumn(Math.Clamp(len, 3, 45));
                    }
                });
                table.Header(h =>
                {
                    foreach (var (name, i) in t.Columns.Select((n, i) => (n, i)))
                    {
                        var cell = h.Cell().Background(Accent).Padding(3);
                        (t.RightAlign != null && t.RightAlign[i] ? cell.AlignRight() : cell).Text(name).FontColor(Colors.White).FontSize(8).Bold();
                    }
                });
                for (int r = 0; r < t.Rows.Count; r++)
                    for (int i = 0; i < t.Columns.Length; i++)
                    {
                        var text = i < t.Rows[r].Length ? t.Rows[r][i].Text : "";
                        var cell = table.Cell().Background(r % 2 == 1 ? Zebra : Colors.White).BorderBottom(0.3f).BorderColor(Line).Padding(3);
                        (t.RightAlign != null && t.RightAlign[i] ? cell.AlignRight() : cell).Text(text).FontSize(8);
                    }
            });
        });
    }

    private static void Chart(IContainer c, BarChartBlock chart)
    {
        double max = chart.Max > 0 ? chart.Max : Math.Max(1, chart.Bars.Select(b => b.Value).DefaultIfEmpty(1).Max());
        c.Column(col =>
        {
            col.Spacing(2);
            col.Item().Text(chart.Title).Bold();
            if (chart.Note != null) col.Item().Text(chart.Note).FontSize(7.5f).FontColor(Muted);
            foreach (var b in chart.Bars)
            {
                double frac = Math.Clamp(b.Value / max, 0, 1);
                col.Item().Row(row =>
                {
                    row.ConstantItem(70).Text(b.Label).FontSize(8);
                    row.RelativeItem().Height(9).Row(bar =>
                    {
                        var color = b.Low ? Low : Bar;
                        if (frac > 0.001) bar.RelativeItem((float)frac).Background(color);
                        bar.RelativeItem((float)Math.Max(1 - frac, 0.001)).Background(Colors.Grey.Lighten4);
                    });
                    row.ConstantItem(60).AlignRight().Text(b.Display).FontSize(8);
                });
            }
        });
    }
}
