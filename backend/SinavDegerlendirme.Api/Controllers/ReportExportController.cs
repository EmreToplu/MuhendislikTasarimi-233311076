using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [RAPOR] PDF / Word / Excel rapor indirme, soru bankası ve sürekli iyileştirme uçları.
/// Her uçta ders erişimi CourseAccessService ile denetlenir.
/// </summary>
[ApiController]
[Authorize]
[Route("api")]
public class ReportExportController : ControllerBase
{
    private readonly CourseAccessService _access;
    private readonly ReportExportService _export;
    private readonly ImprovementService _improvement;
    private readonly TermGuard _terms;   // [ROLLER]

    public ReportExportController(CourseAccessService access, ReportExportService export, ImprovementService improvement, TermGuard terms)
    {
        _terms = terms;
        _access = access;
        _export = export;
        _improvement = improvement;
    }

    private async Task<IActionResult> ExamFile(int id, ReportKind kind, string format, bool allowXlsx, bool identified = false)
    {
        if (!ReportExportService.TryParseFormat(format, out var f) || (f == ReportFormatKind.Xlsx && !allowXlsx))
            throw ApiException.NotFound("Bu rapor bu biçimde indirilemez.");
        var exam = await _access.GetExamForViewAsync(User, id, ExamService.IncludeAll);
        var viewer = await _access.ViewerAsync(User, exam.CourseId);   // [RAPOR] rol bazlı erişim
        if (kind == ReportKind.Students && !ReportAccess.StudentLevel(viewer)) throw ApiException.Forbidden(ReportAccess.StudentLevelMessage);
        if (kind == ReportKind.Outcomes && !ReportAccess.OutcomeLevel(viewer)) throw ApiException.Forbidden(ReportAccess.OutcomeLevelMessage);
        // [RAPOR] Kimlikli öğrenci raporu yalnızca dersin öğretim elemanına; diğer roller paylaşım (maskeli) biçimini alır
        if (identified && viewer != ReportViewer.Writer)
            throw ApiException.Forbidden("Öğrenci kimliklerini içeren rapor yalnızca dersin öğretim elemanı tarafından indirilebilir.");
        var doc = await _export.BuildExamDocumentAsync(exam, kind, viewer, identified);
        var suffix = OpticalParser.ExamTypeName(exam.Type).Replace("ü", "u");
        await this.LogReportDownloadAsync(kind switch { ReportKind.Students => identified ? "Öğrenci performans raporu (kimlikli)" : "Öğrenci performans raporu", ReportKind.Outcomes => "Öğrenme çıktısı raporu", _ => "Sınav raporu" },
            f.ToString().ToLowerInvariant(), exam.CourseId, exam.Id);   // [KAYIT]
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f),
            ReportExportService.FileName(exam.Course, suffix, doc, f));
    }

    /// <summary>Sınav raporu (PDF/Word). Excel için mevcut report.xlsx (Analiz/Liste) kullanılır.</summary>
    [HttpGet("exams/{id:int}/report.{format:regex(^(pdf|docx)$)}")]
    public Task<IActionResult> ExamReport(int id, string format) => ExamFile(id, ReportKind.Exam, format, false);

    /// <summary>Öğrenci performans raporu. Varsayılan paylaşım biçimi (kimlikler gizli); ?kimlik=1 yalnızca öğretim elemanına kimlikli biçim.</summary>
    [HttpGet("exams/{id:int}/students-report.{format:regex(^(pdf|docx|xlsx)$)}")]
    public Task<IActionResult> StudentsReport(int id, string format, [FromQuery] int kimlik = 0) => ExamFile(id, ReportKind.Students, format, true, kimlik == 1);

    /// <summary>Ders öğrenme çıktısı raporu.</summary>
    [HttpGet("exams/{id:int}/outcomes-report.{format:regex(^(pdf|docx|xlsx)$)}")]
    public Task<IActionResult> OutcomesReport(int id, string format) => ExamFile(id, ReportKind.Outcomes, format, true);

    /// <summary>İyileştirme raporu: sınavların yapay zekâ değerlendirmesi + iyileştirme kayıtları.</summary>
    [HttpGet("courses/{id:int}/improvement-report.{format:regex(^(pdf|docx)$)}")]
    public async Task<IActionResult> ImprovementReport(int id, string format)
    {
        ReportExportService.TryParseFormat(format, out var f);
        var course = await _access.GetCourseForViewAsync(User, id);
        var doc = await _export.BuildImprovementDocumentAsync(course, await _access.IsReviewerViewAsync(User, id));
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f),
            ReportExportService.FileName(course, null, doc, f));
    }

    // ------------------------------------------------------------------ sürekli iyileştirme

    [HttpGet("courses/{id:int}/improvement")]
    public async Task<ImprovementDto> Improvement(int id)
    {
        var course = await _access.GetCourseForViewAsync(User, id);
        return await _improvement.GetAsync(course, await _access.IsReviewerViewAsync(User, id));   // [RAPOR] başkan/dekan: Taslak sınavlar katılmaz
    }

    [HttpPost("courses/{id:int}/improvement")]
    public async Task<ImprovementActionDto> CreateAction(int id, SaveImprovementRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        return await _improvement.CreateAsync(course, User, req);
    }

    [HttpPut("courses/{id:int}/improvement/{actionId:int}")]
    public async Task<ImprovementActionDto> UpdateAction(int id, int actionId, SaveImprovementRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        return await _improvement.UpdateAsync(course, actionId, req);
    }

    [HttpDelete("courses/{id:int}/improvement/{actionId:int}")]
    public async Task<IActionResult> DeleteAction(int id, int actionId)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        await _improvement.DeleteAsync(course, actionId);
        return NoContent();
    }
}
