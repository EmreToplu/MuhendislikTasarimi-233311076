namespace SinavDegerlendirme.Api.Logic;

/// <summary>Gemini'nin soru dosyasından okuduğu ham soru.</summary>
public record AiKeyRawQuestion(int? No, string? Text, List<string>? Options, string? Correct, double? Points, bool Unreadable, string? Reason);

/// <summary>Önizlemede gösterilen düzeltilmiş soru. Correct/Points null olabilir (belgede açıkça yok ya da okunamadı).</summary>
/// <remarks>Source: cevabın kitapçıkta nasıl belirtildiği (anahtar_bolumu, kalin, alti_cizili, vurgu, renk, isaret, metin_satiri, eslestirme); yoksa null.</remarks>
public record AiKeyQuestion(int No, string Text, List<string> Options, string? Correct, double? Points, bool Unreadable, string? Reason, string? Warning,
    string? Source = null);

/// <summary>
/// [YZ] YZ'nin cevap anahtarı ayrıştırmasını doğrular: geçersiz cevap/puan null yapılır ve uyarılır, okunamayan sorunun cevabı
/// güvenilmez sayılır, aynı numara tekrarlanırsa ilki kalır, belgede bulunmayan numaralar okunamayan olarak eklenir. Hiçbir şey uydurulmaz.
/// </summary>
public static class AiAnswerKey
{
    public static (List<AiKeyQuestion> Questions, List<string> Warnings) Normalize(IEnumerable<AiKeyRawQuestion> raw, int? expectedCount)
    {
        var warnings = new List<string>();
        var map = new SortedDictionary<int, AiKeyQuestion>();
        foreach (var q in raw)
        {
            if (q.No is not { } no || no < 1) { warnings.Add("Numarası okunamayan bir soru atlandı."); continue; }
            if (map.ContainsKey(no)) { warnings.Add($"{no}. soru birden fazla kez okundu; ilki kullanıldı."); continue; }

            var options = (q.Options ?? new()).Select(o => (o ?? "").Trim()).Where(o => o.Length > 0).ToList();
            var warn = new List<string>();
            string? correct = null;
            var c = (q.Correct ?? "").Trim().ToUpperInvariant();
            if (c.Length > 0)
            {
                var letters = new string(c.Where(ch => Scoring.ValidChoices.Contains(ch)).Distinct().OrderBy(ch => ch).ToArray());
                if (letters.Length == 0 || letters.Length != c.Count(char.IsLetter))
                    warn.Add($"Geçersiz cevap (\"{q.Correct}\") yok sayıldı.");
                else if (options.Count > 0 && letters.Any(l => l - 'A' >= options.Count))
                    warn.Add($"Cevap ({letters}) şık sayısını aşıyor; yok sayıldı.");
                else correct = letters;
            }
            double? points = null;
            if (q.Points is { } p)
            {
                if (double.IsNaN(p) || p <= 0 || p > 1000) warn.Add($"Geçersiz puan ({p:0.##}) yok sayıldı.");
                else points = Math.Round(p, 2);
            }
            bool unreadable = q.Unreadable;
            if (unreadable)
            {
                if (correct != null) warn.Add("Soru okunamadı olarak işaretlendiği için önerilen cevap güvenilir sayılmadı.");
                correct = null;
            }
            map[no] = new AiKeyQuestion(no, (q.Text ?? "").Trim(), options, correct, points, unreadable,
                string.IsNullOrWhiteSpace(q.Reason) ? null : q.Reason!.Trim(), warn.Count == 0 ? null : string.Join(" ", warn));
        }

        if (expectedCount is > 0)
        {
            var missing = Enumerable.Range(1, expectedCount.Value).Where(n => !map.ContainsKey(n)).ToList();
            foreach (var n in missing)
                map[n] = new AiKeyQuestion(n, "", new(), null, null, true, "Bu soru belgede bulunamadı; elle girin.", null);
            if (missing.Count > 0)
                warnings.Add($"{missing.Count} soru belgede bulunamadı ({string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? "…" : "")}); sarı satırlara elle girin.");
            var extra = map.Keys.Where(n => n > expectedCount.Value).ToList();
            if (extra.Count > 0)
                warnings.Add($"Sınavın soru sayısından ({expectedCount}) fazla numaralı sorular okundu: {string.Join(", ", extra.Take(10))}. Bunlar anahtara aktarılmaz.");
        }
        return (map.Values.ToList(), warnings);
    }
}
