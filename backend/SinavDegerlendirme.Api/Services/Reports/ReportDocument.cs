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

/// <summary>
/// Tablo hücresi. Value doluysa Excel'de sayı olarak yazılır (görünen metin Text'tir).
/// Tone: hücre zemini (Low: kırmızı, Ok: yeşil, Warn: sarı, Strong: turuncu); ısı haritası ve durum sütunları için.
/// </summary>
public record Cell(string Text, double? Value = null, CellTone Tone = CellTone.None)
{
    public static implicit operator Cell(string text) => new(text);
}

public record BarItem(string Label, double Value, string Display, bool Low = false);

public abstract record ReportBlock;
public record ParagraphBlock(string Text, bool Muted = false, bool Bold = false) : ReportBlock;
public record KeyValueBlock(string? Title, List<(string Key, string Value)> Items) : ReportBlock;
public enum CellTone { None, Low, Ok, Warn, Strong }

/// <summary>
/// Tablo. RightAlign: sayısal sütunlar (verilmezse tümü sola dayalı). ExcelOnly: yalnızca Excel'e yazılır (PDF/Word'de
/// sayfalarca tutacak ham listeler, ör. öğrenci bazlı hata listesi).
/// Sayfa bölme kuralı (PDF ve Word): tablonun %10'undan azı sayfanın sonuna düşecekse tablo sonraki sayfada başlar;
/// 8 satıra kadar küçük tablolar bölünmez.
/// </summary>
public record TableBlock(string? Title, string[] Columns, List<Cell[]> Rows, bool[]? RightAlign = null, int[]? Weights = null,
    bool ExcelOnly = false) : ReportBlock; // [RAPOR2] Weights: PDF sütun genişliği (göreli); verilmezse metin uzunluğundan
/// <summary>Çubuk grafik verisi: PDF'te çizilir, Word'de tablo + metin çubuk, Excel'de tablo.</summary>
public record BarChartBlock(string Title, List<BarItem> Bars, double Max, string? Note = null) : ReportBlock;

/// <summary>Appendix: raporun sonundaki "Ek" bölümü (yöntem notları, ayrıntılı tablolar); PDF'te yeni sayfada başlar.</summary>
public record ReportSection(string Title, List<ReportBlock> Blocks, bool Appendix = false)
{
    /// <summary>Bütün blokları yalnızca Excel'de yer alan tablolar olan bölüm PDF ve Word'e hiç yazılmaz.</summary>
    public bool ExcelOnly => Blocks.Count > 0 && Blocks.All(b => b is TableBlock { ExcelOnly: true });
}

/// <summary>İmza alanı: rapor sonunda hazırlayan(lar), tarih, imza çizgisi.</summary>
public record SignatureBlock(List<string> Names, string Date);

/// <summary>Sayfa bölme kuralının ortak hesabı (PDF ve Word yazıcıları kullanır).</summary>
public static class TablePaging
{
    /// <summary>Bölünmeyen küçük tablo sınırı (satır).</summary>
    public const int SmallTable = 15;

    /// <summary>Tablonun ilk sayfada en az kaç satırı görünmeli: küçük tabloda hepsi, büyükte %10 (yukarı yuvarlanır, en az 3).</summary>
    public static int MinLeadRows(int rows) => rows <= SmallTable ? rows : Math.Max(3, (int)Math.Ceiling(rows * 0.10));
}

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

    /// <summary>Rapor sonundaki imza alanı (yoksa basılmaz).</summary>
    public SignatureBlock? Signature { get; set; }

    public ReportSection Add(string title, params ReportBlock[] blocks)
    {
        var s = new ReportSection(title, blocks.ToList());
        Sections.Add(s);
        return s;
    }

    /// <summary>Ek bölüm ekler; başlık "Ek-n: …" olarak numaralanır.</summary>
    public ReportSection AddAppendix(string title, params ReportBlock[] blocks)
    {
        int n = Sections.Count(x => x.Appendix) + 1;
        var s = new ReportSection($"Ek-{n}: {title}", blocks.ToList(), true);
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
