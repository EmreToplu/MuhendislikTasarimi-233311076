using System.Globalization;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>[YZ] Bologna kaynağından okunan tüm ders ve çıktılar.</summary>
public record BolognaData(string SourceName, List<BolognaCourse> Courses, List<BolognaOutcomeRow> Outcomes);

/// <summary>
/// Bologna veri kaynağı soyutlaması. Şimdilik CSV dosyalarıdır (<see cref="CsvBolognaSource"/>); ileride Bologna web servisi
/// aynı arayüzle eklenebilir (Program.cs'de kayıt değiştirilir).
/// </summary>
public interface IBolognaSource
{
    Task<BolognaData> LoadAsync(CancellationToken ct = default);
}

/// <summary>Data/Seed/bologna.csv (DersKodu;ÖÇKodu;Açıklama) ve Data/Seed/bologna_dersler.csv (DersKodu;DersAdı;Yarıyıl;Kredi;AKTS).</summary>
public class CsvBolognaSource : IBolognaSource
{
    private readonly string _dir;
    private readonly ILogger<CsvBolognaSource> _log;

    public CsvBolognaSource(ILogger<CsvBolognaSource> log, string? directory = null)
    {
        _log = log;
        _dir = directory ?? Path.Combine(AppContext.BaseDirectory, "Data", "Seed");
    }

    public async Task<BolognaData> LoadAsync(CancellationToken ct = default)
    {
        var courses = new List<BolognaCourse>();
        var outcomes = new List<BolognaOutcomeRow>();

        var coursesPath = Path.Combine(_dir, "bologna_dersler.csv");
        if (File.Exists(coursesPath))
            courses = ParseCourses(await File.ReadAllLinesAsync(coursesPath, ct));
        else _log.LogWarning("Bologna ders dosyası bulunamadı: {Path}", coursesPath);

        var outcomesPath = Path.Combine(_dir, "bologna.csv");
        if (File.Exists(outcomesPath))
            outcomes = ParseOutcomes(await File.ReadAllLinesAsync(outcomesPath, ct));
        else _log.LogWarning("Bologna çıktı dosyası bulunamadı: {Path}", outcomesPath);

        return new BolognaData("Bologna (CSV: bologna_dersler.csv, bologna.csv)", courses, outcomes);
    }

    /// <summary>DersKodu;DersAdı;Yarıyıl;Kredi;AKTS (ilk satır başlık).</summary>
    public static List<BolognaCourse> ParseCourses(IEnumerable<string> lines)
    {
        var list = new List<BolognaCourse>();
        foreach (var line in lines.Skip(1))
        {
            var p = line.Split(';');
            if (p.Length < 5 || string.IsNullOrWhiteSpace(p[0])) continue;
            if (!int.TryParse(p[2].Trim(), out var sem) || !TryNum(p[3], out var credit) || !TryNum(p[4], out var ects)) continue;
            list.Add(new BolognaCourse(p[0].Trim().ToUpperInvariant(), p[1].Trim(), sem, credit, ects));
        }
        return list;
    }

    /// <summary>DersKodu;ÖÇKodu;Açıklama (ilk satır başlık).</summary>
    public static List<BolognaOutcomeRow> ParseOutcomes(IEnumerable<string> lines)
    {
        var list = new List<BolognaOutcomeRow>();
        foreach (var line in lines.Skip(1))
        {
            var p = line.Split(';');
            if (p.Length < 3 || string.IsNullOrWhiteSpace(p[0])) continue;
            list.Add(new BolognaOutcomeRow(p[0].Trim().ToUpperInvariant(), p[1].Trim(), string.Join(";", p.Skip(2)).Trim()));
        }
        return list;
    }

    private static bool TryNum(string s, out double v) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
}
