using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>Sınav sonuç raporu: istatistikler, soru/çeldirici analizi, öğrenme çıktısı başarısı, öğrenci detayı.</summary>
public class ReportService
{
    private readonly AppDbContext _db;
    public ReportService(AppDbContext db) => _db = db;

    /// <summary>Sınavda gerçekten kullanılan şıklar (öğrenci cevapları + cevap anahtarı; en fazla A–H).</summary>
    public static string ChoiceLettersFor(Exam exam) => Scoring.ChoiceLetters(Scoring.DetectChoiceCount(
        exam.OpticalRecords.Select(r => r.Answers).Concat(exam.AnswerKeys.SelectMany(k => k.Answers.Where(a => a != "*")))));

    public async Task<ReportDto> BuildAsync(Exam exam)
    {
        if (exam.CompletedStep < 5)
            throw ApiException.BadRequest("Rapor, sınav girişinin 5 adımı tamamlandıktan sonra açılır.");

        var outcomes = await _db.LearningOutcomes.Where(o => o.CourseCode == exam.Course.Code).ToDictionaryAsync(o => o.Id);
        var recs = exam.OpticalRecords.ToDictionary(r => r.Id);
        var present = exam.Results.Where(r => !r.Absent).ToList();
        var scores = present.Select(r => r.FinalScore).ToList();

        var booklets = exam.Method == ExamMethod.MultipleChoice
            ? McBookletStats(exam, present, recs)
            : new List<BookletStatsDto> { OpenEndedStats(exam, present) };

        var outcomeStats = OutcomeStats(exam, booklets, outcomes);
        var (all, allNotes, allMissing) = CombinedStats(booklets, exam.GetBookletLinks());

        var students = exam.Results.OrderBy(r => r.StudentNo).Select(r => StudentDetail(exam, r, recs)).ToList();

        // [RAPOR] madde analizi, açık uçlu dağılım, sınıf analizi, öğrenci çıktı başarısı, örnek kâğıtlar
        var (itemsByBooklet, itemsAll) = ReportAnalytics.Items(exam, present, recs, booklets, exam.GetBookletLinks(), allMissing);
        bool mc = exam.Method == ExamMethod.MultipleChoice;
        booklets = booklets.Select(b => b with
        {
            Items = itemsByBooklet.TryGetValue(b.Booklet, out var it) ? ReportAnalytics.WithRates(it, b, mc) : null,
            OpenDist = mc ? null : ReportAnalytics.OpenDistribution(exam, present),
        }).ToList();
        if (all != null && itemsAll != null) all = all with { Items = ReportAnalytics.WithRates(itemsAll, all, mc) };
        students = ReportAnalytics.WithOutcomeScores(exam, students, outcomes);
        var ranges = await ActiveRangesAsync();
        var classResult = ClassAnalysis.Analyze(scores, exam.Results.Count, ranges);
        var ex = ExemplarPicker.Pick(present.Select(r => (r.StudentNo, r.FinalScore)).ToList());
        var codes = outcomeStats.Select(o => o.Code).ToHashSet();

        return new ReportDto(
            ExamService.ToDto(exam),
            Statistics.Summarize(scores),
            exam.Results.Count - present.Count,
            Statistics.Histogram(scores),
            booklets,
            outcomeStats,
            students,
            exam.Method == ExamMethod.MultipleChoice ? ChoiceLettersFor(exam) : "",
            all, allNotes, allMissing, AnalysisOf(exam),
            classResult, new ExemplarsDto(ex.High, ex.Mid, ex.Low),
            ReportAnalytics.OutcomeExtras(exam, outcomeStats, booklets, present.Count),
            outcomes.Values.Where(o => !codes.Contains(o.Code)).OrderBy(o => o.Code).Select(o => new UnmeasuredOutcomeDto(o.Code, o.Description)).ToList());
    }

    /// <summary>Aktif harf notu aralıkları (sınıf analizi: geçme eşiği ve harf dağılımı).</summary>
    private async Task<List<GradeRange>> ActiveRangesAsync()
    {
        var scheme = await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive)
                     ?? await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync();
        return scheme?.Ranges.OrderByDescending(r => r.Min).ToList() ?? new List<GradeRange>();
    }

    public static ExamAnalysisDto? AnalysisOf(Exam exam) =>
        exam.AiGeneratedAt is { } at && !string.IsNullOrWhiteSpace(exam.AiSummary)
            ? new ExamAnalysisDto(exam.AiSummary!, exam.AiAction ?? "", at, exam.UpdatedAt > at.AddSeconds(1), exam.AiEdited, exam.AiModel)
            : null;

    /// <summary>
    /// "Tümü": ilk kitapçığın (A) soru sırasıyla tüm öğrenciler. Diğer kitapçıktaki karşılık soru, Sınav ile Otomatik
    /// Eşleştir'den kaydedilen karşılıklardan bulunur; oranlar kitapçıkların öğrenci sayısıyla ağırlıklandırılır,
    /// şık sayıları toplanır (kitapçıklarda şıkların dizilimi aynıdır). Karşılığı hiç bilinmeyen kitapçık katılmaz.
    /// </summary>
    public static (BookletStatsDto? All, List<string> Notes, List<int> Missing) CombinedStats(
        List<BookletStatsDto> booklets, Dictionary<string, Dictionary<int, int>> links)
    {
        if (booklets.Count < 2) return (null, new(), new());
        var first = booklets[0];
        var others = booklets.Skip(1).ToList();
        var included = others.Where(b => links.TryGetValue(b.Booklet, out var l) && l.Count > 0).ToList();
        var excluded = others.Except(included).Select(b => b.Booklet).ToList();

        var questions = new List<QuestionStatDto>();
        var missing = new List<int>();
        foreach (var q in first.Questions)
        {
            // İlk kitapçıktaki soru, katılan kitapçıklardan birinde karşılıksızsa analiz edilmez (grafikte 0)
            if (included.Any(b => !links[b.Booklet].ContainsKey(q.QuestionNo)))
            {
                missing.Add(q.QuestionNo);
                questions.Add(new QuestionStatDto(q.QuestionNo, q.CorrectAnswer, 0, new Dictionary<string, int>(), q.MaxPoints, 0));
                continue;
            }
            var parts = new List<(QuestionStatDto St, int N)> { (q, first.StudentCount) };
            foreach (var b in included)
                if (b.Questions.FirstOrDefault(x => x.QuestionNo == links[b.Booklet][q.QuestionNo]) is { } st)
                    parts.Add((st, b.StudentCount));

            int n = parts.Sum(p => p.N);
            double W(Func<QuestionStatDto, double> f) => n > 0 ? parts.Sum(p => f(p.St) * p.N) / n : parts.Average(p => f(p.St));
            var choices = new Dictionary<string, int>();
            foreach (var (st, _) in parts)
                foreach (var (k, v) in st.Choices) choices[k] = choices.GetValueOrDefault(k) + v;
            questions.Add(new QuestionStatDto(q.QuestionNo, q.CorrectAnswer, Math.Round(W(x => x.CorrectRate), 1),
                choices, q.MaxPoints, Math.Round(W(x => x.AverageScore), 2)));
        }

        var notes = BuildCombinedNotes(first.Booklet, missing, included.Select(b =>
            (b.Booklet, b.Questions.Select(x => x.QuestionNo).Where(x => !links[b.Booklet].Values.Contains(x)).ToList())));
        if (excluded.Count > 0)
            notes.Add($"{string.Join(", ", excluded)} kitapçığının soru karşılıkları kayıtlı olmadığı için bu grafiğe katılmadı. " +
                      "5. adımda \"Sınav ile Otomatik Eşleştir\" ile kitapçıkları eşleştirip \"Kaydet ve Analizi Gör\" ile kaydedin.");
        return (new BookletStatsDto("Tümü", first.StudentCount + included.Sum(b => b.StudentCount), questions), notes, missing);
    }

    /// <summary>Ardışık numaraları aralık olarak yazar: [3, 61, 62, …, 80] → "3. ve 61–80.".</summary>
    public static string Ranges(IEnumerable<int> xs)
    {
        var sorted = xs.Distinct().OrderBy(x => x).ToList();
        var parts = new List<string>();
        for (int i = 0; i < sorted.Count;)
        {
            int j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1) j++;
            parts.Add(j == i ? $"{sorted[i]}." : j == i + 1 ? $"{sorted[i]}., {sorted[j]}." : $"{sorted[i]}\u2060–\u2060{sorted[j]}.");
            i = j + 1;
        }
        return parts.Count <= 1 ? string.Join("", parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " ve " + parts[^1];
    }

    private static List<string> BuildCombinedNotes(string first, List<int> missing, IEnumerable<(string Booklet, List<int> Only)> only)
    {
        var notes = new List<string>();
        if (missing.Count > 0)
            notes.Add($"{first} kitapçığındaki {Ranges(missing)} {(missing.Count == 1 ? "soru" : "sorular")} diğer kitapçıklarla eşleşmediği için farklı soru sayılmıştır; bu grafikte analiz edilmez.");
        foreach (var (b, o) in only)
            if (o.Count > 0)
                notes.Add($"{b} kitapçığındaki {Ranges(o)} {(o.Count == 1 ? "soru" : "sorular")} yalnızca o kitapçıkta olduğu için bu grafikte yer almaz ({b} kitapçığı sekmesinde görülebilir).");
        return notes;
    }

    /// <summary>
    /// Öğrenme çıktısı başarısı. Her kitapçık kendi eşleştirmesiyle değerlendirilir:
    /// kitapçıktaki ilgili soruların doğru oranı ortalaması alınır, kitapçıklar öğrenci sayısıyla ağırlıklandırılır.
    /// </summary>
    public static List<OutcomeStatDto> OutcomeStats(Exam exam, List<BookletStatsDto> booklets, Dictionary<int, LearningOutcome> outcomes)
    {
        string Norm(string b) => string.IsNullOrEmpty(b) ? "A" : b;
        var statsByBooklet = booklets.ToDictionary(b => Norm(b.Booklet));
        var first = booklets.Count > 0 ? Norm(booklets[0].Booklet) : "A";

        return exam.QuestionOutcomes
            .Where(q => outcomes.ContainsKey(q.LearningOutcomeId))
            .GroupBy(q => q.LearningOutcomeId)
            .Select(g =>
            {
                var o = outcomes[g.Key];
                var perBooklet = g.GroupBy(x => x.Booklet)
                    .OrderBy(x => x.Key)
                    .ToDictionary(x => x.Key, x => x.Select(y => y.QuestionNo).Distinct().OrderBy(y => y).ToArray());

                double weighted = 0, weight = 0, plain = 0; int plainN = 0;
                foreach (var (bk, qs) in perBooklet)
                {
                    if (!statsByBooklet.TryGetValue(bk, out var st)) continue;
                    var rates = st.Questions.Where(m => qs.Contains(m.QuestionNo)).Select(m => m.CorrectRate).ToList();
                    if (rates.Count == 0) continue;
                    var avg = rates.Average();
                    weighted += avg * st.StudentCount;
                    weight += st.StudentCount;
                    plain += avg; plainN++;
                }
                // Hiç öğrenci yoksa (ör. tüm öğrenciler girmedi) kitapçık ortalamalarının düz ortalaması
                var rate = weight > 0 ? weighted / weight : plainN > 0 ? plain / plainN : 0;
                var mainQs = perBooklet.TryGetValue(first, out var f) ? f : perBooklet.Values.FirstOrDefault() ?? Array.Empty<int>();
                return new OutcomeStatDto(o.Code, o.Description, mainQs, Math.Round(rate, 1), perBooklet);
            })
            .OrderBy(o => o.Code)
            .ToList();
    }

    private static List<BookletStatsDto> McBookletStats(Exam exam, List<ExamResult> present, Dictionary<int, OpticalRecord> recs)
    {
        var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
        if (keys.Count == 0) return new List<BookletStatsDto>();
        double ppq = Scoring.PointPerQuestion(exam.TotalPoints, exam.QuestionCount);
        var choiceKeys = ChoiceLettersFor(exam).Select(c => c.ToString()).Append("Boş").Append("Geçersiz").ToArray();

        // Her öğrenciyi kullanılan anahtarın kitapçığına göre grupla
        var groups = present
            .Where(r => r.OpticalRecordId != null && recs.ContainsKey(r.OpticalRecordId.Value))
            .Select(r => recs[r.OpticalRecordId!.Value])
            .GroupBy(rec => ExamService.KeyFor(keys, rec.Booklet).Booklet)
            .ToDictionary(g => g.Key, g => g.ToList());

        var list = new List<BookletStatsDto>();
        foreach (var key in keys.Values.OrderBy(k => k.Booklet))
        {
            var group = groups.TryGetValue(key.Booklet, out var g) ? g : new List<OpticalRecord>();
            var questions = new List<QuestionStatDto>();
            for (int q = 0; q < exam.QuestionCount; q++)
            {
                var choices = choiceKeys.ToDictionary(c => c, _ => 0);
                int correct = 0;
                foreach (var rec in group)
                {
                    char given = q < rec.Answers.Length ? rec.Answers[q] : ' ';
                    var label = given == ' ' ? "Boş" : Scoring.ValidChoices.Contains(given) ? given.ToString() : "Geçersiz";
                    choices[choices.ContainsKey(label) ? label : "Geçersiz"]++;
                    var k = key.Answers[q];
                    if (k == "*" || (given != ' ' && Scoring.ValidChoices.Contains(given) && k.Contains(given))) correct++;
                }
                double rate = group.Count == 0 ? 0 : Math.Round(100.0 * correct / group.Count, 1);
                questions.Add(new QuestionStatDto(q + 1, key.Answers[q] == "*" ? "Tümü" : key.Answers[q], rate, choices,
                    Math.Round(ppq, 2), Math.Round(ppq * rate / 100.0, 2)));
            }
            list.Add(new BookletStatsDto(key.Booklet, group.Count, questions));
        }
        return list;
    }

    private static BookletStatsDto OpenEndedStats(Exam exam, List<ExamResult> present)
    {
        var questions = new List<QuestionStatDto>();
        for (int q = 0; q < exam.QuestionCount; q++)
        {
            double max = q < exam.QuestionPoints.Length ? exam.QuestionPoints[q] : 0;
            var vals = present.Select(r => q < r.QuestionScores.Length ? r.QuestionScores[q] : 0).ToList();
            double avg = vals.Count == 0 ? 0 : vals.Average();
            double rate = max <= 0 ? 0 : Math.Round(100.0 * avg / max, 1);
            questions.Add(new QuestionStatDto(q + 1, "", rate, new Dictionary<string, int>(), max, Math.Round(avg, 2)));
        }
        return new BookletStatsDto("", present.Count, questions);
    }

    private static ReportStudentDto StudentDetail(Exam exam, ExamResult r, Dictionary<int, OpticalRecord> recs)
    {
        var answers = new List<StudentAnswerDto>();
        string? booklet = null;

        if (exam.Method == ExamMethod.MultipleChoice)
        {
            var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
            if (r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var rec) && keys.Count > 0)
            {
                booklet = rec.Booklet;
                var key = ExamService.KeyFor(keys, rec.Booklet);
                var ev = Scoring.Evaluate(rec.Answers, key.Answers);
                double ppq = Scoring.PointPerQuestion(exam.TotalPoints, exam.QuestionCount);
                for (int q = 0; q < exam.QuestionCount; q++)
                {
                    char given = q < rec.Answers.Length ? rec.Answers[q] : ' ';
                    var status = ev.PerQuestion[q] switch
                    {
                        AnswerStatus.Correct => "Doğru",
                        AnswerStatus.Wrong => "Yanlış",
                        _ => "Boş"
                    };
                    answers.Add(new StudentAnswerDto(q + 1, given == ' ' ? "" : given.ToString(),
                        key.Answers[q] == "*" ? "Tümü" : key.Answers[q], status,
                        ev.PerQuestion[q] == AnswerStatus.Correct ? Math.Round(ppq, 2) : 0, Math.Round(ppq, 2)));
                }
            }
        }
        else
        {
            for (int q = 0; q < exam.QuestionCount; q++)
            {
                double max = q < exam.QuestionPoints.Length ? exam.QuestionPoints[q] : 0;
                double got = q < r.QuestionScores.Length ? r.QuestionScores[q] : 0;
                answers.Add(new StudentAnswerDto(q + 1, "", "", got >= max ? "Tam" : got > 0 ? "Kısmi" : "Sıfır", got, max));
            }
        }

        return new ReportStudentDto(r.StudentNo, r.FullName, r.Absent, booklet, r.Correct, r.Wrong, r.Blank,
            r.FinalScore, answers);
    }

    // ------------------------------------------------------------------ Excel

    public static byte[] ToExcel(ReportDto report)
    {
        using var wb = new XLWorkbook();
        var e = report.Exam;
        var s = report.Summary;
        var examName = OpticalParser.ExamTypeName(e.Type);

        ExcelService.AddTable(wb, "Özet", new[] { "Bilgi", "Değer" }, new List<object?[]>
        {
            new object?[] { "Ders", $"{e.CourseCode} — {e.CourseName}" },
            new object?[] { "Akademik Yıl", e.AcademicYear },
            new object?[] { "Sınav", examName },
            new object?[] { "Sınava Giren", s.Count },
            new object?[] { "Girmeyen", report.AbsentCount },
            new object?[] { "Ortalama", s.Mean },
            new object?[] { "Medyan", s.Median },
            new object?[] { "Standart Sapma", s.StdDev },
            new object?[] { "En Düşük", s.Min },
            new object?[] { "En Yüksek", s.Max },
        });

        ExcelService.AddTable(wb, "Öğrenciler",
            new[] { "Öğrenci No", "Ad Soyad", "Kitapçık", "Doğru", "Yanlış", "Boş", "Not" },
            report.Students.Select(st => new object?[]
            {
                st.StudentNo, st.FullName, st.Booklet ?? "",
                st.Absent ? null : st.Correct, st.Absent ? null : st.Wrong, st.Absent ? null : st.Blank,
                st.Absent ? "G" : st.FinalScore
            }));

        foreach (var b in report.Booklets)
        {
            var name = b.Booklet.Length > 0 ? $"Soru Analizi ({b.Booklet})" : "Soru Analizi";
            if (e.Method == ExamMethod.MultipleChoice)
                ExcelService.AddTable(wb, name,
                    new[] { "Soru", "Doğru Cevap", "Doğru %" }.Concat(report.ChoiceLetters.Select(c => c.ToString())).Concat(new[] { "Boş", "Geçersiz" }).ToArray(),
                    b.Questions.Select(q => new object?[] { q.QuestionNo, q.CorrectAnswer, q.CorrectRate }
                        .Concat(report.ChoiceLetters.Select(c => (object?)q.Choices.GetValueOrDefault(c.ToString())))
                        .Concat(new object?[] { q.Choices.GetValueOrDefault("Boş"), q.Choices.GetValueOrDefault("Geçersiz") })
                        .ToArray()));
            else
                ExcelService.AddTable(wb, name,
                    new[] { "Soru", "Soru Puanı", "Ortalama Puan", "Başarı %" },
                    b.Questions.Select(q => new object?[] { q.QuestionNo, q.MaxPoints, q.AverageScore, q.CorrectRate }));
        }

        ExcelService.AddTable(wb, "Öğrenme Çıktıları",
            new[] { "Çıktı", "Açıklama", "Sorular", "Başarı %" },
            report.Outcomes.Select(o => new object?[] { o.Code, o.Description, string.Join(", ", o.Questions), o.SuccessRate }));

        return ExcelService.Save(wb);
    }
}
