using SinavDegerlendirme.Api.Dtos;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Genel değerlendirme kartındaki bir öğrenme çıktısı satırı. Status: Ok | InsufficientData | NotMeasured.</summary>
public record EvalOutcomeDto(string Code, string Description, double? Rate, string Status, bool Below);

/// <summary>Genel değerlendirme kartındaki bir soru (numara ilk kitapçığa göre) ve doğru oranı.</summary>
public record EvalQuestionDto(int No, double Rate);

/// <summary>
/// [YZ] Genel değerlendirme kartının sayısal kısmı (kullanıcının seçtiği tasarım A, 13.12.2026). Bu sayıları yapay zekâ yazmaz,
/// sistem rapordan hesaplar; yapay zekâ yalnızca yorum ve iyileştirme cümlelerini yazar.
/// Distractors: yanlış bir şıkkın doğru şıktan çok seçildiği sorular. Unmapped: hiçbir öğrenme çıktısıyla eşleşmemiş sorular.
/// </summary>
public record EvaluationFactsDto(int Count, double Mean, double Median, double? PassRate, double Threshold, int OutcomesReached,
    int OutcomesMeasured, List<EvalOutcomeDto> Outcomes, List<EvalQuestionDto> Hardest, List<int> Distractors, List<int> Unmapped);

public static class EvaluationFacts
{
    /// <summary>Herkese doğru sayılan ya da değerlendirme dışı bırakılan soru.</summary>
    public static bool IsVoided(QuestionStatDto q) => q.CorrectAnswer is "Tümü" or "*" or "İptal" or "-";

    /// <summary>En zor soru sayısı: soru sayısının beşte biri, en az 1, en çok 4 (yapay zekâ istemindeki listeyle aynı).</summary>
    public static int HardestCount(int questions) => Math.Min(4, Math.Max(1, questions / 5));

    public static EvaluationFactsDto Build(ReportDto r, bool multipleChoice)
    {
        var stats = r.AllBooklets ?? r.Booklets.FirstOrDefault();
        var missing = (r.AllMissing ?? new()).ToHashSet();
        var qs = (stats?.Questions ?? new()).Where(q => !missing.Contains(q.QuestionNo) && !(multipleChoice && IsVoided(q))).ToList();

        var hardest = qs.OrderBy(q => q.CorrectRate).ThenBy(q => q.QuestionNo).Take(qs.Count == 0 ? 0 : HardestCount(qs.Count))
            .OrderBy(q => q.QuestionNo).Select(q => new EvalQuestionDto(q.QuestionNo, Math.Round(q.CorrectRate, 1))).ToList();

        var distractors = new List<int>();
        if (multipleChoice)
            foreach (var q in qs.Where(q => q.CorrectAnswer.Length == 1))
            {
                int total = q.Choices.Values.Sum();
                if (total == 0) continue;
                var wrong = q.Choices.Where(c => c.Key.Length == 1 && c.Key != q.CorrectAnswer).Select(c => c.Value).DefaultIfEmpty(0).Max();
                if (100.0 * wrong / total > q.CorrectRate) distractors.Add(q.QuestionNo);
            }

        var mapped = r.Outcomes.SelectMany(o => o.Questions).ToHashSet();
        var unmapped = qs.Where(q => !mapped.Contains(q.QuestionNo)).Select(q => q.QuestionNo).ToList();

        var th = r.OutcomeThreshold;
        // Yalnızca bu sınavda ölçülen çıktılar: ölçülmeyen (sonradan eklenen) çıktı tanımları kartı ve arşiv raporunu değiştirmez
        var outcomes = r.Outcomes.Where(o => o.Status != "NotMeasured")
            .Select(o => new EvalOutcomeDto(o.Code, o.Description, Math.Round(o.SuccessRate, 1), o.Status, o.Status == "Ok" && o.SuccessRate < th))
            .ToList();
        var measured = outcomes.Where(o => o.Status == "Ok").ToList();

        return new EvaluationFactsDto(r.Summary.Count, Math.Round(r.Summary.Mean, 2), Math.Round(r.Summary.Median, 2),
            r.Class?.PassRate, th, measured.Count(o => !o.Below), measured.Count, outcomes, hardest, distractors, unmapped);
    }

    /// <summary>Soru numaralarını "S2, S4 ve S6" biçiminde yazar.</summary>
    public static string Questions(IReadOnlyList<int> nos)
    {
        var s = nos.Select(n => $"S{n}").ToList();
        return s.Count <= 1 ? string.Join("", s) : string.Join(", ", s.Take(s.Count - 1)) + " ve " + s[^1];
    }
}
