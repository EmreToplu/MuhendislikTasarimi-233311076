namespace SinavDegerlendirme.Api.Logic;

public record ScoreSummary(int Count, double Mean, double Median, double StdDev, double Min, double Max);
public record HistogramBin(string Label, int From, int To, int Count);

public static class Statistics
{
    /// <summary>Ortalama, medyan, standart sapma (örneklem, n−1), en düşük, en yüksek.</summary>
    public static ScoreSummary Summarize(IReadOnlyList<double> scores)
    {
        if (scores.Count == 0) return new ScoreSummary(0, 0, 0, 0, 0, 0);
        var sorted = scores.OrderBy(x => x).ToList();
        double mean = sorted.Average();
        double median = sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2.0;
        double std = sorted.Count > 1
            ? Math.Sqrt(sorted.Sum(x => (x - mean) * (x - mean)) / (sorted.Count - 1))
            : 0;
        return new ScoreSummary(sorted.Count, R(mean), R(median), R(std), R(sorted[0]), R(sorted[^1]));
    }

    /// <summary>0–9, 10–19, …, 90–100 aralıklarında öğrenci sayısı.</summary>
    public static List<HistogramBin> Histogram(IEnumerable<double> scores, double maxScore = 100)
    {
        var bins = new List<HistogramBin>();
        for (int i = 0; i < 10; i++)
        {
            int from = i * 10, to = i == 9 ? 100 : i * 10 + 9;
            bins.Add(new HistogramBin($"{from}–{to}", from, to, 0));
        }
        foreach (var s in scores)
        {
            var normalized = maxScore <= 0 ? 0 : s / maxScore * 100.0;
            int idx = Math.Clamp((int)Math.Floor(normalized / 10.0), 0, 9);
            bins[idx] = bins[idx] with { Count = bins[idx].Count + 1 };
        }
        return bins;
    }

    private static double R(double x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);
}
