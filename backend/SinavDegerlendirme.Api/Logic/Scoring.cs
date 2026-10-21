using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public enum AnswerStatus { Correct, Wrong, Blank }

public record McEvaluation(int Correct, int Wrong, int Blank, AnswerStatus[] PerQuestion);

/// <summary>Çoktan seçmeli puanlama ve nihai not hesabı.</summary>
public static class Scoring
{
    /// <summary>Desteklenen şıklar: en fazla 8 (A–H).</summary>
    public const string ValidChoices = "ABCDEFGH";

    /// <summary>
    /// Verilerde (öğrenci cevapları, cevap anahtarı) geçen en büyük şıkka göre şık sayısını bulur.
    /// Örn. hiç E işaretlenmemişse 4 (A–D). Hiç veri yoksa 0 döner.
    /// </summary>
    public static int DetectChoiceCount(IEnumerable<string?> texts)
    {
        int max = -1;
        foreach (var s in texts)
            foreach (var ch in s ?? "")
            {
                int i = ValidChoices.IndexOf(char.ToUpperInvariant(ch));
                if (i > max) max = i;
            }
        return max < 0 ? 0 : Math.Max(2, max + 1);
    }

    /// <summary>Şık sayısına göre harfler; bilinmiyorsa A–E.</summary>
    public static string ChoiceLetters(int count) => ValidChoices[..(count < 2 ? 5 : Math.Min(count, ValidChoices.Length))];

    /// <summary>
    /// Öğrenci cevaplarını cevap anahtarıyla karşılaştırır.
    /// Anahtar hücresi: "A" (tek doğru), "AC" (iptal soru — birden fazla doğru), "*" (herkese doğru).
    /// Yanlış doğruyu götürmez. A–H dışı karakter (çift işaretleme vb.) yanlış sayılır.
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
    /// Nihai not (birden fazla proje notu olabilir, her birinin yöntemi ve etkisi ayrıdır):
    ///  - "Sınava dahil et" projelerinin etkileri toplamı (D) sınavdan düşülür: Sınav × (100 − D) / 100
    ///  - Her proje kendi etkisi kadar eklenir: Proje × etki / 100   (proje 100 üzerinden)
    ///  - Son olarak bonus eklenir; sonuç 0–maksimum aralığına sınırlanır ve 2 haneye yuvarlanır.
    /// Örnek: Sınav 60, P1 dahil 20 (80), P2 üzerine ekle 10 (90) → 60×0,8 + 80×0,2 + 90×0,1 = 73
    /// </summary>
    public static double FinalScore(double examScore, IEnumerable<ProjectInput> projects, double bonus, double max = 100)
    {
        var list = projects.Where(p => p.Mode != ProjectMode.None).ToList();
        double included = Math.Min(100, list.Where(p => p.Mode == ProjectMode.Include).Sum(p => p.Weight));
        double s = examScore * (100.0 - included) / 100.0;
        foreach (var p in list) s += (p.Score ?? 0) * p.Weight / 100.0;
        s += bonus;
        s = Math.Clamp(s, 0, max);
        return Math.Round(s, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Tek projeli kısa yol.</summary>
    public static double FinalScore(double examScore, ProjectMode mode, double weight, double? projectScore, double bonus, double max = 100)
        => FinalScore(examScore, new[] { new ProjectInput(mode, weight, projectScore) }, bonus, max);
}

public record ProjectInput(ProjectMode Mode, double Weight, double? Score);
