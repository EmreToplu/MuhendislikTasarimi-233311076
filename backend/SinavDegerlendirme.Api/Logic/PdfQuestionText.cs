using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// PDF soru dosyasının metnini satır satır okur (yapay zekâya gönderilmeden). Sayfa iki sütunluysa önce sol, sonra sağ sütun.
/// Satırlar <see cref="DocxQuestionParser.ParseLines"/> ile sorulara bölünür. Resim olarak eklenmiş sorular okunamaz.
/// </summary>
public static class PdfQuestionText
{
    public static List<string> ReadLines(byte[] pdf)
    {
        var lines = new List<string>();
        try
        {
            using var doc = PdfDocument.Open(pdf);
            foreach (var page in doc.GetPages())
            {
                var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
                if (words.Count == 0) continue;
                var mid = page.Width / 2;
                var left = words.Count(w => w.BoundingBox.Right < mid);
                var right = words.Count(w => w.BoundingBox.Left > mid);
                var crossing = words.Count(w => w.BoundingBox.Left < mid && w.BoundingBox.Right > mid);
                var twoColumns = left > words.Count * 0.3 && right > words.Count * 0.3 && crossing < words.Count * 0.03;
                if (twoColumns)
                {
                    lines.AddRange(ToLines(words.Where(w => w.BoundingBox.Left < mid && !(w.BoundingBox.Right > mid && w.BoundingBox.Left > mid - 2))));
                    lines.AddRange(ToLines(words.Where(w => w.BoundingBox.Left >= mid)));
                }
                else lines.AddRange(ToLines(words));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new DocxParseException("PDF dosyası okunamadı (bozuk ya da parola korumalı olabilir).");
        }
        return lines;
    }

    /// <summary>Kelimeleri satırlara toplar: taban çizgisi 3 birimden yakın olanlar aynı satır; yukarıdan aşağı, soldan sağa.</summary>
    private static IEnumerable<string> ToLines(IEnumerable<Word> words)
    {
        var rows = new List<(double Y, List<Word> Words)>();
        foreach (var w in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var y = w.BoundingBox.Bottom;
            var row = rows.FirstOrDefault(r => Math.Abs(r.Y - y) < 3);
            if (row.Words == null) rows.Add((y, new List<Word> { w }));
            else row.Words.Add(w);
        }
        foreach (var r in rows.OrderByDescending(r => r.Y))
            yield return string.Join(" ", r.Words.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)).Trim();
    }
}
