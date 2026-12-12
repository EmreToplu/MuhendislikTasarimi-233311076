using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir çıktıya bağlı (onaylı) soru bağlantısı. SuccessRate: o sorunun doğru/başarı oranı (0–100).
/// Weight öncelikten hesaplanmış ağırlıktır (<see cref="OutcomeWeights.FromPriorities"/>); Priority: 1/2/3.</summary>
public record OutcomeQuestionInput(string Booklet, int QuestionNo, OutcomeRelation Relation, double Weight, double Points, double SuccessRate,
    int Priority = 1);

public record OutcomeBookletInfo(string Booklet, int StudentCount);

public enum OutcomeStatus { Ok = 0, NotMeasured = 1, InsufficientData = 2 }

/// <summary>Başarının nasıl hesaplandığını gösteren satır. WeightedPoints = soru puanı × ağırlık; Contribution = WeightedPoints × oran / 100.</summary>
public record OutcomeContribution(string Booklet, int QuestionNo, int Relation, double Weight, double QuestionPoints,
    double WeightedPoints, double Rate, double Contribution, int Priority = 1);

public record OutcomeCalcResult(double? SuccessRate, int MeasuringQuestionCount, double TotalPoints, int RelatedStudentCount,
    OutcomeStatus Status, List<OutcomeContribution> Rows);

/// <summary>
/// [YZ] Öğrenme çıktısı başarısı (saf hesaplama):
///   çıktı başarısı = Σ(soru puanı × ağırlık × soru başarı oranı) / Σ(soru puanı × ağırlık)
/// Her kitapçık kendi eşleştirmesiyle hesaplanır; kitapçıklar öğrenci sayısıyla ağırlıklandırılır.
/// Sorunun ağırlıkları toplamı 1 olduğundan her soru genel toplamda tam bir kez sayılır (çift sayım olmaz).
/// </summary>
public static class OutcomeCalculator
{
    /// <summary>Bu sayıdan az öğrenciyle ölçülen çıktı "Yetersiz veri" sayılır.</summary>
    public const int MinStudents = 5;

    public static OutcomeCalcResult Calculate(IReadOnlyList<OutcomeQuestionInput> links, IReadOnlyList<OutcomeBookletInfo> booklets)
    {
        var rows = new List<OutcomeContribution>();
        double weighted = 0, weightSum = 0, plain = 0;
        int plainN = 0, related = 0;
        string? firstBooklet = null;
        int measuring = 0;
        double totalPoints = 0;

        foreach (var g in links.Where(l => l.Points * l.Weight > 0).GroupBy(l => l.Booklet).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            double denom = g.Sum(l => l.Points * l.Weight);
            double num = g.Sum(l => l.Points * l.Weight * l.SuccessRate);
            double rate = num / denom;
            int students = booklets.FirstOrDefault(b => b.Booklet == g.Key)?.StudentCount ?? 0;
            weighted += rate * students;
            weightSum += students;
            plain += rate; plainN++;
            related += students;
            if (firstBooklet == null)
            {
                firstBooklet = g.Key;
                measuring = g.Select(l => l.QuestionNo).Distinct().Count();
                totalPoints = Math.Round(denom, 2);
            }
            foreach (var l in g.OrderBy(l => l.QuestionNo))
                rows.Add(new OutcomeContribution(l.Booklet, l.QuestionNo, (int)l.Relation, l.Weight, l.Points,
                    Math.Round(l.Points * l.Weight, 3), Math.Round(l.SuccessRate, 1), Math.Round(l.Points * l.Weight * l.SuccessRate / 100.0, 3), l.Priority));
        }

        if (rows.Count == 0) return new OutcomeCalcResult(null, 0, 0, 0, OutcomeStatus.NotMeasured, rows);
        // Hiç öğrenci yoksa kitapçık başarılarının düz ortalaması
        double final = weightSum > 0 ? weighted / weightSum : plain / plainN;
        var status = related < MinStudents ? OutcomeStatus.InsufficientData : OutcomeStatus.Ok;
        return new OutcomeCalcResult(Math.Round(final, 1), measuring, totalPoints, related, status, rows);
    }
}
