using ClosedXML.Excel;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>
/// [RAPOR] ReportDocument → Excel: yeni rapor türleri için basit tablo çıktısı (tek sayfa).
/// Sınav raporunun grafikli "Analiz/Liste" Excel'i ExcelReportService'te (EPPlus) aynen durur.
/// </summary>
public static class ExcelTableReportWriter
{
    public static byte[] Write(ReportDocument doc)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Rapor");
        int r = 1;
        ws.Cell(r, 1).Value = doc.Header.Title;
        ws.Cell(r, 1).Style.Font.Bold = true;
        ws.Cell(r, 1).Style.Font.FontSize = 14;
        r++;
        foreach (var (k, v) in doc.Header.Fields)
        {
            ws.Cell(r, 1).Value = k; ws.Cell(r, 1).Style.Font.Bold = true;
            ws.Cell(r, 2).Value = v;
            r++;
        }
        r++;

        foreach (var s in doc.Sections)
        {
            ws.Cell(r, 1).Value = s.Title;
            ws.Cell(r, 1).Style.Font.Bold = true; ws.Cell(r, 1).Style.Font.FontSize = 12;
            ws.Cell(r, 1).Style.Font.FontColor = XLColor.FromHtml("#EA580C");
            r++;
            foreach (var b in s.Blocks)
            {
                switch (b)
                {
                    case ParagraphBlock p:
                        ws.Cell(r++, 1).Value = p.Text;
                        break;
                    case KeyValueBlock kv:
                        if (kv.Title != null) { ws.Cell(r, 1).Value = kv.Title; ws.Cell(r, 1).Style.Font.Bold = true; r++; }
                        foreach (var (k, v) in kv.Items) { ws.Cell(r, 1).Value = k; ws.Cell(r, 2).Value = v; r++; }
                        break;
                    case TableBlock t:
                        if (t.Title != null) { ws.Cell(r, 1).Value = t.Title; ws.Cell(r, 1).Style.Font.Bold = true; r++; }
                        if (t.ExcelOnly && t.Rows.Count == 0) break;
                        r = Table(ws, r, t.Columns, t.Rows);
                        break;
                    case BarChartBlock c:
                        ws.Cell(r, 1).Value = c.Title; ws.Cell(r, 1).Style.Font.Bold = true; r++;
                        r = Table(ws, r, new[] { "Aralık", "Değer" }, c.Bars.Select(x => new[] { new Cell(x.Label), new Cell(x.Display, x.Value) }).ToList());
                        break;
                }
                r++;
            }
        }
        if (doc.Footnote != null) ws.Cell(r++, 1).Value = doc.Footnote;
        if (doc.Signature != null)
        {
            r++;
            ws.Cell(r, 1).Value = "Hazırlayan"; ws.Cell(r, 1).Style.Font.Bold = true; r++;
            foreach (var n in doc.Signature.Names) { ws.Cell(r, 1).Value = n; ws.Cell(r, 2).Value = "Tarih: " + doc.Signature.Date; ws.Cell(r, 3).Value = "İmza:"; r++; }
        }

        ws.Columns().AdjustToContents(1, Math.Min(r, 200));
        foreach (var col in ws.ColumnsUsed()) if (col.Width > 60) col.Width = 60;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static int Table(IXLWorksheet ws, int r, string[] columns, List<Cell[]> rows)
    {
        for (int i = 0; i < columns.Length; i++)
        {
            var c = ws.Cell(r, i + 1);
            c.Value = columns[i];
            c.Style.Font.Bold = true; c.Style.Font.FontColor = XLColor.White; c.Style.Fill.BackgroundColor = XLColor.FromHtml("#F97316");
        }
        r++;
        foreach (var row in rows)
        {
            for (int i = 0; i < columns.Length && i < row.Length; i++)
            {
                if (row[i].Value is { } v) ws.Cell(r, i + 1).Value = v;
                else ws.Cell(r, i + 1).Value = row[i].Text;
                if (row[i].Value != null) ws.Cell(r, i + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                var fill = row[i].Tone switch
                {
                    CellTone.Low => "#FDE2E2", CellTone.Ok => "#DCFCE7", CellTone.Warn => "#FEF3C7", CellTone.Strong => "#FFEDD5", _ => null,
                };
                if (fill != null) ws.Cell(r, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml(fill);
            }
            r++;
        }
        return r;
    }
}
