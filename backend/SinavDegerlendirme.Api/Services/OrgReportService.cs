using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR2] Bölüm ve fakülte raporları: dersler dönem bazında özetlenir. Her dersin sayıları, dönem raporuyla aynı kaynaklardan
/// (TermService.BuildAsync + TermReportService.OutcomesAsync) gelir; böylece ders raporundaki değerlerle birebir tutarlıdır.
/// Yetki denetimi çağıranın (controller) işidir.
/// </summary>
public class OrgReportService
{
    private readonly AppDbContext _db;
    private readonly TermService _term;
    private readonly TermReportService _termReport;

    public OrgReportService(AppDbContext db, TermService term, TermReportService termReport)
    {
        _db = db;
        _term = term;
        _termReport = termReport;
    }

    /// <summary>Boş = içinde bulunulan akademik yıl; "all" = tüm yıllar.</summary>
    public static string NormalizeYear(string? year)
        => string.IsNullOrWhiteSpace(year) ? Controllers.CoursesController.CurrentAcademicYear()
            : year.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) ? "all" : year.Trim();

    private static OrgTotalsDto ToDto(OrgTotalsResult t)
        => new(t.CourseCount, t.CompletedCourseCount, t.Students, t.Average, t.PassRate, t.OutcomeAverage, t.BelowThreshold, t.Improvements);

    private async Task<OrgCourseRowDto> RowAsync(Course c, string instructors, Dictionary<string, Dictionary<(string, Semester), int>> improvements)
    {
        // [RAPOR] Bölüm/fakülte raporu bölüm başkanlığı bakışıdır: yalnızca gönderilmiş sınavlar "tamamlanmış" sayılır, Taslak sınavlar
        // dönem notuna, ortalamaya, geçme oranına ve çıktı başarısına katılmaz.
        var exams = await _db.Exams.AsNoTracking().Where(e => e.CourseId == c.Id).Select(e => new { e.CompletedStep, e.ReportStatus }).ToListAsync();
        int completed = exams.Count(e => e.CompletedStep >= 5 && ReportFlow.IsReleased(e.ReportStatus));
        var term = await _term.BuildAsync(c, reviewerView: true);
        int students = 0, passed = 0;
        double? avg = null, pass = null;
        if (term.Available)
        {
            var s = Rapor2Logic.Summarize(term.Rows, TermReportService.ToRanges(term.Ranges));
            students = s.Graded; passed = s.Passed; avg = s.Average; pass = s.PassRate;
        }
        var (outcomes, _) = completed > 0 ? await _termReport.OutcomesAsync(c, releasedOnly: true) : (new List<CombinedOutcome>(), false);
        double threshold = await _termReport.ThresholdAsync(c);
        int impr = improvements.TryGetValue(c.Code, out var d) && d.TryGetValue((c.AcademicYear, c.Semester), out var n) ? n : 0;
        return new OrgCourseRowDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester, instructors, exams.Count, completed,
            term.Available, term.Finalized, students, passed, avg, pass, Rapor2Logic.OutcomeAverage(outcomes),
            outcomes.Count(o => o.Status != nameof(OutcomeStatus.NotMeasured)), Rapor2Logic.BelowThreshold(outcomes, threshold), impr);
    }

    private static OrgCourseFacts Facts(OrgCourseRowDto r)
        => new(r.ExamCount > 0 && r.CompletedExamCount >= r.ExamCount, r.Students, r.Average,
            r.Passed, r.OutcomeAverage, r.BelowThreshold, r.Improvements);

    private async Task<List<OrgCourseRowDto>> RowsAsync(IQueryable<Course> query, string year, Semester? semester)
    {
        if (year != "all") query = query.Where(c => c.AcademicYear == year);
        if (semester != null) query = query.Where(c => c.Semester == semester);
        var courses = await query.OrderByDescending(c => c.AcademicYear).ThenBy(c => c.Semester).ThenBy(c => c.Code).ToListAsync();
        var codes = courses.Select(c => c.Code).Distinct().ToList();
        var improvements = (await _db.ImprovementActions.AsNoTracking().Where(a => codes.Contains(a.CourseCode)).ToListAsync())
            .GroupBy(a => a.CourseCode).ToDictionary(g => g.Key, g => g.GroupBy(a => (a.AcademicYear, a.Semester)).ToDictionary(x => x.Key, x => x.Count()));
        var rows = new List<OrgCourseRowDto>();
        foreach (var c in courses)
            rows.Add(await RowAsync(c, await _termReport.InstructorsAsync(c.Id), improvements));
        return rows;
    }

    private static OrgTotalsDto TotalsOf(IReadOnlyList<OrgCourseRowDto> rows) => ToDto(Rapor2Logic.Totals(rows.Select(Facts).ToList()));

    public async Task<DepartmentReportDto> DepartmentAsync(Department dept, string year, Semester? semester)
    {
        var faculty = await _db.Faculties.AsNoTracking().FirstOrDefaultAsync(f => f.Id == dept.FacultyId);
        var rows = await RowsAsync(_db.Courses.Where(c => c.DepartmentId == dept.Id), year, semester);
        return new DepartmentReportDto(dept.Id, dept.Name, faculty?.Name ?? "", year, semester, DateTime.Now, rows, TotalsOf(rows));
    }

    public async Task<FacultyReportDto> FacultyAsync(Faculty faculty, string year, Semester? semester)
    {
        var depts = await _db.Departments.AsNoTracking().Where(d => d.FacultyId == faculty.Id).OrderBy(d => d.Name).ToListAsync();
        var heads = await _db.Users.AsNoTracking().Where(u => depts.Select(d => d.HeadUserId).Contains(u.Id)).ToListAsync();
        var list = new List<FacultyDepartmentDto>();
        var all = new List<OrgCourseRowDto>();
        foreach (var d in depts)
        {
            var rows = await RowsAsync(_db.Courses.Where(c => c.DepartmentId == d.Id), year, semester);
            all.AddRange(rows);
            list.Add(new FacultyDepartmentDto(d.Id, d.Name, heads.FirstOrDefault(u => u.Id == d.HeadUserId)?.DisplayName, rows, TotalsOf(rows)));
        }
        return new FacultyReportDto(faculty.Id, faculty.Name, year, semester, DateTime.Now, list, TotalsOf(all));
    }
}
