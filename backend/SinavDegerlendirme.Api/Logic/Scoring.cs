using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public enum AnswerStatus { Correct, Wrong, Blank }

public record McEvaluation(int Correct, int Wrong, int Blank, AnswerStatus[] PerQuestion);

/// <summary>Çoktan seçmeli puanlama ve nihai not hesabı.</summary>
public static class Scoring
{
    public const string ValidChoices = "ABCDE";

    /// <summary>
    /// Öğrenci cevaplarını cevap anahtarıyla karşılaştırır.
    /// Anahtar hücresi: "A" (tek doğru), "AC" (iptal soru — birden fazla doğru), "*" (herkese doğru).
    /// Yanlış doğruyu götürmez. A–E dışı karakter (çift işaretleme vb.) yanlış sayılır.
    /// </summary>
    public static McEvaluation Evaluate(string answers, IReadOnlyList<string> key)
    {
        var per = new AnswerStatus[key.Count];
        int c = 0, w = 0, b = 0;
        for (int i = 0; i < key.Count; i++)
        {
            char given = i < answers.Length ? char.ToUpperInvariant(answers[i]) : ' ';
            var k = key[i] ?? "";
            AnswerStatus status;
            if (k == "*") status = AnswerStatus.Correct;
            else if (given == ' ') status = AnswerStatus.Blank;
            else if (ValidChoices.Contains(given) && k.Contains(given)) status = AnswerStatus.Correct;
            else status = AnswerStatus.Wrong;

            per[i] = status;
            if (status == AnswerStatus.Correct) c++;
            else if (status == AnswerStatus.Wrong) w++;
            else b++;
        }
        return new McEvaluation(c, w, b, per);
    }

    /// <summary>Soru başına puan (eşit dağılım).</summary>
    public static double PointPerQuestion(double totalPoints, int questionCount)
        => questionCount <= 0 ? 0 : totalPoints / questionCount;

    public static double RawScore(int correct, double totalPoints, int questionCount)
        => Math.Round(correct * PointPerQuestion(totalPoints, questionCount), 2);

    /// <summary>
    /// Nihai not:
    ///  - Proje yok: Sınav
    ///  - Üzerine ekle: Sınav + Proje × etki/100   (proje 100 üzerinden → etki puanına çevrilip eklenir)
    ///  - Dahil et:     Sınav × (100−etki)/100 + Proje × etki/100
    /// Ardından bonus eklenir; sonuç 0–maksimum aralığına sınırlanır ve 2 haneye yuvarlanır.
    /// </summary>
    public static double FinalScore(double examScore, ProjectMode mode, double weight, double? projectScore, double bonus, double max = 100)
    {
        double p = projectScore ?? 0;
        double s = mode switch
        {
            ProjectMode.AddOnTop => examScore + p * weight / 100.0,
            ProjectMode.Include => examScore * (100.0 - weight) / 100.0 + p * weight / 100.0,
            _ => examScore
        };
        s += bonus;
        s = Math.Clamp(s, 0, max);
        return Math.Round(s, 2, MidpointRounding.AwayFromZero);
    }
}
