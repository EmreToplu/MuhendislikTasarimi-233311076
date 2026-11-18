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
    private readonly ExcelReportService _excel;
    private readonly ExamAnalysisService _analysis;
    private readonly TermGuard _terms;   // [ROLLER]

    public ReportsController(CourseAccessService access, ReportService reports, TermService term, ExcelReportService excel,
        ExamAnalysisService analysis, TermGuard terms)
    {
        _analysis = analysis;
        _terms = terms;
        _access = access;
        _reports = reports;
        _term = term;
        _excel = excel;
    }

    [HttpGet("exams/{id:int}/report")]
    public async Task<ReportDto> Report(int id)
    {
        var exam = await _access.GetExamForViewAsync(User, id, ExamService.IncludeAll);   // [ROLLER] okuma
        var dto = await _reports.BuildAsync(exam);
        return dto with { CanWrite = await _access.CanAccessAsync(User, exam.CourseId) };   // [RAPOR2]
    }

    /// <summary>Yapay zekâ ile kısa sınav analizi oluşturur ve kaydeder (tek Gemini isteği).</summary>
    [HttpPost("exams/{id:int}/report/analysis")]
    public async Task<ExamAnalysisDto> GenerateAnalysis(int id)
    {
        var exam = await _access.GetExamAsync(User, id, ExamService.IncludeAll);
        await _terms.EnsureWritableAsync(exam.CourseId);   // [ROLLER]
        return await _analysis.GenerateAsync(exam);
    }

    /// <summary>Öğretim üyesinin düzenlediği analiz metnini kaydeder.</summary>
    [HttpPut("exams/{id:int}/report/analysis")]
    public async Task<ExamAnalysisDto> SaveAnalysis(int id, SaveExamAnalysisRequest req)
    {
        var exam = await _access.GetExamAsync(User, id);
        await _terms.EnsureWritableAsync(exam.CourseId);   // [ROLLER]
        return await _analysis.SaveAsync(exam, req);
    }

    /// <summary>Sınav Başarısı Analiz ve Değerlendirme Formu (Analiz, Liste, İOK Kağıt).</summary>
    [HttpGet("exams/{id:int}/report.xlsx")]
    public async Task<IActionResult> ReportExcel(int id)
    {
        var exam = await _access.GetExamForViewAsync(User, id, ExamService.IncludeAll);   // [ROLLER] okuma
        var (bytes, file) = await _excel.BuildAsync(exam, User.UserId());
        return File(bytes, XlsxType, file);
    }

    [HttpGet("courses/{id:int}/term")]
    public async Task<TermDto> Term(int id) => await _term.BuildAsync(await _access.GetCourseForViewAsync(User, id));   // [ROLLER] okuma

    [HttpGet("courses/{id:int}/term.xlsx")]
    public async Task<IActionResult> TermExcel(int id)
    {
        var course = await _access.GetCourseForViewAsync(User, id);   // [ROLLER] okuma
        var term = await _term.BuildAsync(course);
        if (!term.Available) throw ApiException.BadRequest(term.Reason ?? "Dönem değerlendirmesi henüz açılmadı.");
        return File(TermService.ToExcel(course, term), XlsxType, $"{course.Code}_{course.AcademicYear}_Donem_Notlari.xlsx");
    }

    /// <summary>Aktif not aralıkları (harf notu açıklamaları için tüm kullanıcılara açık).</summary>
    [HttpGet("settings/grade-ranges")]
    public async Task<List<GradeRangeDto>> GradeRanges()
        => (await _term.ActiveRangesAsync()).Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList();
}
