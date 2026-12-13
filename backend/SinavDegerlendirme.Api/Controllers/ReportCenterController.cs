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
/// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezi (sekmeli sayfa). Başkan yalnızca kendi bölümünü, dekan fakültesinin bölümlerini görür.
/// Erişim tablosu Logic/ReportAccess.cs'tedir: tutarlılık ve müfredat önerileri başkana, bölüm karşılaştırma, darboğaz ve takvim
/// dekanlığa; akreditasyon dosyası başkana tam, dekana özet (yalnızca PÇ tablosu).
/// </summary>
[ApiController]
[Authorize]
[Route("api/report-center")]
public class ReportCenterController : ControllerBase
{
    private const string Formats = "^(pdf|docx|xlsx)$";
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly ReportCenterService _center;

    public ReportCenterController(AppDbContext db, CourseAccessService access, ReportCenterService center)
    {
        _db = db;
        _access = access;
        _center = center;
    }

    private async Task<Subject> ViewerAsync()
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !(AccessRules.IsDean(s.Value.Role) || s.Value.Role == UserRole.DepartmentHead))
            throw ApiException.Forbidden("Rapor merkezine yalnızca bölüm başkanları ve dekanlık erişebilir.");
        return s.Value;
    }

    /// <summary>Kapsamdaki bölümler: başkan kendi bölümü; dekan fakültesinin bölümleri (departmentId verilirse yalnız o).</summary>
    private async Task<(Subject S, List<Department> Depts)> ScopeAsync(int? departmentId)
    {
        var s = await ViewerAsync();
        List<Department> depts;
        if (s.Role == UserRole.DepartmentHead)
        {
            if (s.DepartmentId == null) throw ApiException.BadRequest("Bir bölüme bağlı değilsiniz.");
            depts = await _db.Departments.AsNoTracking().Where(d => d.Id == s.DepartmentId).ToListAsync();
        }
        else
        {
            if (s.FacultyId == null) throw ApiException.BadRequest("Bir fakülteye bağlı değilsiniz.");
            depts = await _db.Departments.AsNoTracking().Where(d => d.FacultyId == s.FacultyId).OrderBy(d => d.Name).ToListAsync();
            if (departmentId != null)
            {
                depts = depts.Where(d => d.Id == departmentId).ToList();
                if (depts.Count == 0) throw ApiException.Forbidden("Bu bölüm fakültenize ait değil.");
            }
        }
        return (s, depts);
    }

    private async Task<(Subject S, Department Dept)> OneDeptAsync(int? departmentId)
    {
        var (s, depts) = await ScopeAsync(departmentId);
        if (depts.Count != 1) throw ApiException.BadRequest("Bir bölüm seçin.");
        return (s, depts[0]);
    }

    private async Task<Subject> HeadOnlyAsync()
    {
        var s = await ViewerAsync();
        if (s.Role != UserRole.DepartmentHead) throw ApiException.Forbidden("Bu rapor bölüm başkanlığına özeldir.");
        return s;
    }

    private async Task<(Subject S, List<Department> Depts)> DeanOnlyAsync(int? departmentId)
    {
        var s = await ViewerAsync();
        if (!AccessRules.IsDean(s.Role)) throw ApiException.Forbidden("Bu rapor dekanlığa özeldir.");
        return await ScopeAsync(departmentId);
    }

    private static string Y(string? year) => OrgReportService.NormalizeYear(year);

    [HttpGet("inbox")]
    public async Task<InboxDto> Inbox([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (s, depts) = await ScopeAsync(departmentId);
        return await _center.InboxAsync(s, depts.Select(d => d.Id).ToList(), Y(year), semester);
    }

    [HttpGet("accreditation")]
    public async Task<AccreditationDto> Accreditation([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (s, d) = await OneDeptAsync(departmentId);
        return await _center.AccreditationAsync(d, Y(year), semester, summaryOnly: AccessRules.IsDean(s.Role));
    }

    [HttpGet($"accreditation.{{format:regex({Formats})}}")]
    public async Task<IActionResult> AccreditationFile(string format, [FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (s, d) = await OneDeptAsync(departmentId);
        var r = await _center.AccreditationAsync(d, Y(year), semester, summaryOnly: AccessRules.IsDean(s.Role));
        var doc = ReportCenterBuilders.Accreditation(r);
        ReportExportService.TryParseFormat(format, out var f);
        string Ascii(string x) => new string(x.Select(ch => char.IsLetterOrDigit(ch) && ch < 128 ? ch : '_').ToArray());
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f), $"{Ascii(r.DepartmentName)}_{Ascii(r.Year)}_{doc.FileName}.{f.ToString().ToLowerInvariant()}");
    }

    [HttpGet("consistency")]
    public async Task<ConsistencyDto> Consistency([FromQuery] string? year, [FromQuery] Semester? semester)
    {
        await HeadOnlyAsync();
        var (_, d) = await OneDeptAsync(null);
        return await _center.ConsistencyAsync(d, Y(year), semester);
    }

    [HttpGet("curriculum")]
    public async Task<CurriculumDto> Curriculum()
    {
        await HeadOnlyAsync();
        var (_, d) = await OneDeptAsync(null);
        return await _center.CurriculumAsync(d);
    }

    [HttpGet("alerts")]
    public async Task<AlertsDto> Alerts([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (_, depts) = await ScopeAsync(departmentId);
        return await _center.AlertsAsync(depts.Select(d => d.Id).ToList(), Y(year), semester);
    }

    [HttpGet("faculty-compare")]
    public async Task<FacultyCompareDto> FacultyCompare([FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (_, depts) = await DeanOnlyAsync(null);
        return await _center.FacultyCompareAsync(depts, Y(year), semester);
    }

    [HttpGet("bottlenecks")]
    public async Task<BottlenecksDto> Bottlenecks([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester, [FromQuery] double? threshold)
    {
        var (_, depts) = await DeanOnlyAsync(departmentId);
        var t = threshold ?? ReportAccess.FailCritical;
        if (double.IsNaN(t) || t < 0 || t > 100) throw ApiException.BadRequest("Eşik 0 ile 100 arasında olmalıdır.");
        return await _center.BottlenecksAsync(depts.Select(d => d.Id).ToList(), Y(year), semester, t);
    }

    [HttpGet("kpi")]
    public async Task<KpiDto> Kpi([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] Semester? semester)
    {
        var (_, depts) = await DeanOnlyAsync(departmentId);
        return await _center.KpiAsync(depts, Y(year), semester);
    }
}
