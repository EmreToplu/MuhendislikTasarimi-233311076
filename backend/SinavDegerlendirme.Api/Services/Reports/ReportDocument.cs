namespace SinavDegerlendirme.Api.Services.Reports;

// [RAPOR] Rapor modeli: tüm rapor türleri (sınav, öğrenci performansı, çıktı, iyileştirme; ileride bölüm/fakülte,
// dönem karşılaştırma) önce bu modele dönüştürülür; PDF/Word/Excel yazıcıları yalnızca bu modeli okur.
// Metinler biçimlendirilmiş (string) olarak gelir; biçimlendirme tek yerde, Logic/ReportFormat.cs içindedir.

/// <summary>Üst bilgi: akademik yıl, dönem, bölüm, ders, öğretim elemanı, sınav türü, rapor tarihi.</summary>
public record ReportHeader(string Title, string AcademicYear, string Semester, string Department, string Course,
    string Instructor, string ExamType, string ReportDate, List<(string Key, string Value)>? CustomFields = null) // [RAPOR2] bölüm/fakülte raporunda özel üst bilgi
{
    public IEnumerable<(string Key, string Value)> Fields => CustomFields ?? new List<(string Key, string Value)>
    {
        ("Akademik yıl", AcademicYear), ("Dönem", Semester), ("Bölüm", Department), ("Ders", Course),
        ("Öğretim elemanı", Instructor), ("Sınav türü", ExamType), ("Rapor tarihi", ReportDate),
    };
}

/// <summary>Tablo hücresi. Value doluysa Excel'de sayı olarak yazılır (görünen metin Text'tir).</summary>
public record Cell(string Text, double? Value = null)
{
    public static implicit operator Cell(string text) => new(text);
}

public record BarItem(string Label, double Value, string Display, bool Low = false);

public abstract record ReportBlock;
public record ParagraphBlock(string Text, bool Muted = false, bool Bold = false) : ReportBlock;
public record KeyValueBlock(string? Title, List<(string Key, string Value)> Items) : ReportBlock;
/// <summary>Tablo. RightAlign: sayısal sütunlar (verilmezse tümü sola dayalı).</summary>
public record TableBlock(string? Title, string[] Columns, List<Cell[]> Rows, bool[]? RightAlign = null, int[]? Weights = null) : ReportBlock; // [RAPOR2] Weights: PDF sütun genişliği (göreli); verilmezse metin uzunluğundan
/// <summary>Çubuk grafik verisi: PDF'te çizilir, Word'de tablo + metin çubuk, Excel'de tablo.</summary>
public record BarChartBlock(string Title, List<BarItem> Bars, double Max, string? Note = null) : ReportBlock;

public record ReportSection(string Title, List<ReportBlock> Blocks);

public class ReportDocument
{
    public ReportHeader Header { get; init; } = null!;
    public List<ReportSection> Sections { get; } = new();
    /// <summary>Geniş tablolar için yatay A4.</summary>
    public bool Landscape { get; init; }
    /// <summary>Dosya adı (uzantısız, ASCII).</summary>
    public string FileName { get; init; } = "Rapor";
    /// <summary>Raporun altına yazılan not (ör. kimliklerin gizlendiği).</summary>
    public string? Footnote { get; init; }

    public ReportSection Add(string title, params ReportBlock[] blocks)
    {
        var s = new ReportSection(title, blocks.ToList());
        Sections.Add(s);
        return s;
    }

    /// <summary>Tüm metinler (testler ve arama için).</summary>
    public IEnumerable<string> AllText()
    {
        yield return Header.Title;
        foreach (var (k, v) in Header.Fields) { yield return k; yield return v; }
        foreach (var s in Sections)
        {
            yield return s.Title;
            foreach (var b in s.Blocks)
                switch (b)
                {
                    case ParagraphBlock p: yield return p.Text; break;
                    case KeyValueBlock kv:
                        if (kv.Title != null) yield return kv.Title;
                        foreach (var (k, v) in kv.Items) { yield return k; yield return v; }
                        break;
                    case TableBlock t:
                        if (t.Title != null) yield return t.Title;
                        foreach (var c in t.Columns) yield return c;
                        foreach (var r in t.Rows) foreach (var c in r) yield return c.Text;
                        break;
                    case BarChartBlock c:
                        yield return c.Title;
                        foreach (var bar in c.Bars) { yield return bar.Label; yield return bar.Display; }
                        break;
                }
        }
    }
}
