using System.Globalization;
using ClosedXML.Excel;

namespace SinavDegerlendirme.Api.Services;

public record ListStudent(string StudentNo, string FullName);
public record ProjectScoreRow(string StudentNo, string FullName, double Score);

/// <summary>Excel okuma (sınıf listesi, proje notları) ve yazma yardımcıları.</summary>
public static class ExcelService
{
    /// <summary>Sınıf listesi: 1. sütun Öğrenci No, 2. sütun Ad Soyad. Başlık satırı otomatik atlanır.</summary>
    public static List<ListStudent> ReadStudentList(Stream stream)
    {
        var list = new List<ListStudent>();
        foreach (var row in ReadRows(stream))
        {
            var no = CellText(row.Cell(1));
            if (!LooksLikeStudentNo(no)) continue; // başlık veya boş satır
            var name = CellText(row.Cell(2));
            if (list.Any(s => s.StudentNo == no)) continue;
            list.Add(new ListStudent(no, name));
        }
        if (list.Count == 0)
            throw ApiException.BadRequest("Sınıf listesinde öğrenci bulunamadı. 1. sütunda öğrenci numarası, 2. sütunda ad soyad olmalıdır.");
        return list;
    }

    /// <summary>Bileşen notları (proje, ödev, uygulama, kısa sınav): 1. sütun Öğrenci No, 2. sütun Ad Soyad, 3. sütun Not (100 üzerinden).</summary>
    public static List<ProjectScoreRow> ReadProjectScores(Stream stream)
    {
        var list = new List<ProjectScoreRow>();
        foreach (var row in ReadRows(stream))
        {
            var no = CellText(row.Cell(1));
            if (!LooksLikeStudentNo(no)) continue;
            var score = CellNumber(row.Cell(3));
            if (score == null) continue;
            list.Add(new ProjectScoreRow(no, CellText(row.Cell(2)), Math.Clamp(score.Value, 0, 100)));
        }
        if (list.Count == 0)
            throw ApiException.BadRequest("Not dosyasında veri bulunamadı. Sütunlar sırasıyla: Öğrenci No, Ad Soyad, Not (100 üzerinden).");
        return list;
    }

    private static IEnumerable<IXLRow> ReadRows(Stream stream)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(stream); }
        catch (Exception) { throw ApiException.BadRequest("Excel dosyası okunamadı. Lütfen .xlsx biçiminde bir dosya yükleyin."); }
        // Not: satırlar çalışma kitabına bağlı olduğundan burada dispose edilmez (GC toplar).
        var ws = wb.Worksheets.First();
        return ws.RowsUsed().ToList();
    }

    public static string CellText(IXLCell cell)
    {
        var v = cell.Value;
        if (v.IsNumber)
        {
            var n = v.GetNumber();
            return Math.Abs(n - Math.Round(n)) < 1e-9
                ? ((long)Math.Round(n)).ToString(CultureInfo.InvariantCulture)
                : n.ToString(CultureInfo.InvariantCulture);
        }
        return cell.GetString().Trim();
    }

    public static double? CellNumber(IXLCell cell)
    {
        var v = cell.Value;
        if (v.IsNumber) return v.GetNumber();
        var s = cell.GetString().Trim();
        if (double.TryParse(s, NumberStyles.Float, new CultureInfo("tr-TR"), out var d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        return null;
    }

    private static bool LooksLikeStudentNo(string s) => s.Length > 0 && s.All(char.IsDigit);

    // ------------------------------------------------------------------ Yazma

    /// <summary>Basit tablo sayfası: başlık satırı kalın, sütunlar otomatik genişlik.</summary>
    public static IXLWorksheet AddTable(XLWorkbook wb, string sheetName, IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        var ws = wb.Worksheets.Add(sheetName);
        for (int c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F9C71C");
        }
        int r = 2;
        foreach (var row in rows)
        {
            for (int c = 0; c < row.Length; c++)
                SetCell(ws.Cell(r, c + 1), row[c]);
            r++;
        }
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(1);
        return ws;
    }

    public static void SetCell(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: break;
            case string s: cell.Value = s; break;
            case int i: cell.Value = (double)i; break;
            case double d: cell.Value = d; break;
            default: cell.Value = value.ToString(); break;
        }
    }

    public static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
