using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YZ] Bir sorunun öğrenme çıktısı ağırlıkları (toplamı her zaman 1).
/// Varsayılan: yalnızca birincil (ya da yalnızca ikincil) varsa eşit; birincil + ikincil varsa birincillerin toplamı 0,7, ikincillerin toplamı 0,3.
/// Kullanıcı değiştirebilir; sunucu normalize eder.
/// </summary>
public static class OutcomeWeights
{
    public const double PrimaryShare = 0.7;
    public const double SecondaryShare = 0.3;

    public static double[] Defaults(IReadOnlyList<OutcomeRelation> relations)
    {
        int n = relations.Count;
        if (n == 0) return Array.Empty<double>();
        int p = relations.Count(r => r == OutcomeRelation.Primary);
        int s = n - p;
        var w = new double[n];
        for (int i = 0; i < n; i++)
            w[i] = p == 0 || s == 0 ? 1.0 / n
                : relations[i] == OutcomeRelation.Primary ? PrimaryShare / p : SecondaryShare / s;
        return Round(w);
    }

    /// <summary>
    /// Kullanıcının verdiği ağırlıkları normalize eder (toplam 1). Herhangi biri eksik/geçersizse ya da toplam 0 ise varsayılanlar kullanılır.
    /// </summary>
    public static double[] Resolve(IReadOnlyList<OutcomeRelation> relations, IReadOnlyList<double?> weights)
    {
        if (relations.Count == 0) return Array.Empty<double>();
        if (weights.Count != relations.Count || weights.Any(w => w == null || double.IsNaN(w.Value) || double.IsInfinity(w.Value) || w < 0))
            return Defaults(relations);
        var values = weights.Select(w => w!.Value).ToArray();
        double sum = values.Sum();
        if (sum <= 1e-9) return Defaults(relations);
        return Round(values.Select(w => w / sum).ToArray());
    }

    /// <summary>4 ondalığa yuvarlar; yuvarlama artığını en büyük ağırlığa ekleyerek toplamı tam 1 yapar.</summary>
    private static double[] Round(double[] w)
    {
        var r = w.Select(x => Math.Round(x, 4)).ToArray();
        double diff = Math.Round(1.0 - r.Sum(), 4);
        if (Math.Abs(diff) > 1e-9)
        {
            int k = Array.IndexOf(r, r.Max());
            r[k] = Math.Round(r[k] + diff, 4);
        }
        return r;
    }
}
