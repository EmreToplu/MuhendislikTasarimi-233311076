namespace SinavDegerlendirme.Api.Logic;

/// <summary>Yapay zekânın döndürdüğü ham öneri.</summary>
public record RawSuggestion(string? Kind, string? Text, List<int> QuestionNos, double? Rate, List<string> OutcomeCodes);

/// <summary>Bir sorunun gerçek istatistiği. TopWrongPct: en çok seçilen yanlış şıkkın seçilme yüzdesi (çoktan seçmeli).</summary>
public record QuestionFacts(int No, double CorrectRate, double? TopWrongPct, bool Voided);

public record ValidatedSuggestion(string Kind, string Text, int[] QuestionNos, double? Rate, string[] OutcomeCodes, string? Note);
public record RejectedSuggestion(string Text, string Reason);
public record SuggestionValidation(List<ValidatedSuggestion> Accepted, List<RejectedSuggestion> Rejected);

/// <summary>
/// [YZ] İyileştirme önerilerini GERÇEK istatistikle doğrular:
///  • soru numaraları sınavda var mı (yoksa öneri atılır);
///  • oran, ilgili soruların gerçek doğru oranıyla ±2 puan içinde mi (değilse gerçek değerle düzeltilir, "oran düzeltildi" notu);
///  • "soru_ifadesi" yalnızca en çok seçilen yanlış şıkkın doğru şıktan fazla seçildiği sorularda kabul edilir;
///  • çıktı kodları gerçekten o sorulara bağlı mı (değilse öneri atılır).
/// Doğrulanamayan öneri atılır ve nedeni döndürülür.
/// </summary>
public static class SuggestionValidator
{
    public const double RateTolerance = 2.0;
    public static readonly string[] Kinds = { "konu_tekrari", "ornek_soru", "soru_ifadesi", "diger" };

    public static SuggestionValidation Validate(
        IReadOnlyList<RawSuggestion> raw,
        IReadOnlyDictionary<int, QuestionFacts> questions,
        IReadOnlyDictionary<string, HashSet<int>> outcomeQuestions,
        bool multipleChoice)
    {
        var accepted = new List<ValidatedSuggestion>();
        var rejected = new List<RejectedSuggestion>();
        var seen = new HashSet<string>();
        var codeLookup = outcomeQuestions.Keys.ToDictionary(k => k.Trim().ToUpperInvariant(), k => k);

        foreach (var r in raw)
        {
            var text = (r.Text ?? "").Trim();
            var excerpt = text.Length <= 80 ? text : text[..80] + "…";
            void Reject(string why) => rejected.Add(new RejectedSuggestion(excerpt.Length == 0 ? "(boş öneri)" : excerpt, why));
            if (text.Length == 0) { Reject("Öneri metni boş."); continue; }
            if (text.Length > 600) text = text[..600].TrimEnd();

            var kind = Kinds.Contains(r.Kind ?? "") ? r.Kind! : "diger";
            var qs = (r.QuestionNos ?? new()).Distinct().OrderBy(x => x).ToList();

            if (kind != "diger" && qs.Count == 0) { Reject("İlgili soru numarası belirtilmemiş."); continue; }
            var unknown = qs.Where(q => !questions.ContainsKey(q)).ToList();
            if (unknown.Count > 0) { Reject($"Sınavda olmayan soru numarası: {string.Join(", ", unknown)}."); continue; }

            string? note = null;
            double? rate = null;
            if (qs.Count > 0)
            {
                if (qs.Any(q => questions[q].Voided)) { Reject("İptal edilmiş (herkese doğru sayılan) soruya dayanıyor."); continue; }
                if (kind == "soru_ifadesi")
                {
                    if (!multipleChoice) { Reject("Soru ifadesi önerisi yalnızca çoktan seçmeli sınavlarda geçerlidir."); continue; }
                    var bad = qs.Where(q => !(questions[q].TopWrongPct is { } w && w > questions[q].CorrectRate)).ToList();
                    if (bad.Count > 0)
                    {
                        Reject($"En çok seçilen yanlış şık doğru şıktan fazla seçilmediği için kabul edilmedi (S{string.Join(", S", bad)}).");
                        continue;
                    }
                }
                double actual = Math.Round(qs.Average(q => questions[q].CorrectRate), 1);
                if (r.Rate is not { } given || double.IsNaN(given) || given < 0 || given > 100)
                {
                    rate = actual;
                    note = "oran eklendi (gerçek doğru oranı)";
                }
                else if (Math.Abs(given - actual) > RateTolerance)
                {
                    rate = actual;
                    note = $"oran düzeltildi (YZ: %{given:0.#} → gerçek: %{actual:0.#})";
                }
                else rate = Math.Round(given, 1);
            }

            var codes = new List<string>();
            var badCodes = new List<string>();
            foreach (var c in r.OutcomeCodes ?? new())
            {
                if (codeLookup.TryGetValue((c ?? "").Trim().ToUpperInvariant(), out var canon)
                    && qs.Any(q => outcomeQuestions[canon].Contains(q)))
                { if (!codes.Contains(canon)) codes.Add(canon); }
                else badCodes.Add(c ?? "(boş)");
            }
            if (badCodes.Count > 0) { Reject($"Çıktı kodu bu sorulara bağlı değil: {string.Join(", ", badCodes)}."); continue; }

            var key = kind + "|" + string.Join(",", qs);
            if (!seen.Add(key)) { Reject("Aynı tür ve sorular için tekrar eden öneri."); continue; }

            accepted.Add(new ValidatedSuggestion(kind, text, qs.ToArray(), rate, codes.ToArray(), note));
        }
        return new SuggestionValidation(accepted, rejected);
    }
}
