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
    private readonly QuestionBankService _bank;
    private readonly ImprovementService _improvement;

    public ReportExportController(CourseAccessService access, ReportExportService export, QuestionBankService bank, ImprovementService improvement)
    {
        _access = access;
        _export = export;
        _bank = bank;
        _improvement = improvement;
    }

    private async Task<IActionResult> ExamFile(int id, ReportKind kind, string format, bool allowXlsx)
    {
        if (!ReportExportService.TryParseFormat(format, out var f) || (f == ReportFormatKind.Xlsx && !allowXlsx))
            throw ApiException.NotFound("Bu rapor bu biçimde indirilemez.");
        var exam = await _access.GetExamForViewAsync(User, id, ExamService.IncludeAll);
        var doc = await _export.BuildExamDocumentAsync(exam, kind);
        var suffix = OpticalParser.ExamTypeName(exam.Type).Replace("ü", "u");
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f),
            ReportExportService.FileName(exam.Course, suffix, doc, f));
    }

    /// <summary>Sınav raporu (PDF/Word). Excel için mevcut report.xlsx (Analiz/Liste) kullanılır.</summary>
    [HttpGet("exams/{id:int}/report.{format:regex(^(pdf|docx)$)}")]
    public Task<IActionResult> ExamReport(int id, string format) => ExamFile(id, ReportKind.Exam, format, false);

    /// <summary>Öğrenci performans raporu (toplu; öğrenci kimlikleri gizlenir).</summary>
    [HttpGet("exams/{id:int}/students-report.{format:regex(^(pdf|docx|xlsx)$)}")]
    public Task<IActionResult> StudentsReport(int id, string format) => ExamFile(id, ReportKind.Students, format, true);

    /// <summary>Ders öğrenme çıktısı raporu.</summary>
    [HttpGet("exams/{id:int}/outcomes-report.{format:regex(^(pdf|docx|xlsx)$)}")]
    public Task<IActionResult> OutcomesReport(int id, string format) => ExamFile(id, ReportKind.Outcomes, format, true);

    /// <summary>İyileştirme raporu: sınavların yapay zekâ değerlendirmesi + iyileştirme kayıtları.</summary>
    [HttpGet("courses/{id:int}/improvement-report.{format:regex(^(pdf|docx)$)}")]
    public async Task<IActionResult> ImprovementReport(int id, string format)
    {
        ReportExportService.TryParseFormat(format, out var f);
        var course = await _access.GetCourseForViewAsync(User, id);
        var doc = await _export.BuildImprovementDocumentAsync(course);
        return File(ReportExportService.Render(doc, f), ReportExportService.ContentType(f),
            ReportExportService.FileName(course, null, doc, f));
    }

    // ------------------------------------------------------------------ soru bankası

    /// <summary>Soru bankası: yalnızca dersin öğretim elemanları, aynı ders kodunun tüm dönemlerini görür.</summary>
    [HttpGet("courses/{id:int}/question-bank")]
    public async Task<QuestionBankDto> QuestionBank(int id) => await _bank.GetAsync(await _access.GetCourseAsync(User, id));

    // ------------------------------------------------------------------ sürekli iyileştirme

    [HttpGet("courses/{id:int}/improvement")]
    public async Task<ImprovementDto> Improvement(int id) => await _improvement.GetAsync(await _access.GetCourseForViewAsync(User, id));

    [HttpPost("courses/{id:int}/improvement")]
    public async Task<ImprovementActionDto> CreateAction(int id, SaveImprovementRequest req)
        => await _improvement.CreateAsync(await _access.GetCourseAsync(User, id), User, req);

    [HttpPut("courses/{id:int}/improvement/{actionId:int}")]
    public async Task<ImprovementActionDto> UpdateAction(int id, int actionId, SaveImprovementRequest req)
        => await _improvement.UpdateAsync(await _access.GetCourseAsync(User, id), actionId, req);

    [HttpDelete("courses/{id:int}/improvement/{actionId:int}")]
    public async Task<IActionResult> DeleteAction(int id, int actionId)
    {
        await _improvement.DeleteAsync(await _access.GetCourseAsync(User, id), actionId);
        return NoContent();
    }
}
