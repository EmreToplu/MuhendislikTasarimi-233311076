using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR] Rapor verisine eklenen analizler: madde analizi, açık uçlu puan dağılımı, öğrenci çıktı başarısı,
/// çıktı ek bilgileri. ReportService.BuildAsync bunları çağırır; saf hesaplama Logic/ klasöründedir.
/// </summary>
public static class ReportAnalytics
{
    /// <summary>Anahtarı "*" (herkese doğru) ya da birden fazla şıklı (iptal) soru analiz dışıdır.</summary>
    public static bool IsCancelledKey(string key) => key == "*" || key == Scoring.RemovedKey || key.Length > 1;

    // ------------------------------------------------------------------ madde analizi

    /// <summary>Kitapçık sekmeleri ve "Tümü" için madde analizi. Anahtar: kitapçık harfi (açık uçluda ""); "Tümü" ayrı döner.</summary>
    public static (Dictionary<string, List<ItemStatDto>> PerBooklet, List<ItemStatDto>? All) Items(
        Exam exam, List<ExamResult> present, Dictionary<int, OpticalRecord> recs, List<BookletStatsDto> booklets,
        Dictionary<string, Dictionary<int, int>> links, List<int> allMissing)
    {
        var per = new Dictionary<string, List<ItemStatDto>>();
        if (exam.Method == ExamMethod.OpenEnded)
        {
            var qs = Enumerable.Range(0, exam.QuestionCount).ToList();
            var max = qs.Select(q => q < exam.QuestionPoints.Length ? exam.QuestionPoints[q] : 0).ToArray();
            var matrix = present.Select(r => qs.Select(q => q < r.QuestionScores.Length ? r.QuestionScores[q] : 0).ToArray()).ToList();
            per[""] = ToDtos(ItemAnalysis.Analyze(matrix, max, max.Select(m => m <= 0).ToArray()), i => i + 1);
            return (per, null);
        }

        var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
        if (keys.Count == 0) return (per, null);
        // 13.12.2026: Karma sınavda optik (çoktan seçmeli) kısım ilk K sorudur; anahtar ve cevaplar yalnızca bu kısmı tutar.
        // Önceden soru sayısı olarak sınavın tamamı kullanıldığından karma sınavın raporu IndexOutOfRange ile açılmıyordu.
        int mcN = ExamService.McCount(exam);
        var mcPts = ExamService.McPoints(exam);
        double Pt(int q) => q < mcPts.Length ? mcPts[q] : 0;

        // kitapçık → o kitapçığın öğrencilerinin soru durumları
        var statuses = present
            .Where(r => r.OpticalRecordId != null && recs.ContainsKey(r.OpticalRecordId.Value))
            .Select(r => recs[r.OpticalRecordId!.Value])
            .GroupBy(rec => ExamService.KeyFor(keys, rec.Booklet).Booklet)
            .ToDictionary(g => g.Key, g => g.Select(rec => Scoring.Evaluate(rec.Answers, keys[g.Key].Answers).PerQuestion).ToList());

        foreach (var key in keys.Values.OrderBy(k => k.Booklet))
        {
            var rows = statuses.GetValueOrDefault(key.Booklet) ?? new();
            var matrix = rows.Select(st => Enumerable.Range(0, mcN)
                .Select(q => q < st.Length && st[q] == AnswerStatus.Correct ? Pt(q) : 0).ToArray()).ToList();
            var max = Enumerable.Range(0, mcN).Select(Pt).ToArray();
            var cancelled = Enumerable.Range(0, mcN).Select(q => q >= key.Answers.Length || IsCancelledKey(key.Answers[q])).ToArray();
            per[key.Booklet] = ToDtos(ItemAnalysis.Analyze(matrix, max, cancelled), i => i + 1);
        }

        // "Tümü": ilk kitapçığın soru sırası; diğer kitapçıklar kayıtlı karşılıklarla katılır
        List<ItemStatDto>? all = null;
        if (booklets.Count >= 2)
        {
            var firstLetter = booklets[0].Booklet;
            var included = booklets.Skip(1).Where(b => links.TryGetValue(b.Booklet, out var l) && l.Count > 0).Select(b => b.Booklet).ToList();
            var parts = new List<(string Booklet, List<AnswerStatus[]> Rows)> { (firstLetter, statuses.GetValueOrDefault(firstLetter) ?? new()) };
            parts.AddRange(included.Select(b => (b, statuses.GetValueOrDefault(b) ?? new())));

            int qc = mcN;
            var matrix = new List<double[]>();
            foreach (var (b, rows) in parts)
                foreach (var st in rows)
                {
                    var row = new double[qc];
                    for (int q = 1; q <= qc; q++)
                    {
                        int qq = b == firstLetter ? q : links[b].GetValueOrDefault(q);
                        row[q - 1] = qq >= 1 && qq <= qc && qq - 1 < st.Length && st[qq - 1] == AnswerStatus.Correct ? Pt(q - 1) : 0;
                    }
                    matrix.Add(row);
                }
            var cancelled = Enumerable.Range(1, qc).Select(q =>
                allMissing.Contains(q) ||
                parts.Any(p =>
                {
                    int qq = p.Booklet == firstLetter ? q : links[p.Booklet].GetValueOrDefault(q);
                    return qq >= 1 && qq <= qc && qq - 1 < keys[p.Booklet].Answers.Length && IsCancelledKey(keys[p.Booklet].Answers[qq - 1]);
                })).ToArray();
            all = ToDtos(ItemAnalysis.Analyze(matrix, Enumerable.Range(0, qc).Select(Pt).ToArray(), cancelled), i => i + 1);
            // Eşleşmeyen sorular iptal değil "Eşleşmedi" olarak işaretlenir
            all = all.Select(a => allMissing.Contains(a.QuestionNo) ? a with { Status = "Eşleşmedi", P = null, D = null, RPbis = null, PLabel = null, DLabel = null } : a).ToList();
        }
        return (per, all);
    }

    private static List<ItemStatDto> ToDtos(List<ItemResult> res, Func<int, int> no) => res.Select(r => new ItemStatDto(
        no(r.Index), r.Participants, 0, null, null, r.P, r.D, r.RPbis, r.PLabel, r.DLabel,
        r.Cancelled ? "İptal" : r.Insufficient ? "Yetersiz veri" : "Tamam")).ToList();

    /// <summary>
    /// Madde satırlarına doğru/yanlış/boş oranlarını ekler (soru istatistiğindeki şık sayılarından; ekrandaki değerlerle aynı kaynak).
    /// Doğru oranı QuestionStatDto.CorrectRate'tir. Boş = "Boş" şıkkını işaretleyenler (iptal soruda herkese doğru sayıldığı için 0);
    /// yanlış = 100 − doğru − boş.
    /// </summary>
    public static List<ItemStatDto> WithRates(List<ItemStatDto> items, BookletStatsDto stats, bool multipleChoice)
    {
        return items.Select(it =>
        {
            var q = stats.Questions.FirstOrDefault(x => x.QuestionNo == it.QuestionNo);
            if (q == null) return it;
            if (!multipleChoice) return it with { CorrectRate = q.CorrectRate };
            int n = q.Choices.Values.Sum();
            bool voided = q.CorrectAnswer == "Tümü"; // yalnızca "*" anahtarında boş da doğru sayılır
            double blank = n == 0 || voided ? 0 : Math.Round(100.0 * q.Choices.GetValueOrDefault("Boş") / n, 1, MidpointRounding.AwayFromZero);
            double wrong = n == 0 ? 0 : Math.Round(Math.Max(0, 100 - q.CorrectRate - blank), 1, MidpointRounding.AwayFromZero);
            return it with { CorrectRate = q.CorrectRate, WrongRate = wrong, BlankRate = blank };
        }).ToList();
    }

    // ------------------------------------------------------------------ açık uçlu puan dağılımı

    public static List<OpenDistDto> OpenDistribution(Exam exam, List<ExamResult> present)
    {
        var list = new List<OpenDistDto>();
        for (int q = 0; q < exam.QuestionCount; q++)
        {
            double max = q < exam.QuestionPoints.Length ? exam.QuestionPoints[q] : 0;
            var vals = present.Select(r => q < r.QuestionScores.Length ? r.QuestionScores[q] : 0).ToList();
            var hist = new int[5];
            int zero = 0, full = 0;
            foreach (var v in vals)
            {
                if (v <= 0) zero++;
                else if (max > 0 && v >= max) full++;
                if (max > 0) hist[Math.Clamp((int)Math.Floor(v / max * 5), 0, 4)]++;
            }
            double mean = vals.Count == 0 ? 0 : vals.Average();
            double sd = vals.Count > 1 ? Math.Sqrt(vals.Sum(v => (v - mean) * (v - mean)) / (vals.Count - 1)) : 0;
            list.Add(new OpenDistDto(q + 1, Math.Round(mean, 2, MidpointRounding.AwayFromZero), Math.Round(sd, 2, MidpointRounding.AwayFromZero),
                zero, vals.Count - zero - full, full, hist));
        }
        return list;
    }

    // ------------------------------------------------------------------ öğrenci çıktı başarısı

    /// <summary>Her öğrencinin çıktı başarısı: kendi kitapçığının soru–çıktı eşleştirmesi (QuestionOutcome) kullanılır.
    /// [YZ] Soru öncelikten hesaplanan ağırlıkla sayılır (sınıf düzeyindeki OutcomeCalculator ile aynı ağırlık).</summary>
    public static List<ReportStudentDto> WithOutcomeScores(Exam exam, List<ReportStudentDto> students, Dictionary<int, LearningOutcome> outcomes)
    {
        var codeOf = outcomes.ToDictionary(o => o.Key, o => o.Value.Code);
        var maps = exam.QuestionOutcomes.Where(q => codeOf.ContainsKey(q.LearningOutcomeId))
            .GroupBy(q => q.Booklet)
            .ToDictionary(g => g.Key, g => g.Select(q => (q.QuestionNo, codeOf[q.LearningOutcomeId])).ToList());
        if (maps.Count == 0) return students;
        var weights = new Dictionary<(string B, string Code, int Q), double>();
        foreach (var q in exam.QuestionOutcomes.Where(q => codeOf.ContainsKey(q.LearningOutcomeId)))
            weights.TryAdd((q.Booklet, codeOf[q.LearningOutcomeId], q.QuestionNo), q.Weight);

        var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
        return students.Select(s =>
        {
            if (s.Absent || s.Answers.Count == 0) return s;
            var letter = exam.Method == ExamMethod.MultipleChoice && s.Booklet != null && keys.Count > 0
                ? ExamService.KeyFor(keys, s.Booklet).Booklet : "A";
            if (!maps.TryGetValue(letter, out var map)) return s;
            var answers = s.Answers.ToDictionary(a => a.QuestionNo, a => (a.Score, a.MaxPoints));
            return s with { OutcomeScores = StudentOutcomes.Compute(answers, map,
                (code, q) => weights.TryGetValue((letter, code, q), out var w) && w > 0 ? w : 1.0) };
        }).ToList();
    }

    // ------------------------------------------------------------------ çıktı ek bilgileri

    /// <summary>Çıktı başına ölçen soru sayısı, toplam puan, ilişkili öğrenci sayısı (başarı oranı OutcomeStats'tan okunur).</summary>
    public static List<OutcomeExtraDto> OutcomeExtras(Exam exam, List<OutcomeStatDto> stats, List<BookletStatsDto> booklets, int presentCount)
    {
        string Norm(string b) => string.IsNullOrEmpty(b) ? "A" : b;
        return stats.Select(o =>
        {
            int students = exam.Method == ExamMethod.MultipleChoice
                ? booklets.Where(b => o.BookletQuestions != null && o.BookletQuestions.ContainsKey(Norm(b.Booklet))).Sum(b => b.StudentCount)
                : presentCount;
            // [KABUL] Toplam puan: ağırlıklı (bir soru birden fazla çıktıya bölünür, çift sayım yok). Ekrandaki çıktı satırıyla
            // (OutcomeStatDto.TotalPoints) aynı değer olmalı; eskiden ağırlıksız hesaplanıp PDF/Word'de ekrandan farklı çıkıyordu.
            double points = o.TotalPoints;
            return new OutcomeExtraDto(o.Code, o.Questions.Length, Math.Round(points, 2), students, students > 0 ? "Ölçüldü" : "Yetersiz veri");
        })
        // [KABUL] Bologna güncellemesinden sonra aynı kodun iki sürümü (eski bağlı + yeni etkin) birlikte listelenir; ek bilgi kod bazında
        // tekil olmalı (ReportBuilders kodla arar). Ölçülmüş (soru bağlı) sürüm tercih edilir.
        .GroupBy(x => x.Code)
        .Select(g => g.OrderByDescending(x => x.QuestionCount).ThenByDescending(x => x.StudentCount).First())
        .ToList();
    }
}
