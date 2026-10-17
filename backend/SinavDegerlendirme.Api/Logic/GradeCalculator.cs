using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public static class GradeCalculator
{
    /// <summary>Tam sayıya yuvarlanmış puanın harf notu (aralık bulunamazsa null).</summary>
    public static GradeRange? Find(int score, IEnumerable<GradeRange> ranges)
        => ranges.FirstOrDefault(r => score >= r.Min && score <= r.Max);

    public static string? Letter(int score, IEnumerable<GradeRange> ranges) => Find(score, ranges)?.Letter;

    public static int RoundScore(double score) => (int)Math.Round(score, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Not aralıkları 0–100'ü boşluksuz ve çakışmasız kapsamalı. Hata yoksa null döner.
    /// </summary>
    public static string? Validate(IReadOnlyList<GradeRange> ranges)
    {
        if (ranges.Count == 0) return "En az bir not aralığı tanımlanmalıdır.";
        if (ranges.Any(r => string.IsNullOrWhiteSpace(r.Letter))) return "Her aralığın bir harfi olmalıdır.";
        if (ranges.Select(r => r.Letter.Trim().ToUpperInvariant()).Distinct().Count() != ranges.Count)
            return "Aynı harf notu birden fazla kez kullanılamaz.";
        if (ranges.Any(r => r.Min > r.Max)) return "Bir aralığın alt sınırı üst sınırından büyük olamaz.";

        var sorted = ranges.OrderBy(r => r.Min).ToList();
        if (sorted[0].Min != 0) return "Aralıklar 0'dan başlamalıdır.";
        if (sorted[^1].Max != 100) return "Aralıklar 100'de bitmelidir.";
        for (int i = 1; i < sorted.Count; i++)
        {
            var prev = sorted[i - 1];
            var cur = sorted[i];
            if (cur.Min <= prev.Max) return $"{prev.Letter} ve {cur.Letter} aralıkları çakışıyor.";
            if (cur.Min != prev.Max + 1) return $"{prev.Letter} ile {cur.Letter} arasında boşluk var ({prev.Max + 1}–{cur.Min - 1}).";
        }
        return null;
    }

    /// <summary>Ağırlıkların toplamı 100 olmalı.</summary>
    public static string? ValidateWeights(double midterm, double final)
    {
        if (midterm < 0 || final < 0) return "Ağırlıklar negatif olamaz.";
        if (Math.Abs(midterm + final - 100) > 0.0001) return $"Vize ve final ağırlıklarının toplamı 100 olmalıdır (şu an {midterm + final}).";
        return null;
    }
}
