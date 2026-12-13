using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [RAPOR2] Dönem değerlendirme raporu, önceki dönemlerle karşılaştırma, bölüm ve fakülte raporları (JSON, PDF, Word, Excel).
/// Ders uçlarında okuma yetkisi CourseAccessService ile, bölüm/fakülte uçlarında AccessRules ile denetlenir (yalnızca okuma).
/// </summary>
[ApiController]
[Authorize]
[Route("api")]
public class Rapor2Controller : ControllerBase
{
    private const string Formats = "^(pdf|docx|xlsx)$";

    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly TermReportService _termReport;
    private readonly OrgReportService _org;
    private readonly ReportFlowService _flow;   // [RAPOR]

    public Rapor2Controller(AppDbContext db, CourseAccessService access, TermReportService termReport, OrgReportService org, ReportFlowService flow)
    {
        _flow = flow;
        _db = db;
        _access = access;
        _termReport = termReport;
        _org = org;
    }

    private FileContentResult Render(ReportDocument doc, string format, string fileBase)
    {
        ReportExportService.TryParseFormat(format, out var f);
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f), $"{fileBase}.{f.ToString().ToLowerInvariant()}");
    }

    private static string Ascii(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) && ch < 128 ? ch : '_').ToArray());

    // ------------------------------------------------------------------ ders: dönem raporu ve karşılaştırma

    [HttpGet("courses/{id:int}/term-report")]
    public async Task<TermReportDto> TermReport(int id)
        => await _termReport.BuildAsync(await _access.GetCourseForViewAsync(User, id), User) with { Flow = await _flow.TermStatusAsync(User, id) };

    [HttpGet($"courses/{{id:int}}/term-report.{{format:regex({Formats})}}")]
    public async Task<IActionResult> TermReportFile(int id, string format)
    {
        var r = await _termReport.BuildAsync(await _access.GetCourseForViewAsync(User, id), User);
        var doc = Rapor2Builders.Term(r, Rapor2Builders.TermHeader(r));
        await this.LogReportDownloadAsync("Dönem değerlendirme raporu", format.ToLowerInvariant(), id);   // [KAYIT]
        return Render(doc, format, $"{Ascii(r.CourseCode)}_{r.AcademicYear}_{ReportBuilders.SemesterName(r.Semester).Replace("ü", "u")}_{doc.FileName}");
    }

    [HttpGet("courses/{id:int}/comparison")]
    public async Task<ComparisonDto> Comparison(int id)
    {
        var c = await _termReport.ComparisonAsync(await _access.GetCourseForViewAsync(User, id), User);
        // [RAPOR] dekanlık DÖÇ ayrıntısını görmez
        return ReportAccess.OutcomeLevel(await _access.ViewerAsync(User, id)) ? c : c with { Outcomes = new(), Changes = new() };
    }

    // ------------------------------------------------------------------ bölüm raporu

    private async Task<Subject> ViewerAsync()
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !(AccessRules.IsDean(s.Value.Role) || s.Value.Role == UserRole.DepartmentHead))
            throw ApiException.Forbidden("Bölüm ve fakülte raporlarına yalnızca bölüm başkanları ve dekanlık erişebilir.");
        return s.Value;
    }

    private async Task<DepartmentReportDto> DepartmentReportAsync(int? departmentId, string? year, Semester? semester)
    {
        var s = await ViewerAsync();
        var id = s.Role == UserRole.DepartmentHead ? s.DepartmentId : departmentId;
        if (id == null) throw ApiException.BadRequest(s.Role == UserRole.DepartmentHead ? "Bir bölüme bağlı değilsiniz." : "Bir bölüm seçin.");
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (!AccessRules.CanViewDepartment(s, dept.Id, dept.FacultyId))
            throw ApiException.Forbidden("Bu bölümün raporuna erişim yetkiniz yok.");
        return await _org.DepartmentAsync(dept, OrgReportService.NormalizeYear(year), semester);
    }

    [HttpGet("department/report")]
    public Task<DepartmentReportDto> DepartmentReport([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
        => DepartmentReportAsync(departmentId, year, semester);

    [HttpGet($"department/report.{{format:regex({Formats})}}")]
    public async Task<IActionResult> DepartmentReportFile(string format, [FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var r = await DepartmentReportAsync(departmentId, year, semester);
        var doc = Rapor2Builders.Department(r, Rapor2Builders.DepartmentHeader(r));
        return Render(doc, format, $"{Ascii(r.DepartmentName)}_{Ascii(r.Year)}_{(r.Semester == null ? "Tum" : ReportBuilders.SemesterName(r.Semester.Value).Replace("ü", "u"))}_{doc.FileName}");
    }

    // ------------------------------------------------------------------ fakülte raporu (yalnızca dekanlık)

    private async Task<FacultyReportDto> FacultyReportAsync(string? year, Semester? semester)
    {
        var s = await ViewerAsync();
        if (!AccessRules.IsDean(s.Role)) throw ApiException.Forbidden("Fakülte raporuna yalnızca dekanlık erişebilir.");
        var faculty = s.FacultyId != null ? await _db.Faculties.FirstOrDefaultAsync(f => f.Id == s.FacultyId) : null;
        faculty ??= await RolesMigration.EnsureFacultyAsync(_db);
        return await _org.FacultyAsync(faculty, OrgReportService.NormalizeYear(year), semester);
    }

    [HttpGet("faculty/report")]
    public Task<FacultyReportDto> FacultyReport([FromQuery] string? year, [FromQuery] Semester? semester) => FacultyReportAsync(year, semester);

    [HttpGet($"faculty/report.{{format:regex({Formats})}}")]
    public async Task<IActionResult> FacultyReportFile(string format, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var r = await FacultyReportAsync(year, semester);
        var doc = Rapor2Builders.Faculty(r, Rapor2Builders.FacultyHeader(r));
        return Render(doc, format, $"{Ascii(r.FacultyName)}_{Ascii(r.Year)}_{(r.Semester == null ? "Tum" : ReportBuilders.SemesterName(r.Semester.Value).Replace("ü", "u"))}_{doc.FileName}");
    }
}
