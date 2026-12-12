using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YZ] Bir sorunun öğrenme çıktısı ağırlıkları ÖNCELİKTEN hesaplanır (toplamı her zaman 1; elle ağırlık girilmez).
/// Öncelikler: 1 = soruyla en çok eşleşen çıktı (soruda en fazla 1 tane), 2 = en çok uyuşan ikinci çıktı (en fazla 1 tane),
/// 3 = diğer uyuşan çıktılar (sınırsız).
///   yalnız 1            → 1,0
///   1 + 2               → 0,6 / 0,4
///   1 + 3'ler           → 0,7 / 0,3 (0,3 3'ler arasında eşit bölünür)
///   1 + 2 + 3'ler       → 0,5 / 0,3 / 0,2 (0,2 3'ler arasında eşit bölünür)
/// 1. öncelik yoksa (eksik soru) bulunan öncelikler sırayla en üste çekilir (ör. 2+3 → 1+2, yalnız 3'ler → hepsi 1);
/// aynı düzeyde birden fazla çıktı varsa o düzeyin payı aralarında eşit bölünür.
/// </summary>
public static class OutcomeWeights
{
    public const double OnlyFirst = 1.0;
    public const double FirstWithSecond = 0.6, SecondWithFirst = 0.4;
    public const double FirstWithThirds = 0.7, ThirdsWithFirst = 0.3;
    public const double FirstOfAll = 0.5, SecondOfAll = 0.3, ThirdsOfAll = 0.2;

    /// <summary>Öncelik listesinden (1/2/3) ağırlıklar; sıra korunur, toplam 1 (4 ondalık).</summary>
    public static double[] FromPriorities(IReadOnlyList<int> priorities)
    {
        int n = priorities.Count;
        if (n == 0) return Array.Empty<double>();
        // 1. öncelik yoksa hepsi aynı adım kadar yukarı kaydırılır (2+3 → 1+2, yalnız 3'ler → 1)
        var eff = priorities.Select(Clamp).ToArray();
        int shift = eff.Min() - 1;
        for (int i = 0; i < n; i++) eff[i] -= shift;
        bool has2 = eff.Contains(2), has3 = eff.Contains(3);
        // Düzey payları: [1, 2, 3]
        double[] share = (has2, has3) switch
        {
            (false, false) => new[] { OnlyFirst, 0, 0 },
            (true, false) => new[] { FirstWithSecond, SecondWithFirst, 0 },
            (false, true) => new[] { FirstWithThirds, 0, ThirdsWithFirst },
            _ => new[] { FirstOfAll, SecondOfAll, ThirdsOfAll },
        };
        var w = new double[n];
        for (int i = 0; i < n; i++) w[i] = share[eff[i] - 1] / eff.Count(x => x == eff[i]);
        return Round(w);
    }

    private static int Clamp(int p) => p < 1 ? 1 : p > 3 ? 3 : p;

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

/// <summary>[YZ] Soru–çıktı önceliği yardımcıları (saf).</summary>
public static class OutcomePriorities
{
    /// <summary>Geriye uyum: 1 → Birincil, 2/3 → İkincil.</summary>
    public static OutcomeRelation RelationOf(int priority) => priority == 1 ? OutcomeRelation.Primary : OutcomeRelation.Secondary;

    /// <summary>YZ kod sırası (en güçlü önce) → öncelik: ilk kod 1, ikinci 2, kalanlar 3.</summary>
    public static int FromOrder(int index) => index <= 0 ? 1 : index == 1 ? 2 : 3;

    /// <summary>Öncelik geçerli mi (1–3) ve soruda en fazla bir 1, bir 2 var mı? Hata metni ya da null.</summary>
    public static string? Validate(IReadOnlyList<int> priorities)
    {
        if (priorities.Any(p => p is < 1 or > 3)) return "Öncelik 1, 2 ya da 3 olmalıdır.";
        if (priorities.Count(p => p == 1) > 1) return "Bir soruda yalnızca bir çıktı 1. öncelikli olabilir.";
        if (priorities.Count(p => p == 2) > 1) return "Bir soruda yalnızca bir çıktı 2. öncelikli olabilir.";
        return null;
    }

    /// <summary>
    /// Eski ilişki/ağırlık verisinden öncelik (tek seferlik dönüşüm ve eski istemci gövdesi):
    /// Birincillerden ağırlığı en yüksek olan 1; kalan birincillerden en yüksek ağırlıklı olan (yoksa en yüksek ağırlıklı ikincil) 2;
    /// diğerleri 3. Hiç birincil yoksa en yüksek ağırlıklı ikincil 1, sonraki 2, kalanlar 3. Eşit ağırlıkta liste sırası korunur.
    /// </summary>
    public static int[] FromLegacy(IReadOnlyList<(OutcomeRelation Relation, double Weight)> rows)
    {
        var res = Enumerable.Repeat(3, rows.Count).ToArray();
        if (rows.Count == 0) return res;
        // birincil önce, sonra ağırlık (azalan), sonra liste sırası
        var order = Enumerable.Range(0, rows.Count)
            .OrderBy(i => rows[i].Relation == OutcomeRelation.Primary ? 0 : 1)
            .ThenByDescending(i => rows[i].Weight)
            .ThenBy(i => i).ToList();
        res[order[0]] = 1;
        if (order.Count > 1) res[order[1]] = 2;
        return res;
    }

    /// <summary>Okunur soru listesi: "1(1), 5(2), 9(3)" — parantez içinde öncelik. Öncelik yoksa yalnızca numaralar.</summary>
    public static string QuestionList(IReadOnlyList<int> questions, IReadOnlyList<int>? priorities) =>
        string.Join(", ", questions.Select((q, i) => priorities != null && i < priorities.Count ? $"{q}({priorities[i]})" : q.ToString()));

    /// <summary>Bir sorudaki fazladan 1/2'leri bir alt düzeye iter (ilk gelen korunur); 1–3 dışı değerler sınırlanır.</summary>
    public static int[] Normalize(IReadOnlyList<int> priorities)
    {
        var res = priorities.Select(p => p < 1 ? 1 : p > 3 ? 3 : p).ToArray();
        bool one = false;
        for (int i = 0; i < res.Length; i++)
            if (res[i] == 1) { if (one) res[i] = 2; one = true; }
        bool two = false;
        for (int i = 0; i < res.Length; i++)
            if (res[i] == 2) { if (two) res[i] = 3; two = true; }
        return res;
    }
}

/// <summary>[YZ] Öncelik renkleri (arayüzdeki frontend/src/lib/outcomePriority.ts ile aynı): zemin, kenar, yazı.</summary>
public static class OutcomePriorityColors
{
    public static (string Bg, string Border, string Text) Of(int priority) => priority switch
    {
        1 => ("#FAECE7", "#D85A30", "#712B13"),
        2 => ("#E6F1FB", "#378ADD", "#0C447C"),
        _ => ("#E1F5EE", "#1D9E75", "#085041"),
    };

    public static string Label(int priority) => priority switch
    {
        1 => "1. öncelik: en çok eşleşen çıktı",
        2 => "2. öncelik: en çok uyuşan ikinci çıktı",
        _ => "3. öncelik: diğer uyuşan çıktılar",
    };
}
