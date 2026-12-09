using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public enum AnswerStatus { Correct, Wrong, Blank, Removed }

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
    /// Anahtar hücresi: "A" (tek doğru), "AC" (birden fazla doğru), "*" (herkese doğru), "-" (iptal: değerlendirme dışı;
    /// doğru/yanlış/boş sayılmaz, puanı <see cref="ApplyRemoved"/> ile kalan sorulara dağıtılır).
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
            if (k == RemovedKey) { per[i] = AnswerStatus.Removed; continue; }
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

    /// <summary>İptal edilen (değerlendirme dışı) sorunun anahtar değeri.</summary>
    public const string RemovedKey = "-";

    /// <summary>
    /// İptal edilen soruların puanı 0 olur, toplam puan kalan sorulara oranla dağıtılır. Örn. 25 soru × 4 puan, 1 soru iptal →
    /// kalan 24 soru 100/24 puan. Hiç iptal yoksa puanlar aynen döner.
    /// </summary>
    public static double[] ApplyRemoved(IReadOnlyList<double> points, IReadOnlyList<string> key)
    {
        var result = points.ToArray();
        if (!key.Any(k => k == RemovedKey)) return result;
        double total = result.Sum(), kept = 0;
        for (int i = 0; i < result.Length; i++)
            if (i < key.Count && key[i] == RemovedKey) result[i] = 0; else kept += result[i];
        if (kept <= 0) return result;
        for (int i = 0; i < result.Length; i++) result[i] = result[i] * total / kept;
        return result;
    }

    // ------------------------------------------------------------------ [SINAV] Soru başına puan

    /// <summary>Puanlar eşit mi? (Boş dizi de eşit sayılır.)</summary>
    public static bool AllEqual(IReadOnlyList<double> points)
        => points.Count == 0 || points.All(p => Math.Abs(p - points[0]) < 1e-9);

    /// <summary>Eşit dağılım: toplam / soru sayısı.</summary>
    public static double[] EqualPoints(double total, int count)
        => count <= 0 ? Array.Empty<double>() : Enumerable.Repeat(total / count, count).ToArray();

    /// <summary>
    /// Soru başına girilen puanların doğrulaması: her soru için puan, hepsi &gt; 0, toplamı beklenen toplama eşit.
    /// Hata yoksa null döner.
    /// </summary>
    public static string? ValidatePoints(IReadOnlyList<double> points, int count, double expectedTotal)
    {
        if (points.Count != count) return "Her soru için puan girilmelidir.";
        if (points.Any(p => p <= 0 || double.IsNaN(p))) return "Soru puanları 0'dan büyük olmalıdır.";
        var sum = points.Sum();
        if (Math.Abs(sum - expectedTotal) > 0.05)
            return $"Soru puanlarının toplamı ({Math.Round(sum, 2)}) toplam puana ({Math.Round(expectedTotal, 2)}) eşit olmalıdır.";
        return null;
    }

    /// <summary>
    /// Bir kitapçığın soru puanları. <paramref name="firstPoints"/> ilk (A) kitapçığın soru puanlarıdır;
    /// <paramref name="links"/> ilk kitapçık soru no → bu kitapçıktaki soru no. Kitapçıktaki bir sorunun puanı,
    /// ilk kitapçıktaki karşılığından gelir. Karşılığı bilinmeyen soruda ve puanlar farklıysa aynı sıradaki puan
    /// kullanılır ve <paramref name="uncertain"/> true olur (uyarı verilmeli); puanlar eşitse sorun yoktur.
    /// </summary>
    public static double[] BookletPoints(IReadOnlyList<double> firstPoints, IReadOnlyDictionary<int, int>? links, out bool uncertain)
    {
        int n = firstPoints.Count;
        var result = new double[n];
        uncertain = false;
        if (AllEqual(firstPoints))
        {
            for (int i = 0; i < n; i++) result[i] = n == 0 ? 0 : firstPoints[0];
            return result;
        }
        var reverse = new Dictionary<int, int>();
        if (links != null) foreach (var (a, o) in links) reverse[o] = a;
        for (int o = 1; o <= n; o++)
        {
            if (reverse.TryGetValue(o, out var a) && a >= 1 && a <= n) result[o - 1] = firstPoints[a - 1];
            else { result[o - 1] = firstPoints[o - 1]; uncertain = true; }
        }
        return result;
    }

    /// <summary>Doğru cevaplanan soruların puanları toplamı.</summary>
    public static double RawScore(IReadOnlyList<AnswerStatus> perQuestion, IReadOnlyList<double> points)
    {
        double sum = 0;
        for (int i = 0; i < perQuestion.Count && i < points.Count; i++)
            if (perQuestion[i] == AnswerStatus.Correct) sum += points[i];
        return Math.Round(sum, 2);
    }

    /// <summary>Soru puanı eşit olmayan sınavda kitapçık karşılığı eksikse uyarı metni (yoksa null).</summary>
    public static string? PointWarning(string booklet, bool uncertain)
        => uncertain
            ? $"Soru puanları eşit değil ve {booklet} kitapçığındaki bazı soruların ilk kitapçıktaki karşılığı bilinmiyor; bu sorularda ilk kitapçıktaki aynı sıradaki soru puanı kullanıldı. " +
              "5. adımda \"Sınav ile Otomatik Eşleştir\" ile kitapçık karşılıklarını kaydedin ya da puanları eşit tutun."
            : null;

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
