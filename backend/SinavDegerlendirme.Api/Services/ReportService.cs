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
    /// <summary>Raporda doğru cevap gösterimi: "*" → "Tümü" (herkese doğru), "-" → "İptal" (değerlendirme dışı).</summary>
    public static string KeyLabel(string k) => k == "*" ? "Tümü" : k == Scoring.RemovedKey ? "İptal" : k;

    private readonly AppDbContext _db;
    public ReportService(AppDbContext db) => _db = db;

    /// <summary>Sınavda gerçekten kullanılan şıklar (öğrenci cevapları + cevap anahtarı; en fazla A–H).</summary>
    public static string ChoiceLettersFor(Exam exam) => Scoring.ChoiceLetters(Scoring.DetectChoiceCount(
        exam.OpticalRecords.Select(r => r.Answers).Concat(exam.AnswerKeys.SelectMany(k => k.Answers.Where(a => a != "*")))));

    public async Task<ReportDto> BuildAsync(Exam exam)
    {
        if (exam.CompletedStep < 5)
            throw ApiException.BadRequest("Rapor, sınav girişinin 5 adımı tamamlandıktan sonra açılır.");

        // [YZ] Rapor, sınavın bağlı olduğu çıktı sürümünü gösterir: etkin sürümler + bu sınavda onaylı bağlantısı olan eski sürümler
        var allOutcomes = await _db.LearningOutcomes.Where(o => o.CourseCode == exam.Course.Code).ToListAsync();
        var linkedIds = exam.QuestionOutcomes.Where(q => q.ApprovedAt != null).Select(q => q.LearningOutcomeId).ToHashSet();
        // [KABUL] Sınav eski bir çıktı sürümüne bağlıysa, aynı kodun sonradan açılan (Bologna) yeni sürümü bu sınavın raporuna girmez;
        // böylece tamamlanmış/arşivdeki sınavın raporu Bologna güncellemesinden sonra da aynı kalır.
        var supersededCodes = allOutcomes.Where(o => !o.IsActive && linkedIds.Contains(o.Id)).Select(o => o.Code).ToHashSet();
        var outcomes = allOutcomes.Where(o => linkedIds.Contains(o.Id) || (o.IsActive && !supersededCodes.Contains(o.Code))).ToDictionary(o => o.Id);
        var settings = await _db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
        var recs = exam.OpticalRecords.ToDictionary(r => r.Id);
        var present = exam.Results.Where(r => !r.Absent).ToList();
        var scores = present.Select(r => r.FinalScore).ToList();

        var booklets = ExamService.UsesOptical(exam)
            ? McBookletStats(exam, present, recs)
            : new List<BookletStatsDto> { OpenEndedStats(exam, present) };

        // [SINAV] Karma: açık uçlu sorular ayrı raporlanır; öğrenme çıktısı hesabı için her kitapçığa eklenir
        BookletStatsDto? openPart = exam.Method == ExamMethod.Mixed ? OpenEndedStats(exam, present) : null;
        var outcomeBooklets = openPart == null ? booklets
            : booklets.Select(b => b with { Questions = b.Questions.Concat(openPart.Questions).ToList() }).ToList();
        var outcomeStats = OutcomeStats(exam, outcomeBooklets, outcomes);
        var (all, allNotes, allMissing) = CombinedStats(booklets, exam.GetBookletLinks(), exam.GetBookletOptionMaps());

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
        var ex = ExemplarPicker.PickMany(present.Select(r => (r.StudentNo, r.FinalScore)).ToList(),
            exam.ReportExemplarHigh, exam.ReportExemplarMid, exam.ReportExemplarLow);
        var codes = outcomeStats.Select(o => o.Code).ToHashSet();

        var dto = new ReportDto(
            ExamService.ToDto(exam),
            Statistics.Summarize(scores),
            exam.Results.Count - present.Count,
            Statistics.Histogram(scores),
            booklets,
            outcomeStats,
            students,
            ExamService.UsesOptical(exam) ? ChoiceLettersFor(exam) : "",
            all, allNotes, allMissing, AnalysisOf(exam),
            openPart?.Questions, ExamService.PointWarnings(exam),
            (await _db.ImprovementSuggestions.Where(x => x.ExamId == exam.Id).OrderBy(x => x.Id).ToListAsync())
                .Select(ExamAnalysisService.ToDto).ToList(),
            exam.InstructorEvaluation,
            exam.Course.OutcomeThreshold ?? settings?.OutcomeThreshold ?? 60,
            settings?.AiEnabled ?? true,
            classResult, new ExemplarsDto(ex.High.FirstOrDefault(), ex.Mid.FirstOrDefault(), ex.Low.FirstOrDefault(),
                ex.High, ex.Mid, ex.Low, exam.ReportExemplarHigh, exam.ReportExemplarMid, exam.ReportExemplarLow),
            ReportAnalytics.OutcomeExtras(exam, outcomeStats, booklets, present.Count),
            outcomes.Values.Where(o => !codes.Contains(o.Code)).OrderBy(o => o.Code).Select(o => new UnmeasuredOutcomeDto(o.Code, o.Description)).ToList());
        return dto with { EvaluationFacts = EvaluationFacts.Build(dto, ExamService.UsesOptical(exam)) };
    }

    /// <summary>Aktif harf notu aralıkları (sınıf analizi: geçme eşiği ve harf dağılımı).</summary>
    private async Task<List<GradeRange>> ActiveRangesAsync()
    {
        var scheme = await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive)
                     ?? await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync();
        return scheme?.Ranges.OrderByDescending(r => r.Min).ToList() ?? new List<GradeRange>();
    }

    public static ExamAnalysisDto? AnalysisOf(Exam exam)
    {
        if (exam.AiGeneratedAt is not { } at) return null;
        var sec = SinavDegerlendirme.Api.Logic.ExamEvaluation.Read(exam.EvaluationJson, exam.AiSummary, exam.AiAction);
        if (sec.IsEmpty) return null;
        var src = SinavDegerlendirme.Api.Logic.ExamEvaluation.SourceOf(exam.EvaluationSource, exam.AiEdited, true);
        return new ExamAnalysisDto(sec.GenelBasari, sec.IyilestirmeOnerileri, at, exam.UpdatedAt > at.AddSeconds(1), src != "ai",
            src == "manual" ? null : exam.AiModel, null, sec, src);
    }

    /// <summary>
    /// "Tümü": ilk kitapçığın (A) soru sırasıyla tüm öğrenciler. Diğer kitapçıktaki karşılık soru, Sınav ile Otomatik
    /// Eşleştir'den kaydedilen karşılıklardan bulunur; oranlar kitapçıkların öğrenci sayısıyla ağırlıklandırılır,
    /// şık sayıları toplanır. Kitapçıklarda şık sırası farklı olabilir: diğer kitapçığın şıkları kaydedilen şık karşılıklarıyla
    /// ilk kitapçığın harflerine çevrilir (karşılık yoksa aynı harf). Karşılığı hiç bilinmeyen kitapçık katılmaz.
    /// </summary>
    public static (BookletStatsDto? All, List<string> Notes, List<int> Missing) CombinedStats(
        List<BookletStatsDto> booklets, Dictionary<string, Dictionary<int, int>> links,
        Dictionary<string, Dictionary<int, string>>? optionMaps = null)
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
                {
                    string? map = optionMaps != null && optionMaps.TryGetValue(b.Booklet, out var om) && om.TryGetValue(st.QuestionNo, out var m) ? m : null;
                    parts.Add((map == null ? st : st with { Choices = RemapChoices(st.Choices, map) }, b.StudentCount));
                }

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

    /// <summary>Diğer kitapçığın şık sayılarını ilk kitapçığın harflerine çevirir ("CADB": A→C, B→A …; "?" ya da eksikse aynı harf).</summary>
    public static Dictionary<string, int> RemapChoices(Dictionary<string, int> choices, string map)
    {
        var res = new Dictionary<string, int>();
        foreach (var (k, v) in choices)
        {
            var key = k;
            if (k.Length == 1 && k[0] is >= 'A' and <= 'H' && k[0] - 'A' < map.Length && map[k[0] - 'A'] != '?')
                key = map[k[0] - 'A'].ToString();
            res[key] = res.GetValueOrDefault(key) + v;
        }
        return res;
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
    /// [YZ] Öğrenme çıktısı başarısı (<see cref="OutcomeCalculator"/>): Σ(soru puanı × ağırlık × soru başarı oranı) / Σ(soru puanı × ağırlık).
    /// Her kitapçık kendi eşleştirmesiyle hesaplanır, kitapçıklar öğrenci sayısıyla ağırlıklandırılır. Yalnızca onaylı bağlantılar sayılır.
    /// Hiç ölçülmeyen etkin çıktı "NotMeasured", ilişkili öğrenci &lt; 5 ise "InsufficientData".
    /// </summary>
    public static List<OutcomeStatDto> OutcomeStats(Exam exam, List<BookletStatsDto> booklets, Dictionary<int, LearningOutcome> outcomes)
    {
        string Norm(string b) => string.IsNullOrEmpty(b) ? "A" : b;
        var statsByBooklet = booklets.ToDictionary(b => Norm(b.Booklet));
        var first = booklets.Count > 0 ? Norm(booklets[0].Booklet) : "A";
        var infos = booklets.Select(b => new OutcomeBookletInfo(Norm(b.Booklet), b.StudentCount)).ToList();
        var approved = exam.QuestionOutcomes.Where(q => q.ApprovedAt != null).ToList();

        var list = new List<OutcomeStatDto>();
        foreach (var o in outcomes.Values.OrderBy(o => o.Code, StringComparer.Ordinal).ThenBy(o => o.Version))
        {
            var links = approved.Where(q => q.LearningOutcomeId == o.Id).ToList();
            if (!o.IsActive && links.Count == 0) continue;

            var inputs = new List<OutcomeQuestionInput>();
            foreach (var l in links)
                if (statsByBooklet.TryGetValue(l.Booklet, out var st) && st.Questions.FirstOrDefault(m => m.QuestionNo == l.QuestionNo) is { } q)
                    inputs.Add(new OutcomeQuestionInput(l.Booklet, l.QuestionNo, l.Relation, l.Weight, q.MaxPoints, q.CorrectRate, l.Priority));
            var calc = OutcomeCalculator.Calculate(inputs, infos);

            var perBooklet = links.GroupBy(x => x.Booklet).OrderBy(x => x.Key)
                .ToDictionary(x => x.Key, x => x.Select(y => y.QuestionNo).Distinct().OrderBy(y => y).ToArray());
            // [YZ] her kitapçıkta soru sırasıyla öncelik (1/2/3)
            var perBookletPri = perBooklet.ToDictionary(kv => kv.Key, kv => kv.Value
                .Select(n => links.Where(y => y.Booklet == kv.Key && y.QuestionNo == n).Min(y => y.Priority)).ToArray());
            var mainQs = perBooklet.TryGetValue(first, out var f) ? f : perBooklet.Values.FirstOrDefault() ?? Array.Empty<int>();
            list.Add(new OutcomeStatDto(o.Code, o.Description, mainQs, calc.SuccessRate ?? 0, perBooklet,
                o.Id, o.Version, o.IsActive, calc.Status.ToString(), calc.MeasuringQuestionCount, calc.TotalPoints,
                calc.RelatedStudentCount, calc.Rows, perBookletPri));
        }
        return list;
    }

    private static List<BookletStatsDto> McBookletStats(Exam exam, List<ExamResult> present, Dictionary<int, OpticalRecord> recs)
    {
        var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
        if (keys.Count == 0) return new List<BookletStatsDto>();
        int mcCount = ExamService.McCount(exam);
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
            var pts = Scoring.ApplyRemoved(ExamService.BookletPointsOf(exam, key.Booklet, out _), key.Answers); // [SINAV] soru başına puan (iptal sorular 0)
            for (int q = 0; q < mcCount; q++)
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
                double ppq = q < pts.Length ? pts[q] : 0;
                questions.Add(new QuestionStatDto(q + 1, KeyLabel(key.Answers[q]), rate, choices,
                    Math.Round(ppq, 2), Math.Round(ppq * rate / 100.0, 2)));
            }
            list.Add(new BookletStatsDto(key.Booklet, group.Count, questions));
        }
        return list;
    }

    /// <summary>Açık uçlu soruların puan istatistikleri. Karmada soru numaraları çoktan seçmeli sorulardan sonra devam eder.</summary>
    private static BookletStatsDto OpenEndedStats(Exam exam, List<ExamResult> present)
    {
        var questions = new List<QuestionStatDto>();
        var pts = ExamService.OpenPoints(exam);
        int offset = exam.Method == ExamMethod.Mixed ? ExamService.McCount(exam) : 0;
        for (int q = 0; q < ExamService.OpenCount(exam); q++)
        {
            double max = q < pts.Length ? pts[q] : 0;
            var vals = present.Select(r => q < r.QuestionScores.Length ? r.QuestionScores[q] : 0).ToList();
            double avg = vals.Count == 0 ? 0 : vals.Average();
            double rate = max <= 0 ? 0 : Math.Round(100.0 * avg / max, 1);
            questions.Add(new QuestionStatDto(offset + q + 1, "", rate, new Dictionary<string, int>(), max, Math.Round(avg, 2)));
        }
        return new BookletStatsDto("", present.Count, questions);
    }

    private static ReportStudentDto StudentDetail(Exam exam, ExamResult r, Dictionary<int, OpticalRecord> recs)
    {
        var answers = new List<StudentAnswerDto>();
        string? booklet = null;

        if (ExamService.UsesOptical(exam))
        {
            var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
            if (r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var rec) && keys.Count > 0)
            {
                booklet = rec.Booklet;
                var key = ExamService.KeyFor(keys, rec.Booklet);
                var ev = Scoring.Evaluate(rec.Answers, key.Answers);
                var pts = Scoring.ApplyRemoved(ExamService.BookletPointsOf(exam, key.Booklet, out _), key.Answers);
                for (int q = 0; q < ExamService.McCount(exam); q++)
                {
                    char given = q < rec.Answers.Length ? rec.Answers[q] : ' ';
                    var status = ev.PerQuestion[q] switch
                    {
                        AnswerStatus.Correct => "Doğru",
                        AnswerStatus.Wrong => "Yanlış",
                        AnswerStatus.Removed => "İptal",
                        _ => "Boş"
                    };
                    double ppq = q < pts.Length ? pts[q] : 0;
                    answers.Add(new StudentAnswerDto(q + 1, given == ' ' ? "" : given.ToString(),
                        KeyLabel(key.Answers[q]), status,
                        ev.PerQuestion[q] == AnswerStatus.Correct ? Math.Round(ppq, 2) : 0, Math.Round(ppq, 2)));
                }
            }
        }
        if (exam.Method != ExamMethod.MultipleChoice)
        {
            // Açık uçlu (ve karmada kalan) sorular: soru soru elle verilen puanlar
            var pts = ExamService.OpenPoints(exam);
            int offset = exam.Method == ExamMethod.Mixed ? ExamService.McCount(exam) : 0;
            for (int q = 0; q < ExamService.OpenCount(exam); q++)
            {
                double max = q < pts.Length ? pts[q] : 0;
                double got = q < r.QuestionScores.Length ? r.QuestionScores[q] : 0;
                answers.Add(new StudentAnswerDto(offset + q + 1, "", "", got >= max ? "Tam" : got > 0 ? "Kısmi" : "Sıfır", got, max));
            }
        }

        return new ReportStudentDto(r.StudentNo, r.FullName, r.Absent, booklet, r.Correct, r.Wrong, r.Blank,
            r.FinalScore, answers);
    }

    // ------------------------------------------------------------------ Excel

    /// <summary>"Ölçülmedi" / "Yetersiz veri" / başarı yüzdesi (rapor ekranı ve Excel için ortak).</summary>
    public static object OutcomeStatusText(OutcomeStatDto o) => o.Status switch
    {
        "NotMeasured" => "Ölçülmedi",
        "InsufficientData" => $"Yetersiz veri (%{o.SuccessRate:0.#})",
        _ => o.SuccessRate,
    };

    public static byte[] ToExcel(ReportDto report)
    {
        using var wb = new XLWorkbook();
        var e = report.Exam;
        var s = report.Summary;
        var examName = string.IsNullOrWhiteSpace(e.Title) ? OpticalParser.ExamTypeName(e.Type) : e.Title!; // [SINAV] bileşen adı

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
            if (e.Method != ExamMethod.OpenEnded)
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
            new[] { "Çıktı", "Sürüm", "Açıklama", "Sorular", "Ölçen Soru", "Toplam Puan", "Başarı %", "İlişkili Öğrenci" },
            report.Outcomes.Select(o => new object?[] { o.Code, o.Version, o.Description, Reports.ReportBuilders.OutcomeQuestions(report.Booklets.Count, o), o.MeasuringQuestions, o.TotalPoints,
                OutcomeStatusText(o), o.RelatedStudents })); // [YZ] aynı hesaptan (OutcomeCalculator)

        return ExcelService.Save(wb);
    }
}
