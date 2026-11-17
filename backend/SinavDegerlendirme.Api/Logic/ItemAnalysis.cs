namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir sorunun madde analizi sonucu. Değerler null ise (iptal / yetersiz veri) hesaplanmamıştır.</summary>
public record ItemResult(int Index, int Participants, double? P, double? D, double? RPbis,
    string? PLabel, string? DLabel, bool Insufficient, bool Cancelled);

/// <summary>
/// Klasik madde analizi (saf hesaplama).
///  - Güçlük indeksi p: soruya verilen puanların ortalamasının soru puanına oranı. Çoktan seçmelide doğru cevap oranına eşittir;
///    açık uçluda ortalama / maksimum puandır.
///  - Ayırt edicilik D: toplam puana göre üst %27'nin p'si − alt %27'nin p'si.
///  - r_pbis: sorunun puanı ile toplam puan arasındaki Pearson korelasyonu (nokta-çift serili korelasyon; açık uçluda
///    madde-toplam korelasyonu). Toplam puan, iptal edilmemiş maddelerin puanlarının toplamıdır.
///  - Katılan sayısı 20'den azsa hesaplanmaz ("Yetersiz veri"). İptal sorular analiz dışıdır.
/// </summary>
public static class ItemAnalysis
{
    public const int MinParticipants = 20;
    public const double GroupFraction = 0.27;

    /// <summary>p yorum etiketi (iki haneye yuvarlanmış değere göre, ekrandaki değerle tutarlı).</summary>
    public static string DifficultyLabel(double p)
    {
        p = Math.Round(p, 2, MidpointRounding.AwayFromZero);
        return p >= 0.80 ? "Çok kolay" : p >= 0.60 ? "Kolay" : p >= 0.40 ? "Orta" : p >= 0.20 ? "Zor" : "Çok zor";
    }

    /// <summary>D yorum etiketi.</summary>
    public static string DiscriminationLabel(double d)
    {
        d = Math.Round(d, 2, MidpointRounding.AwayFromZero);
        return d >= 0.40 ? "Çok iyi" : d >= 0.30 ? "İyi" : d >= 0.20 ? "Düzeltilmeli" : "Zayıf";
    }

    /// <summary>Üst/alt grup büyüklüğü: katılanın %27'si (yarıya yuvarlanır), en az 1.</summary>
    public static int GroupSize(int n) => Math.Max(1, (int)Math.Round(GroupFraction * n, MidpointRounding.AwayFromZero));

    /// <summary>
    /// scores[öğrenci][madde] = alınan puan; maxPoints[madde] = soru puanı; cancelled[madde] = iptal soru.
    /// Yalnızca sınava giren öğrenciler verilmelidir.
    /// </summary>
    public static List<ItemResult> Analyze(IReadOnlyList<double[]> scores, IReadOnlyList<double> maxPoints, IReadOnlyList<bool> cancelled)
    {
        int n = scores.Count, k = maxPoints.Count;
        var totals = scores.Select(s => Enumerable.Range(0, k).Where(i => !cancelled[i]).Sum(i => s[i])).ToArray();

        // Toplam puana göre azalan sıralı öğrenci indeksleri (eşitlikte sıra korunur → sonuç deterministik)
        var order = Enumerable.Range(0, n).OrderByDescending(i => totals[i]).ThenBy(i => i).ToArray();
        int g = GroupSize(n);

        var list = new List<ItemResult>();
        for (int i = 0; i < k; i++)
        {
            if (cancelled[i]) { list.Add(new ItemResult(i, n, null, null, null, null, null, false, true)); continue; }
            if (n < MinParticipants || maxPoints[i] <= 0)
            {
                list.Add(new ItemResult(i, n, null, null, null, null, null, true, false));
                continue;
            }
            double max = maxPoints[i];
            double p = scores.Sum(s => s[i]) / (n * max);
            double pu = order.Take(g).Average(j => scores[j][i]) / max;
            double pl = order.Skip(n - g).Average(j => scores[j][i]) / max;
            double d = pu - pl;
            double? r = Pearson(scores.Select(s => s[i]).ToArray(), totals);
            list.Add(new ItemResult(i, n, Math.Round(p, 2, MidpointRounding.AwayFromZero), Math.Round(d, 2, MidpointRounding.AwayFromZero),
                r is null ? null : Math.Round(r.Value, 2, MidpointRounding.AwayFromZero),
                DifficultyLabel(p), DiscriminationLabel(d), false, false));
        }
        return list;
    }

    /// <summary>Pearson korelasyonu; bir dizinin varyansı 0 ise null.</summary>
    public static double? Pearson(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        int n = x.Count;
        if (n < 2) return null;
        double mx = x.Average(), my = y.Average();
        double sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = x[i] - mx, dy = y[i] - my;
            sxy += dx * dy; sxx += dx * dx; syy += dy * dy;
        }
        if (sxx <= 1e-12 || syy <= 1e-12) return null;
        return sxy / Math.Sqrt(sxx * syy);
    }
}
