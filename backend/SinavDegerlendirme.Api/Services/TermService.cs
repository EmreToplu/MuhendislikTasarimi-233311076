using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>Dönem değerlendirme: vize + final/bütünleme → dönem puanı → harf notu.</summary>
public class TermService
{
    private readonly AppDbContext _db;
    private readonly AuditService? _audit;
    public TermService(AppDbContext db, AuditService? audit = null) { _db = db; _audit = audit; }

    /// <summary>Ana sınav ve bağlı bileşenlerinin hepsi tamamlandı mı?</summary>
    private static bool Done(IEnumerable<Exam> exams, ExamType t)
    {
        var list = exams.ToList();
        return list.Any(e => e.Type == t && e.ParentType == null && ComponentMix.IsReady(e, list));
    }

    /// <summary>En az iki sınav: Vize + Final veya Vize + Bütünleme tamamlanmış olmalı.</summary>
    public static bool CanEvaluate(IEnumerable<Exam> exams)
        => Done(exams, ExamType.Vize) && (Done(exams, ExamType.Final) || Done(exams, ExamType.Butunleme));

    public async Task<List<GradeRange>> ActiveRangesAsync()
    {
        var scheme = await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive)
                     ?? await _db.GradingSchemes.Include(s => s.Ranges).FirstAsync();
        return scheme.Ranges.OrderByDescending(r => r.Min).ToList();
    }

    // ------------------------------------------------------------------ [SINAV] Plan, sürümlü kurallar, kesinleştirme

    /// <summary>Plana göre bileşen grupları ve bütünleme puanları (yalnızca tamamlanmış sınavlar).</summary>
    public static (List<TermGroupInput> Groups, List<TermExamScore>? Makeup) BuildInputs(IEnumerable<Exam> exams, IEnumerable<string> keys)
    {
        var all = exams.ToList();
        // Bir ana sınava bağlı bileşenler o sınavın notuna karışır (ComponentMix); ayrı grup olarak sayılmaz.
        var done = all.Where(e => e.ParentType == null && e.CompletedStep >= 5 && (!ComponentMix.IsMain(e.Type) || ComponentMix.IsReady(e, all))).ToList();
        static List<TermExamScore> Raw(Exam e) => e.Results.Select(r => new TermExamScore(r.StudentNo, r.FullName, r.FinalScore, r.Absent)).ToList();
        List<TermExamScore> Scores(Exam e) => !ComponentMix.IsMain(e.Type) ? Raw(e)
            : ComponentMix.Combine(Raw(e), ComponentMix.ComponentsOf(e, all).Select(c => (c.ParentWeight, (IReadOnlyList<TermExamScore>)Raw(c))).ToList());
        var groups = keys.Select(k => new TermGroupInput(k,
            done.Where(e => EvaluationPlans.KeyOf(e.Type) == k).OrderBy(e => e.Sequence).ThenBy(e => e.Id)
                .Select(e => (IReadOnlyList<TermExamScore>)Scores(e)).ToList())).ToList();
        var mk = done.FirstOrDefault(e => e.Type == ExamType.Butunleme);
        return (groups, mk == null ? null : Scores(mk));
    }

    /// <summary>Canlı hesap: verilen ağırlık, bütünleme kuralı ve harf aralıklarıyla (yalnızca saf mantık + sınav puanları).</summary>
    public static (List<TermRow> Rows, bool HasMakeup) ComputeRows(IEnumerable<Exam> exams, IReadOnlyDictionary<string, double> weights,
        MakeupRule rule, IReadOnlyList<GradeRange> ranges)
    {
        var (groups, makeup) = BuildInputs(exams, weights.Keys);
        return (TermCalculator.CalculatePlan(groups, weights, makeup, rule, ranges), makeup != null);
    }

    private static TermDto ToDto(IReadOnlyDictionary<string, double> weights, MakeupRule rule, bool hasMakeup, IEnumerable<GradeRange> ranges,
        List<TermRow> rows, bool custom)
    {
        var rangeList = ranges.OrderByDescending(r => r.Min).ToList();
        var rangeDtos = rangeList.Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList();
        var counts = rangeList.Select(r => new LetterCountDto(r.Letter, rows.Count(x => x.Letter == r.Letter))).ToList();
        var comps = EvaluationPlans.Components(weights).Select(c => new TermComponentDto(c.Key, c.Label, c.Weight)).ToList();
        return new TermDto(true, null, weights.GetValueOrDefault("Vize"), weights.GetValueOrDefault("Final"), rule, hasMakeup,
            rangeDtos, rows, counts, comps, CustomPlan: custom);
    }

    /// <summary>Dersin kayıtlı planı yoksa (ya da boşsa) null.</summary>
    public async Task<CourseEvaluationPlan?> PlanOfAsync(int courseId)
        => await _db.CourseEvaluationPlans.AsNoTracking().FirstOrDefaultAsync(p => p.CourseId == courseId);

    public async Task<TermResultSnapshot?> LatestSnapshotAsync(int courseId)
        => await _db.TermResultSnapshots.AsNoTracking().Where(s => s.CourseId == courseId)
            .OrderByDescending(s => s.FinalizedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync();

    /// <summary>Kesinleşmemiş (canlı) dönem sonucu: dersin yıl/dönemine yürürlükteki sürümlü kurallar ve ders planı kullanılır.</summary>
    public async Task<TermDto> BuildLiveAsync(Course course, List<Exam>? exams = null)
    {
        exams ??= await _db.Exams.Include(e => e.Results).Where(e => e.CourseId == course.Id).ToListAsync();
        var rules = await RuleService.ResolveAsync(_db, course.AcademicYear, course.Semester);
        var plan = await PlanOfAsync(course.Id);
        var planWeights = plan == null ? new Dictionary<string, double>() : EvaluationPlans.ParseWeights(plan.WeightsJson);
        bool custom = planWeights.Count > 0;
        var weights = custom ? planWeights : rules.Weights;
        var rule = plan?.MakeupRule ?? rules.Makeup;

        if (!EvaluationPlans.CanEvaluate(exams, weights))
        {
            var need = string.Join(", ", weights.Where(w => w.Value > 0).Select(w => w.Key == "Final" ? "Final (ya da Bütünleme)" : EvaluationPlans.Label(w.Key)));
            return new TermDto(false, $"Dönem değerlendirmesi için planda ağırlığı olan bileşenlerin ({need}) sınav girişlerinin tamamlanmış olması gerekir.",
                weights.GetValueOrDefault("Vize"), weights.GetValueOrDefault("Final"), rule, false,
                rules.Ranges.Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList(), new(), new(),
                EvaluationPlans.Components(weights).Select(c => new TermComponentDto(c.Key, c.Label, c.Weight)).ToList(), CustomPlan: custom);
        }

        var (rows, hasMakeup) = ComputeRows(exams, weights, rule, rules.Ranges);
        return ToDto(weights, rule, hasMakeup, rules.Ranges, rows, custom);
    }

    /// <summary>[RAPOR] Başkan/dekan bakışında dönem notları, tamamlanmış tüm sınavların raporu gönderilmeden hesaplanmaz.</summary>
    public const string UnreleasedReason = "Dönem değerlendirmesi, öğretim elemanı sınav raporlarını ve ardından dönem değerlendirmesi raporunu gönderdikten sonra görüntülenir.";

    /// <summary>reviewerView: başkan/dekan bakışı (dersi vermeyen). Öğretim elemanının bakışı değişmez.</summary>
    public async Task<TermDto> BuildAsync(Course course, bool reviewerView = false)
    {
        var exams = await _db.Exams.Include(e => e.Results).Where(e => e.CourseId == course.Id).ToListAsync();
        if (reviewerView && (!ReportFlow.TermReleased(course.TermReportStatus) || exams.Any(e => e.CompletedStep >= 5 && !ReportFlow.IsReleased(e.ReportStatus))))
            return new TermDto(false, UnreleasedReason, 0, 0, default, false, new(), new(), new());
        var snap = await LatestSnapshotAsync(course.Id);
        var plan = snap == null ? null : TermSnapshots.DeserializePlan(snap.PlanJson);
        if (snap == null || plan == null) return await BuildLiveAsync(course, exams);

        // Kesinleşmiş sonuç: plan, aralıklar ve öğrenci sonuçları snapshot'tan okunur; yeni ayarlar etkilemez.
        var rows = TermSnapshots.DeserializeRows(snap.ResultsJson);
        var ranges = plan.Ranges.Select(r => new GradeRange { Letter = r.Letter, Min = r.Min, Max = r.Max, Description = r.Description, Coefficient = r.Coefficient }).ToList();
        var dto = ToDto(plan.Weights, plan.MakeupRule, plan.HasMakeup, ranges, rows, false);

        // Kesinleştirmeden sonra not değişikliği oldu mu? Aynı plan/aralıklarla canlı hesaplanıp karşılaştırılır.
        var (live, _) = ComputeRows(exams, plan.Weights, plan.MakeupRule, ranges);
        var diffs = TermSnapshots.Differences(rows, live);
        var latestPlan = await PlanOfAsync(course.Id);
        return dto with
        {
            Finalized = true, FinalizedAt = snap.FinalizedAt, FinalizedBy = snap.FinalizedBy, FinalizeReason = snap.Reason,
            Stale = diffs.Count > 0, StaleCount = diffs.Count, CustomPlan = latestPlan != null,
        };
    }

    /// <summary>
    /// Dönem notlarını kesinleştirir: kullanılan plan/aralıklar ve öğrenci sonuçları saklanır. Daha önce kesinleştirilmişse
    /// (yeniden kesinleştirme) gerekçe zorunludur; eski anlık görüntüler silinmez.
    /// </summary>
    public async Task<TermDto> FinalizeAsync(Course course, string? reason, string by)
    {
        var live = await BuildLiveAsync(course);
        if (!live.Available) throw ApiException.BadRequest(live.Reason ?? "Dönem değerlendirmesi henüz açılamaz.");
        bool again = await _db.TermResultSnapshots.AnyAsync(s => s.CourseId == course.Id);
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (again && reason == null)
            throw new ApiException(400, "Dönem notları daha önce kesinleştirilmiş; yeniden kesinleştirmek için gerekçe yazmalısınız.") { Code = "REASON_REQUIRED" };

        var weights = live.Components!.ToDictionary(c => c.Key, c => c.Weight);
        var plan = new TermPlanSnapshot(course.AcademicYear, course.Semester, weights, live.MakeupRule,
            live.Ranges.Select(r => new RangeJson(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList(),
            live.Components!.Select(c => new PlanComponent(c.Key, c.Label, c.Weight)).ToList(), live.HasMakeup);
        if (_audit != null)
            await _audit.LogAsync(again ? "TermRefinalized" : "TermFinalized", "Course", course.Id.ToString(), null,
                new { course.Code, course.AcademicYear, course.Semester, Students = live.Rows.Count }, reason, course.DepartmentId);
        _db.TermResultSnapshots.Add(new TermResultSnapshot
        {
            CourseId = course.Id, PlanJson = TermSnapshots.SerializePlan(plan), ResultsJson = TermSnapshots.SerializeRows(live.Rows),
            FinalizedAt = DateTime.UtcNow, FinalizedBy = by, Reason = reason,
        });
        await _db.SaveChangesAsync();
        return await BuildAsync(course);
    }

    /// <summary>
    /// Excel: Öğrenci No | Ad Soyad | bileşen puanları (plana göre) | [Bütünleme] | Dönem Puanı | Harf | Geçti/Kaldı.
    /// Sınava girmeyen öğrenci için "G" yazılır. Kesinleşmiş derste değerler snapshot'tan gelir (TermDto zaten snapshot'tır).
    /// </summary>
    public static byte[] ToExcel(Course course, TermDto term)
    {
        using var wb = new XLWorkbook();
        var comps = term.Components is { Count: > 0 } ? term.Components
            : new List<TermComponentDto> { new("Vize", "Vize", term.MidtermWeight), new("Final", "Final", term.FinalWeight) };
        var failing = term.Ranges.Where(r => r.Coefficient <= 0).Select(r => r.Letter).ToHashSet();

        var headers = new List<string> { "Öğrenci No", "Ad Soyad" };
        foreach (var c in comps) headers.Add($"{c.Label} (%{c.Weight:0.##})");
        if (term.HasMakeup && comps.Any(c => c.Key == "Final")) headers.Add("Bütünleme (Puan)");
        headers.Add("Dönem Puanı");
        headers.Add("Harf");
        headers.Add("Durum");

        static object? Cell(double? score, bool absent) => absent ? "G" : score;

        var rows = term.Rows.Select(r =>
        {
            var cells = new List<object?> { r.StudentNo, r.FullName };
            foreach (var c in comps)
            {
                if (r.Components != null && r.Components.TryGetValue(c.Key, out var tc)) cells.Add(!tc.Registered ? null : Cell(tc.Score is { } v ? Math.Round(v, 2) : null, tc.Absent));
                else cells.Add(c.Key == "Vize" ? Cell(r.Midterm, r.MidtermAbsent) : c.Key == "Final" ? Cell(r.Final, r.FinalAbsent) : null);
            }
            if (term.HasMakeup && comps.Any(c => c.Key == "Final")) cells.Add(Cell(r.Makeup, r.MakeupAbsent));
            cells.Add(r.TermScore);
            cells.Add(r.Letter ?? "");
            cells.Add(r.TermScore == null || r.Letter == null ? "" : failing.Contains(r.Letter) ? "Kaldı" : "Geçti");
            return cells.ToArray();
        });

        var ws = ExcelService.AddTable(wb, "Dönem Notları", headers, rows);
        // Harf notu başlığına not aralıklarını açıklama olarak ekle (fareyle üzerine gelince görünür)
        var letterHeader = ws.Cell(1, headers.IndexOf("Harf") + 1);
        letterHeader.GetComment().AddText(string.Join("\n", term.Ranges.Select(r => $"{r.Letter} = {r.Min}–{r.Max} {r.Description}")));

        ExcelService.AddTable(wb, "Not Aralıkları", new[] { "Harf", "Alt", "Üst", "Açıklama", "Katsayı" },
            term.Ranges.Select(r => new object?[] { r.Letter, r.Min, r.Max, r.Description, r.Coefficient }));

        var info = new List<object?[]>
        {
            new object?[] { "Ders", $"{course.Code} — {course.Name}" },
            new object?[] { "Akademik Yıl", course.AcademicYear },
        };
        foreach (var c in comps) info.Add(new object?[] { $"{c.Label} Ağırlığı (%)", c.Weight });
        info.Add(new object?[] { "Bütünleme Kuralı", term.MakeupRule == MakeupRule.MakeupReplacesFinal ? "Bütünleme esas alınır" : "Final ve bütünlemeden yüksek olan alınır" });
        info.Add(new object?[] { "Durum", term.Finalized ? $"Kesinleşti ({term.FinalizedAt:dd.MM.yyyy HH:mm} · {term.FinalizedBy})" : "Kesinleşmedi (canlı hesap)" });
        if (term.Finalized && term.Stale) info.Add(new object?[] { "Uyarı", "Kesinleştirmeden sonra not değişikliği yapıldı; bu çıktı kesinleşmiş sonuçları gösterir." });
        ExcelService.AddTable(wb, "Bilgi", new[] { "Bilgi", "Değer" }, info);

        return ExcelService.Save(wb);
    }
}
