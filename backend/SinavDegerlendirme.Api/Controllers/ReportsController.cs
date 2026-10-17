using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public class ReportsController : ControllerBase
{
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly CourseAccessService _access;
    private readonly ReportService _reports;
    private readonly TermService _term;

    public ReportsController(CourseAccessService access, ReportService reports, TermService term)
    {
        _access = access;
        _reports = reports;
        _term = term;
    }

    [HttpGet("exams/{id:int}/report")]
    public async Task<ReportDto> Report(int id)
        => await _reports.BuildAsync(await _access.GetExamAsync(User, id, ExamService.IncludeAll));

    [HttpGet("exams/{id:int}/report.xlsx")]
    public async Task<IActionResult> ReportExcel(int id)
    {
        var exam = await _access.GetExamAsync(User, id, ExamService.IncludeAll);
        var report = await _reports.BuildAsync(exam);
        var file = $"{exam.Course.Code}_{OpticalParser.ExamTypeName(exam.Type)}_Rapor.xlsx";
        return File(ReportService.ToExcel(report), XlsxType, file);
    }

    [HttpGet("courses/{id:int}/term")]
    public async Task<TermDto> Term(int id) => await _term.BuildAsync(await _access.GetCourseAsync(User, id));

    [HttpGet("courses/{id:int}/term.xlsx")]
    public async Task<IActionResult> TermExcel(int id)
    {
        var course = await _access.GetCourseAsync(User, id);
        var term = await _term.BuildAsync(course);
        if (!term.Available) throw ApiException.BadRequest(term.Reason ?? "Dönem değerlendirmesi henüz açılmadı.");
        return File(TermService.ToExcel(course, term), XlsxType, $"{course.Code}_{course.AcademicYear}_Donem_Notlari.xlsx");
    }

    /// <summary>Aktif not aralıkları (harf notu açıklamaları için tüm kullanıcılara açık).</summary>
    [HttpGet("settings/grade-ranges")]
    public async Task<List<GradeRangeDto>> GradeRanges()
        => (await _term.ActiveRangesAsync()).Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList();
}
