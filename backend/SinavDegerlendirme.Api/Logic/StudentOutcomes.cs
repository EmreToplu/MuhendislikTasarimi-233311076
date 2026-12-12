namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir öğrencinin bir öğrenme çıktısındaki başarısı: ilgili sorulardan alınan puan / olası maksimum.</summary>
public record StudentOutcomeScore(string Code, double Earned, double Max, double Rate);

public static class StudentOutcomes
{
    /// <summary>
    /// Öğrencinin çıktı başarısı. answers: öğrencinin kendi kitapçığındaki soru → (alınan puan, soru puanı);
    /// map: o kitapçığın soru → çıktı kodu eşleştirmesi (QuestionOutcome). Bir soru birden fazla çıktıya bağlıysa
    /// her çıktıda ayrı sayılır.
    /// weight: (çıktı kodu, soru no) → ağırlık; verilmezse her soru 1. Raporda soru–çıktı önceliğinden hesaplanan ağırlık
    /// (OutcomeWeights.FromPriorities) verilir; hesap tek yerde kalır. Başarı oranı = Σ(ağırlık × puan) / Σ(ağırlık × soru puanı) × 100.
    /// </summary>
    public static List<StudentOutcomeScore> Compute(
        IReadOnlyDictionary<int, (double Score, double Max)> answers,
        IEnumerable<(int QuestionNo, string Code)> map,
        Func<string, int, double>? weight = null)
    {
        var earned = new SortedDictionary<string, (double E, double M)>(StringComparer.Ordinal);
        foreach (var (q, code) in map)
        {
            if (!answers.TryGetValue(q, out var a)) continue;
            double w = weight?.Invoke(code, q) ?? 1.0;
            var cur = earned.TryGetValue(code, out var c) ? c : (0, 0);
            earned[code] = (cur.E + w * a.Score, cur.M + w * a.Max);
        }
        return earned.Select(kv => new StudentOutcomeScore(kv.Key, Math.Round(kv.Value.E, 2), Math.Round(kv.Value.M, 2),
            kv.Value.M <= 0 ? 0 : Math.Round(100.0 * kv.Value.E / kv.Value.M, 1, MidpointRounding.AwayFromZero))).ToList();
    }
}
