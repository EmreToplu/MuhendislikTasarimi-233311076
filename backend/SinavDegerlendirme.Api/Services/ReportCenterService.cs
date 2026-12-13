using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezi. Bütün sayılar başkan/dekan bakışıyla hesaplanır: yalnızca gönderilmiş sınav
/// raporları ve gönderilmiş dönem değerlendirmeleri katılır (TermService.BuildAsync reviewerView, TermReportService.OutcomesAsync
/// releasedOnly). Öğrenci bazlı veri döndürülmez. Yetki ve kapsam (hangi bölümler) çağıranın (controller) işidir.
/// </summary>
public class ReportCenterService
{
    private readonly AppDbContext _db;
    private readonly TermService _term;
    private readonly TermReportService _termReport;
    private readonly ReportService _reports;

    public ReportCenterService(AppDbContext db, TermService term, TermReportService termReport, ReportService reports)
    {
        _db = db;
        _term = term;
        _termReport = termReport;
        _reports = reports;
    }

    private static string TermLabel(string year, Semester s) => $"{year} {ReportBuilders.SemesterName(s)}";

    private IQueryable<Course> Scope(IReadOnlyCollection<int> depts, string year, Semester? semester)
    {
        var q = _db.Courses.AsNoTracking().Where(c => c.DepartmentId != null && depts.Contains(c.DepartmentId.Value));
        if (year != "all") q = q.Where(c => c.AcademicYear == year);
        if (semester != null) q = q.Where(c => c.Semester == semester);
        return q;
    }

    private async Task<Dictionary<int, string>> DeptNamesAsync(IReadOnlyCollection<int> depts)
        => await _db.Departments.AsNoTracking().Where(d => depts.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name);

    private async Task<Dictionary<int, string>> InstructorsAsync(IReadOnlyCollection<int> courseIds)
    {
        var rows = await _db.CourseInstructors.AsNoTracking().Where(ci => courseIds.Contains(ci.CourseId))
            .Select(ci => new { ci.CourseId, ci.User.FullName, ci.User.Title }).ToListAsync();
        return rows.GroupBy(r => r.CourseId).ToDictionary(g => g.Key,
            g => string.Join(", ", g.OrderBy(x => x.FullName).Select(x => string.IsNullOrWhiteSpace(x.Title) ? x.FullName : $"{x.Title} {x.FullName}")));
    }

    /// <summary>Bir dersin başkan/dekan bakışındaki dönem özeti (dönem raporu gönderilmediyse Available=false).</summary>
    private sealed record CourseTerm(Course Course, bool Available, int Students, double? Average, double? PassRate, GnoResult Gno);

    private async Task<CourseTerm> TermOfAsync(Course c)
    {
        var t = await _term.BuildAsync(c, reviewerView: true);
        if (!t.Available) return new CourseTerm(c, false, 0, null, null, new GnoResult(0, null, null, 0));
        var ranges = TermReportService.ToRanges(t.Ranges);
        var s = Rapor2Logic.Summarize(t.Rows, ranges);
        return new CourseTerm(c, true, s.Graded, s.Average, s.PassRate, ReportCenterLogic.Gno(t.Rows.Select(r => r.Letter), ranges));
    }

    // ------------------------------------------------------------------ gelen raporlar

    public async Task<InboxDto> InboxAsync(Subject viewer, IReadOnlyCollection<int> depts, string year, Semester? semester)
    {
        var courses = await Scope(depts, year, semester).ToListAsync();
        var ids = courses.Select(c => c.Id).ToList();
        var byId = courses.ToDictionary(c => c.Id);
        var exams = await _db.Exams.AsNoTracking().Where(e => ids.Contains(e.CourseId)).ToListAsync();
        var names = await DeptNamesAsync(depts);
        var instr = await InstructorsAsync(ids);
        var userIds = exams.Select(e => e.ReportSubmittedByUserId).Concat(courses.Select(c => c.TermReportSubmittedByUserId))
            .Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        string? U(int? id) => id != null && users.TryGetValue(id.Value, out var n) ? n : null;
        string D(Course c) => c.DepartmentId != null && names.TryGetValue(c.DepartmentId.Value, out var n) ? n : c.Department;

        var items = new List<InboxItemDto>();
        foreach (var e in exams.Where(e => ReportFlow.IsReleased(e.ReportStatus)))
        {
            var c = byId[e.CourseId];
            items.Add(new InboxItemDto("Exam", c.Id, e.Id, c.Code, c.Name, c.AcademicYear, c.Semester, c.DepartmentId, D(c),
                ExamService.DisplayName(e) + (e.Sequence > 1 && string.IsNullOrWhiteSpace(e.Title) ? $" {e.Sequence}" : ""),
                instr.GetValueOrDefault(c.Id) ?? "", e.ReportStatus, e.ReportSubmittedAt, U(e.ReportSubmittedByUserId), e.ReportReviewNote, e.ReportReviewedAt,
                e.ReportStatus == ReportStatus.Submitted));
        }
        foreach (var c in courses.Where(c => ReportFlow.TermReleased(c.TermReportStatus)))
            items.Add(new InboxItemDto("Term", c.Id, null, c.Code, c.Name, c.AcademicYear, c.Semester, c.DepartmentId, D(c), "Dönem değerlendirmesi",
                instr.GetValueOrDefault(c.Id) ?? "", c.TermReportStatus, c.TermReportSubmittedAt, U(c.TermReportSubmittedByUserId), c.TermReportReviewNote,
                c.TermReportReviewedAt, c.TermReportStatus == ReportStatus.Submitted));
        int pendingExam = exams.Count(e => e.CompletedStep >= 5 && e.ReportStatus == ReportStatus.Draft);
        int pendingTerm = courses.Count(c => c.TermReportStatus == ReportStatus.Draft && exams.Any(e => e.CourseId == c.Id));
        return new InboxDto(items.OrderByDescending(i => i.SubmittedAt).ThenBy(i => i.CourseCode).ToList(), pendingTerm, pendingExam);
    }

    // ------------------------------------------------------------------ MÜDEK / akreditasyon

    public async Task<AccreditationDto> AccreditationAsync(Department dept, string year, Semester? semester, bool summaryOnly)
    {
        var programs = await _db.DepartmentProgramOutcomes.AsNoTracking().Where(p => p.DepartmentId == dept.Id).OrderBy(p => p.No).ToListAsync();
        var catalog = await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).Where(c => c.DepartmentId == dept.Id).ToListAsync();
        var catalogMap = catalog.GroupBy(c => c.Code.Trim().ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.First().Outcomes.GroupBy(o => ReportCenterLogic.OutcomeKey(o.Code))
                .ToDictionary(x => x.Key, x => ReportCenterLogic.ParsePc(x.First().ProgramOutcomes)));
        var courses = await Scope(new[] { dept.Id }, year, semester).OrderBy(c => c.Code).ThenBy(c => c.AcademicYear).ToListAsync();
        var instr = await InstructorsAsync(courses.Select(c => c.Id).ToList());

        var accCourses = new List<AccCourseDto>();
        var attain = new List<OutcomeAttainment>();
        double deptThreshold = 60;
        foreach (var c in courses)
        {
            var (outs, _) = await _termReport.OutcomesAsync(c, releasedOnly: true);
            var measured = outs.Where(o => o.Status != nameof(OutcomeStatus.NotMeasured)).ToList();
            if (measured.Count == 0) continue;
            double threshold = await _termReport.ThresholdAsync(c);
            deptThreshold = threshold;
            catalogMap.TryGetValue(c.Code.Trim().ToUpperInvariant(), out var map);
            var list = outs.Select(o =>
            {
                var pcs = map != null && map.TryGetValue(ReportCenterLogic.OutcomeKey(o.Code), out var p) ? p : new List<int>();
                bool ok = o.Status == nameof(OutcomeStatus.Ok) && o.Rate != null;
                if (ok && pcs.Count > 0) attain.Add(new OutcomeAttainment(c.Code, o.Code, o.Rate!.Value, pcs));
                return new AccOutcomeDto(o.Code, o.Description, o.Rate, o.Status, pcs, ok && o.Rate < threshold);
            }).ToList();
            accCourses.Add(new AccCourseDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester, instr.GetValueOrDefault(c.Id) ?? "", threshold, list,
                list.All(o => o.ProgramOutcomes.Count == 0)));
        }
        var settings = await _db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
        double pcThreshold = settings?.OutcomeThreshold ?? deptThreshold;
        var rows = ReportCenterLogic.ProgramOutcomes(programs.Select(p => p.No), attain).Select(a =>
        {
            var p = programs.First(x => x.No == a.No);
            var courseCodes = attain.Where(x => x.ProgramOutcomes.Contains(a.No)).Select(x => x.CourseCode).Distinct().OrderBy(x => x).ToList();
            return new AccProgramRowDto(a.No, p.Code, p.Description, a.Rate, a.OutcomeCount, a.CourseCount, a.Rate < pcThreshold, courseCodes);
        }).ToList();
        int noMap = accCourses.Count(c => c.MappingMissing);
        return new AccreditationDto(dept.Id, dept.Name, year, semester, DateTime.Now, rows, summaryOnly ? new() : accCourses, pcThreshold,
            programs.Count > 0, noMap);
    }

    // ------------------------------------------------------------------ tutarlılık (şubeler ve yıllar)

    public async Task<ConsistencyDto> ConsistencyAsync(Department dept, string year, Semester? semester)
    {
        var all = await _db.Courses.AsNoTracking().Where(c => c.DepartmentId == dept.Id).ToListAsync();
        var instr = await InstructorsAsync(all.Select(c => c.Id).ToList());
        var cache = new Dictionary<int, CourseTerm>();
        async Task<CourseTerm> T(Course c) => cache.TryGetValue(c.Id, out var t) ? t : cache[c.Id] = await TermOfAsync(c);

        var selected = all.Where(c => (year == "all" || c.AcademicYear == year) && (semester == null || c.Semester == semester)).ToList();
        var sections = new List<SectionGroupDto>();
        foreach (var g in selected.GroupBy(c => (Code: c.Code.Trim().ToUpperInvariant(), c.AcademicYear, c.Semester)).Where(g => g.Count() > 1).OrderBy(g => g.Key.Code))
        {
            var rows = new List<SectionRowDto>();
            foreach (var c in g.OrderBy(c => c.Id))
            {
                var t = await T(c);
                rows.Add(new SectionRowDto(c.Id, instr.GetValueOrDefault(c.Id) ?? "", t.Students, t.Average, t.PassRate, t.Available));
            }
            sections.Add(new SectionGroupDto(g.First().Code, g.First().Name, g.Key.AcademicYear, g.Key.Semester, rows,
                ReportCenterLogic.SectionsInconsistent(rows.Where(r => r.TermAvailable).Select(r => (r.Average, r.PassRate)).ToList())));
        }

        var trends = new List<TrendRowDto>();
        foreach (var code in selected.Select(c => c.Code.Trim().ToUpperInvariant()).Distinct().OrderBy(x => x))
        {
            var history = all.Where(c => c.Code.Trim().ToUpperInvariant() == code).GroupBy(c => (c.AcademicYear, c.Semester))
                .OrderBy(g => Rapor2Logic.TermOrder(g.Key.AcademicYear, g.Key.Semester)).ToList();
            var points = new List<TrendPointDto>();
            foreach (var h in history)
            {
                // Aynı dönemde birden çok şube: öğrenci ağırlıklı ortalama
                var ts = new List<CourseTerm>();
                foreach (var c in h) ts.Add(await T(c));
                var av = ts.Where(t => t.Available && t.Students > 0).ToList();
                int n = av.Sum(t => t.Students);
                double? avg = n == 0 || av.Any(t => t.Average == null) ? null : Math.Round(av.Sum(t => t.Average!.Value * t.Students) / n, 1);
                double? pass = n == 0 || av.Any(t => t.PassRate == null) ? null : Math.Round(av.Sum(t => t.PassRate!.Value * t.Students) / n, 1);
                points.Add(new TrendPointDto(h.First().Id, TermLabel(h.Key.AcademicYear, h.Key.Semester), avg, pass, n));
            }
            var withData = points.Where(p => p.Average != null).ToList();
            if (withData.Count < 2) { if (points.Count > 1) trends.Add(new TrendRowDto(code, history.Last().First().Name, points, null, false)); continue; }
            double change = Math.Round(withData[^1].Average!.Value - withData[^2].Average!.Value, 1);
            trends.Add(new TrendRowDto(code, history.Last().First().Name, points, change, Math.Abs(change) >= ReportCenterLogic.TrendChange));
        }
        return new ConsistencyDto(sections, trends, ReportCenterLogic.SectionAverageSpread, ReportCenterLogic.SectionPassSpread, ReportCenterLogic.TrendChange);
    }

    // ------------------------------------------------------------------ müfredat revizyon önerileri

    public async Task<CurriculumDto> CurriculumAsync(Department dept)
    {
        var all = await _db.Courses.AsNoTracking().Where(c => c.DepartmentId == dept.Id).ToListAsync();
        var items = new List<CurriculumItemDto>();
        foreach (var g in all.GroupBy(c => c.Code.Trim().ToUpperInvariant()).OrderBy(g => g.Key))
        {
            var rates = new List<TermOutcomeRate>();
            foreach (var c in g)
            {
                var (outs, _) = await _termReport.OutcomesAsync(c, releasedOnly: true);
                rates.AddRange(outs.Where(o => o.Status == nameof(OutcomeStatus.Ok) && o.Rate != null)
                    .Select(o => new TermOutcomeRate(Rapor2Logic.TermOrder(c.AcademicYear, c.Semester), TermLabel(c.AcademicYear, c.Semester), o.Code, o.Description, o.Rate)));
            }
            var name = g.OrderBy(c => Rapor2Logic.TermOrder(c.AcademicYear, c.Semester)).Last().Name;
            foreach (var f in ReportCenterLogic.ConsecutiveBelow(rates))
                items.Add(new CurriculumItemDto(g.First().Code, name, f.OutcomeCode, f.Description, f.FirstTerm, f.FirstRate, f.SecondTerm, f.SecondRate,
                    "Çıktının tanımını, derste ayrılan süreyi ve ölçen soruları gözden geçirin; gerekirse çıktıyı yeniden yazın ya da ön koşul dersleriyle ilişkisini güçlendirin."));
        }
        return new CurriculumDto(items, ReportCenterLogic.CurriculumThreshold);
    }

    // ------------------------------------------------------------------ kritik anomali uyarıları

    public async Task<AlertsDto> AlertsAsync(IReadOnlyCollection<int> depts, string year, Semester? semester)
    {
        var courses = await Scope(depts, year, semester).ToListAsync();
        var names = await DeptNamesAsync(depts);
        var list = new List<AlertDto>();
        foreach (var c in courses.OrderBy(c => c.Code))
        {
            string dn = c.DepartmentId != null && names.TryGetValue(c.DepartmentId.Value, out var n) ? n : c.Department;
            var exams = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course))
                .Where(e => e.CourseId == c.Id && e.CompletedStep >= 5 && e.ReportStatus != ReportStatus.Draft).OrderBy(e => e.Type).ThenBy(e => e.Sequence).ToListAsync();
            foreach (var e in exams)
            {
                var r = await _reports.BuildAsync(e);
                foreach (var a in ReportAccess.Anomalies(r))
                    list.Add(new AlertDto(a.Level, a.Code, a.Message, c.Id, e.Id, c.Code, c.Name, ExamService.DisplayName(e), dn));
            }
            var t = await TermOfAsync(c);
            if (t.Available && t.Students >= ReportAccess.MinStudents && t.PassRate != null && 100 - t.PassRate > ReportAccess.FailCritical)
                list.Add(new AlertDto("Kritik", "DonemBasarisizlik", $"Dönem sonunda dersten kalma oranı %{100 - t.PassRate:0.#}.", c.Id, null, c.Code, c.Name,
                    "Dönem değerlendirmesi", dn));
        }
        return new AlertsDto(list.OrderBy(a => a.Level == "Kritik" ? 0 : 1).ThenBy(a => a.DepartmentName).ThenBy(a => a.CourseCode).ToList());
    }

    // ------------------------------------------------------------------ dekan: bölüm karşılaştırma

    public async Task<FacultyCompareDto> FacultyCompareAsync(IReadOnlyList<Department> depts, string year, Semester? semester)
    {
        var rows = new List<DeptCompareRowDto>();
        foreach (var d in depts)
        {
            var courses = await Scope(new[] { d.Id }, year, semester).ToListAsync();
            var terms = new List<CourseTerm>();
            foreach (var c in courses) terms.Add(await TermOfAsync(c));
            var av = terms.Where(t => t.Available && t.Students > 0).ToList();
            var gno = ReportCenterLogic.Combine(av.Select(t => t.Gno));
            int n = av.Sum(t => t.Students);
            double? avg = n == 0 || av.Any(t => t.Average == null) ? null : Math.Round(av.Sum(t => t.Average!.Value * t.Students) / n, 1);
            double? pass = n == 0 || av.Any(t => t.PassRate == null) ? null : Math.Round(av.Sum(t => t.PassRate!.Value * t.Students) / n, 1);
            var acc = await AccreditationAsync(d, year, semester, summaryOnly: true);
            var pcRates = acc.Programs.Where(p => p.Rate != null).Select(p => p.Rate!.Value).ToList();
            rows.Add(new DeptCompareRowDto(d.Id, d.Name, courses.Count, n, gno.Gno, gno.FailRate, pass, avg,
                pcRates.Count == 0 ? null : Math.Round(pcRates.Average(), 1), acc.Programs.Count(p => p.BelowThreshold)));
        }

        // Eğilim: son dört akademik yıl (seçilen dönem ya da bütün dönemler)
        int baseYear = year != "all" && int.TryParse(year.Split('-')[0], out var y) ? y : DateTime.Now.Month >= 9 ? DateTime.Now.Year : DateTime.Now.Year - 1;
        var years = Enumerable.Range(baseYear - 3, 4).Select(x => $"{x}-{x + 1}").ToList();
        var trends = new List<DeptTrendDto>();
        foreach (var d in depts)
        {
            var points = new List<TrendPointDto>();
            foreach (var yr in years)
            {
                var courses = await Scope(new[] { d.Id }, yr, semester).ToListAsync();
                var parts = new List<GnoResult>();
                foreach (var c in courses) { var t = await TermOfAsync(c); if (t.Available) parts.Add(t.Gno); }
                var g = ReportCenterLogic.Combine(parts);
                points.Add(new TrendPointDto(0, yr, g.Gno, g.FailRate, g.Graded));
            }
            trends.Add(new DeptTrendDto(d.Id, d.Name, points));
        }
        return new FacultyCompareDto(year, semester, rows, trends, years);
    }

    // ------------------------------------------------------------------ dekan: darboğaz dersler

    public async Task<BottlenecksDto> BottlenecksAsync(IReadOnlyCollection<int> depts, string year, Semester? semester, double threshold)
    {
        var courses = await Scope(depts, year, semester).ToListAsync();
        var names = await DeptNamesAsync(depts);
        var instr = await InstructorsAsync(courses.Select(c => c.Id).ToList());
        var list = new List<BottleneckDto>();
        foreach (var c in courses)
        {
            var t = await TermOfAsync(c);
            if (!t.Available || t.PassRate == null || t.Students == 0) continue;
            double fail = Math.Round(100 - t.PassRate.Value, 1);
            if (fail <= threshold) continue;
            list.Add(new BottleneckDto(c.Id, c.Code, c.Name, c.DepartmentId != null && names.TryGetValue(c.DepartmentId.Value, out var n) ? n : c.Department,
                instr.GetValueOrDefault(c.Id) ?? "", c.AcademicYear, c.Semester, t.Students, fail, t.Average));
        }
        return new BottlenecksDto(threshold, list.OrderByDescending(b => b.FailRate).ThenBy(b => b.Code).ToList());
    }

    // ------------------------------------------------------------------ dekan: süreç ve takvim uyumu

    public async Task<KpiDto> KpiAsync(IReadOnlyList<Department> depts, string year, Semester? semester)
    {
        var result = new List<KpiDeptDto>();
        var terms = await _db.AcademicTerms.AsNoTracking().ToListAsync();
        foreach (var d in depts)
        {
            var courses = await Scope(new[] { d.Id }, year, semester).OrderBy(c => c.Code).ToListAsync();
            var ids = courses.Select(c => c.Id).ToList();
            var exams = await _db.Exams.AsNoTracking().Where(e => ids.Contains(e.CourseId)).Select(e => new { e.CourseId, e.CompletedStep, e.ReportStatus }).ToListAsync();
            var instr = await InstructorsAsync(ids);
            var items = new List<KpiCourseDto>();
            DateTime? closedShown = null;
            foreach (var c in courses)
            {
                var term = terms.FirstOrDefault(t => t.Year == c.AcademicYear && t.Semester == c.Semester && t.DepartmentId == d.Id)
                           ?? terms.FirstOrDefault(t => t.Year == c.AcademicYear && t.Semester == c.Semester && t.DepartmentId == null);
                var closed = term?.Status == TermStatus.Open ? null : term?.ClosedAt;
                closedShown ??= closed;
                var mine = exams.Where(e => e.CourseId == c.Id).ToList();
                DateTime? submitted = ReportFlow.TermReleased(c.TermReportStatus) ? c.TermReportSubmittedAt : null;
                items.Add(new KpiCourseDto(c.Id, c.Code, c.Name, instr.GetValueOrDefault(c.Id) ?? "", mine.Count,
                    mine.Count(e => ReportFlow.IsReleased(e.ReportStatus)), c.TermReportStatus, submitted, ReportCenterLogic.Timeliness(submitted, closed)));
            }
            int sent = items.Count(i => ReportFlow.TermReleased(i.TermStatus));
            result.Add(new KpiDeptDto(d.Id, d.Name, closedShown, courses.Count, items.Sum(i => i.Exams), items.Sum(i => i.ExamReportsSent), sent,
                items.Count(i => i.Timeliness == "Zamanında"), items.Count(i => i.Timeliness == "Geç"), items.Count(i => i.Timeliness == "Gönderilmedi"),
                courses.Count == 0 ? 0 : Math.Round(100.0 * sent / courses.Count, 1), items));
        }
        return new KpiDto(year, semester, result);
    }
}
