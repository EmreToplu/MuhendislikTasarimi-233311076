using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR2] Dönem değerlendirme raporu ve önceki dönemlerle karşılaştırma. Birleşik sonuçlar TermService'in ekrana verdiği
/// aynı TermDto'dan (kesinleşmişse snapshot'tan) gelir; çıktı başarısı ReportService.OutcomeStats'tan (sınav başına) alınıp
/// <see cref="Rapor2Logic.CombineOutcomes"/> ile puan ağırlıklı birleştirilir. Kesinleştirmede çıktı sonuçları da saklanır.
/// </summary>
public class TermReportService
{
    private readonly AppDbContext _db;
    private readonly TermService _term;
    private readonly ReportService _reports;
    private readonly CourseAccessService _access;

    public TermReportService(AppDbContext db, TermService term, ReportService reports, CourseAccessService access)
    {
        _db = db;
        _term = term;
        _reports = reports;
        _access = access;
    }

    public static List<GradeRange> ToRanges(IEnumerable<GradeRangeDto> ranges)
        => ranges.Select(r => new GradeRange { Letter = r.Letter, Min = r.Min, Max = r.Max, Description = r.Description, Coefficient = r.Coefficient }).ToList();

    public static TermSummaryDto ToDto(TermSummaryResult s) => new(s.Total, s.Graded, s.Average, s.Min, s.Max, s.Passed, s.Failed, s.PassRate, s.FailRate);

    public async Task<double> ThresholdAsync(Course course)
    {
        var settings = await _db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
        return course.OutcomeThreshold ?? settings?.OutcomeThreshold ?? 60;
    }

    public async Task<string> InstructorsAsync(int courseId)
    {
        var users = await _db.CourseInstructors.Where(ci => ci.CourseId == courseId).Select(ci => ci.User).ToListAsync();
        return string.Join(", ", users.OrderBy(u => u.FullName).Select(u => u.DisplayName));
    }

    // ------------------------------------------------------------------ çıktılar

    /// <summary>Dersin tamamlanmış sınavlarından canlı hesaplanan, puan ağırlıklı birleşik çıktı başarısı.</summary>
    public async Task<List<CombinedOutcome>> LiveOutcomesAsync(Course course, bool releasedOnly = false)
    {
        // [RAPOR] releasedOnly (başkan/dekan bakışı): Taslak sınavlar çıktı başarısına katılmaz
        var exams = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course))
            .Where(e => e.CourseId == course.Id && e.CompletedStep >= 5 && (!releasedOnly || e.ReportStatus != ReportStatus.Draft)).OrderBy(e => e.Type).ThenBy(e => e.Sequence).ToListAsync();
        var validFrom = await _db.LearningOutcomes.AsNoTracking().Where(o => o.CourseCode == course.Code).ToDictionaryAsync(o => o.Id, o => o.ValidFrom);
        var inputs = new List<ExamOutcomeInput>();
        foreach (var e in exams)
        {
            var rep = await _reports.BuildAsync(e);
            inputs.AddRange(rep.Outcomes.Select(o => new ExamOutcomeInput(o.Code, o.Description, o.Version, o.IsActive,
                validFrom.TryGetValue(o.OutcomeId, out var vf) ? vf : null, o.Status, o.SuccessRate, o.TotalPoints, o.RelatedStudents, o.MeasuringQuestions)));
        }
        return Rapor2Logic.CombineOutcomes(inputs);
    }

    /// <summary>Kesinleşmiş dönemde kayıtlı (snapshot) çıktı sonuçları; kayıt yoksa (eski kesinleştirme) canlı hesap.</summary>
    public async Task<(List<CombinedOutcome> Outcomes, bool FromSnapshot)> OutcomesAsync(Course course, bool releasedOnly = false)
    {
        // [RAPOR] Taslak sınav varken başkan/dekan bakışında kayıtlı (kesinleşmiş) sonuç kullanılmaz; yalnızca gönderilmiş sınavlardan canlı hesap
        bool hasDraft = releasedOnly && await _db.Exams.AnyAsync(e => e.CourseId == course.Id && e.CompletedStep >= 5 && e.ReportStatus == ReportStatus.Draft);
        var snap = hasDraft ? null : await _term.LatestSnapshotAsync(course.Id);
        if (snap != null && !string.IsNullOrWhiteSpace(snap.OutcomesJson))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<List<CombinedOutcome>>(snap.OutcomesJson);
                if (saved != null) return (saved, true);
            }
            catch (JsonException) { /* bozuk kayıt: canlı hesapla */ }
        }
        return (await LiveOutcomesAsync(course, releasedOnly), false);
    }

    /// <summary>Kesinleştirme sonrası: en son snapshot'a dönem sonu çıktı sonuçlarını yazar (hata kesinleştirmeyi bozmaz).</summary>
    public async Task StoreOutcomesAsync(Course course)
    {
        var snap = await _db.TermResultSnapshots.Where(s => s.CourseId == course.Id).OrderByDescending(s => s.FinalizedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync();
        if (snap == null) return;
        snap.OutcomesJson = JsonSerializer.Serialize(await LiveOutcomesAsync(course));
        await _db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ dönem raporu

    public async Task<TermReportDto> BuildAsync(Course course, ClaimsPrincipal user)
    {
        bool rv = await _access.IsReviewerViewAsync(user, course.Id);   // [RAPOR] başkan/dekan: Taslak sınavlar katılmaz
        var term = await _term.BuildAsync(course, rv);
        if (!term.Available) throw ApiException.BadRequest(term.Reason ?? "Dönem değerlendirmesi henüz açılmadı.");
        var ranges = ToRanges(term.Ranges);
        var summary = ToDto(Rapor2Logic.Summarize(term.Rows, ranges));
        var (outcomes, fromSnap) = await OutcomesAsync(course, rv);
        double threshold = await ThresholdAsync(course);
        var outcomeDtos = outcomes.Select(o => new TermOutcomeDto(o.Code, o.Description, o.Version, o.Rate, o.Status, o.ExamCount, o.TotalPoints,
            o.RelatedStudents, o.MeasuringQuestions, o.Status == nameof(OutcomeStatus.Ok) && o.Rate is { } r && r < threshold)).ToList();
        var comparison = await ComparisonAsync(course, user, term, outcomes, threshold);
        var examCounts = await _db.Exams.Where(e => e.CourseId == course.Id && (!rv || e.ReportStatus != ReportStatus.Draft)).Select(e => e.CompletedStep).ToListAsync();
        // [RAPOR] rol bazlı kırpma: öğrenci notları yalnızca dersi verenlere, DÖÇ ayrıntısı dekanlığa gösterilmez
        var viewer = await _access.ViewerAsync(user, course.Id);
        if (!ReportAccess.StudentLevel(viewer)) term = term with { Rows = new() };
        if (!ReportAccess.OutcomeLevel(viewer))
        {
            outcomeDtos = new();
            comparison = comparison with { Outcomes = new(), Changes = new() };
        }
        return new TermReportDto(course.Id, course.Code, course.Name, course.AcademicYear, course.Semester, course.Department,
            await InstructorsAsync(course.Id), DateTime.Now, term, summary, outcomeDtos, threshold, fromSnap,
            examCounts.Count(s => s >= 5), examCounts.Count, comparison, viewer.ToString());
    }

    // ------------------------------------------------------------------ karşılaştırma

    private static string TermLabel(Course c) => $"{c.AcademicYear} {ReportBuilders.SemesterName(c.Semester)}";

    public async Task<ComparisonDto> ComparisonAsync(Course course, ClaimsPrincipal user, TermDto? currentTerm = null,
        List<CombinedOutcome>? currentOutcomes = null, double? threshold = null)
    {
        threshold ??= await ThresholdAsync(course);
        int now = Rapor2Logic.TermOrder(course.AcademicYear, course.Semester);
        var others = await _db.Courses.AsNoTracking().Where(c => c.Code == course.Code && c.Id != course.Id).ToListAsync();
        var columns = new List<(Course C, bool Current)> { (course, true) };
        foreach (var c in others.Where(c => Rapor2Logic.TermOrder(c.AcademicYear, c.Semester) < now))
            if (await _access.CanViewAsync(user, c.Id)) columns.Add((c, false));
        columns = columns.OrderBy(x => Rapor2Logic.TermOrder(x.C.AcademicYear, x.C.Semester)).ToList();

        var terms = new List<ComparisonTermDto>();
        var perCourse = new List<(Course C, bool Current, List<CombinedOutcome> Outcomes)>();
        foreach (var (c, isCurrent) in columns)
        {
            TermDto t;
            List<CombinedOutcome> oc;
            if (isCurrent && currentTerm != null && currentOutcomes != null) { t = currentTerm; oc = currentOutcomes; }
            else
            {
                bool rvC = await _access.IsReviewerViewAsync(user, c.Id);   // [RAPOR]
                t = await _term.BuildAsync(c, rvC); oc = (await OutcomesAsync(c, rvC)).Outcomes;
            }

            bool hasOutcomes = oc.Any(o => o.Status != nameof(OutcomeStatus.NotMeasured));
            if (!isCurrent && !t.Available && !hasOutcomes) continue; // karşılaştıracak veri yok

            double? avg = null, pass = null;
            int students = 0;
            var letters = new List<ComparisonLetterDto>();
            if (t.Available)
            {
                var ranges = ToRanges(t.Ranges);
                var s = Rapor2Logic.Summarize(t.Rows, ranges);
                avg = s.Average; pass = s.PassRate; students = s.Graded;
                letters = Rapor2Logic.LetterDistribution(t.Rows, ranges).Select(l => new ComparisonLetterDto(l.Letter, l.Count, l.Rate, l.Failing)).ToList();
            }
            terms.Add(new ComparisonTermDto(c.Id, c.AcademicYear, c.Semester, TermLabel(c), isCurrent, t.Finalized, students, avg, pass, letters));
            perCourse.Add((c, isCurrent, oc));
        }

        // Harf sırası: en yüksek alt sınırdan başlayarak (yeni dönemin aralıkları önce gelir)
        var letterOrder = new List<string>();
        foreach (var t in terms.AsEnumerable().Reverse())
            foreach (var l in t.Letters) if (!letterOrder.Contains(l.Letter)) letterOrder.Add(l.Letter);

        // Çıktı satırları
        var codes = perCourse.SelectMany(p => p.Outcomes).Select(o => o.Code).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var defs = new List<TermOutcomeDefinition>();
        for (int i = 0; i < perCourse.Count; i++)
            foreach (var o in perCourse[i].Outcomes.Where(o => o.Status != nameof(OutcomeStatus.NotMeasured)))
                defs.Add(new TermOutcomeDefinition(i, terms[i].Label, o.Code, o.Version, o.Description, o.ValidFrom));
        var changes = Rapor2Logic.DetectChanges(defs);

        var rows = new List<ComparisonOutcomeDto>();
        foreach (var code in codes)
        {
            var cells = new List<ComparisonCellDto>();
            string desc = "";
            for (int i = 0; i < perCourse.Count; i++)
            {
                var o = perCourse[i].Outcomes.FirstOrDefault(x => x.Code == code);
                if (o == null) { cells.Add(new ComparisonCellDto(perCourse[i].C.Id, null, "Yok", 0, null)); continue; }
                bool measured = o.Status != nameof(OutcomeStatus.NotMeasured);
                cells.Add(new ComparisonCellDto(perCourse[i].C.Id, o.Rate, o.Status, measured ? o.Version : 0, measured ? o.Description : null));
                if (measured || desc == "") desc = o.Description; // en yeni ölçülmüş tanım
            }
            var mine = changes.Where(c => c.Code == code).ToList();
            rows.Add(new ComparisonOutcomeDto(code, desc, mine.Count > 0, mine.Select(c => c.Note).ToList(), cells));
        }

        return new ComparisonDto(course.Code, course.Name, terms, letterOrder, rows,
            changes.Select(c => new ComparisonChangeDto(c.Code, c.FromVersion, c.ToVersion, c.FromTerm, c.ToTerm, c.ToValidFrom, c.Note)).ToList(), threshold.Value);
    }
}
