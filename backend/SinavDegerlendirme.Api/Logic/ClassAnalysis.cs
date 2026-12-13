using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir harf notu aralığındaki öğrenci sayısı.</summary>
public record LetterBandCount(string Letter, int Min, int Max, bool Passing, int Count, double Rate);

/// <summary>Sınıf geneli analiz sonucu (saf hesaplama).</summary>
public record ClassAnalysisResult(int Total, int Present, int Absent, double ParticipationRate, int? PassThreshold,
    int PassCount, int FailCount, double PassRate, List<LetterBandCount> Letters);

public static class ClassAnalysis
{
    /// <summary>
    /// Sınav puanı için geçme eşiği: aktif harf aralıklarında katsayısı 0'dan büyük harflerin en düşük alt sınırı
    /// (varsayılan şemada DC = 50). Katsayısı pozitif harf yoksa null.
    /// </summary>
    public static int? PassThreshold(IEnumerable<GradeRange> ranges)
    {
        var passing = ranges.Where(r => r.Coefficient > 0).Select(r => r.Min).ToList();
        return passing.Count == 0 ? null : passing.Min();
    }

    /// <summary>
    /// Sınıf analizi. Puan, dönem sayfasındaki gibi tam sayıya yuvarlanıp harf aralığıyla eşleştirilir; geçme = katsayısı pozitif harf.
    /// Oranlar yüzde olarak bir haneye yuvarlanır. total = sınıf listesindeki öğrenci sayısı.
    /// </summary>
    public static ClassAnalysisResult Analyze(IReadOnlyList<double> presentScores, int total, IReadOnlyList<GradeRange> ranges)
    {
        int present = presentScores.Count;
        var bands = ranges.OrderByDescending(r => r.Min).ToList();
        var counts = bands.ToDictionary(b => b.Letter, _ => 0);
        int pass = 0;
        foreach (var s in presentScores)
        {
            var band = GradeCalculator.Find(GradeCalculator.RoundScore(s), bands);
            if (band == null) continue;
            counts[band.Letter]++;
            if (band.Coefficient > 0) pass++;
        }
        return new ClassAnalysisResult(
            total, present, total - present, Pct(present, total), PassThreshold(ranges), pass, present - pass, Pct(pass, present),
            bands.Select(b => new LetterBandCount(b.Letter, b.Min, b.Max, b.Coefficient > 0, counts[b.Letter], Pct(counts[b.Letter], present))).ToList());
    }

    public static double Pct(int part, int whole) => whole <= 0 ? 0 : Math.Round(100.0 * part / whole, 1, MidpointRounding.AwayFromZero);
}

/// <summary>Örnek kâğıtlar: yüksek / orta / düşük başarıyı temsil eden öğrenciler.</summary>
public record Exemplars(string? High, string? Mid, string? Low);

/// <summary>Grup başına birden çok örnek kâğıt (öğretim elemanının seçtiği sayılar kadar).</summary>
public record ExemplarGroups(List<string> High, List<string> Mid, List<string> Low);

public static class ExemplarPicker
{
    /// <summary>
    /// Yüksek = üst %27'nin medyanına, orta = tüm sınıfın medyanına, düşük = alt %27'nin medyanına puanı en yakın öğrenci.
    /// Aynı öğrenci iki rolde seçilmez (sıradaki en yakın alınır). Eşitlikte numara küçük olan seçilir.
    /// </summary>
    public static Exemplars Pick(IReadOnlyList<(string Id, double Score)> students)
    {
        var g = PickMany(students, 1, 1, 1);
        return new Exemplars(g.High.FirstOrDefault(), g.Mid.FirstOrDefault(), g.Low.FirstOrDefault());
    }

    /// <summary>
    /// Her gruptan istenen sayıda öğrenci (0-5): grubun hedef puanına (üst %27 medyanı, sınıf medyanı, alt %27 medyanı) en yakın
    /// olanlardan başlayarak. Aynı öğrenci iki kez seçilmez; önce orta, sonra yüksek, sonra düşük grup seçilir. Her grubun
    /// listesi puan sırasıyla (yüksekten düşüğe) döner.
    /// </summary>
    public static ExemplarGroups PickMany(IReadOnlyList<(string Id, double Score)> students, int high, int mid, int low)
    {
        high = Math.Clamp(high, 0, 5); mid = Math.Clamp(mid, 0, 5); low = Math.Clamp(low, 0, 5);
        if (students.Count == 0) return new ExemplarGroups(new(), new(), new());
        var sorted = students.OrderByDescending(s => s.Score).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
        int g = ItemAnalysis.GroupSize(sorted.Count);
        double Median(IEnumerable<double> xs)
        {
            var a = xs.OrderBy(x => x).ToList();
            return a.Count % 2 == 1 ? a[a.Count / 2] : (a[a.Count / 2 - 1] + a[a.Count / 2]) / 2.0;
        }
        double hi = Median(sorted.Take(g).Select(s => s.Score));
        double midT = Median(sorted.Select(s => s.Score));
        double lo = Median(sorted.Skip(sorted.Count - g).Select(s => s.Score));

        var used = new HashSet<string>();
        string? Closest(double target)
        {
            var c = sorted.Where(s => !used.Contains(s.Id))
                .OrderBy(s => Math.Abs(s.Score - target)).ThenBy(s => s.Id, StringComparer.Ordinal).Select(s => s.Id).FirstOrDefault();
            if (c != null) used.Add(c);
            return c;
        }
        var score = sorted.ToDictionary(s => s.Id, s => s.Score);
        List<string> Take(double target, int n)
        {
            var list = new List<string>();
            for (int i = 0; i < n; i++) { var c = Closest(target); if (c == null) break; list.Add(c); }
            return list.OrderByDescending(x => score[x]).ThenBy(x => x, StringComparer.Ordinal).ToList();
        }
        // Orta önce seçilir: uçlar eşit puanlıysa orta öğrenci korunur
        var m = Take(midT, mid);
        var h = Take(hi, high);
        var l = Take(lo, low);
        return new ExemplarGroups(h, m, l);
    }
}
