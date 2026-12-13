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
    private readonly ReportFlowService _flow;   // [RAPOR]

    public ReportsController(CourseAccessService access, ReportService reports, TermService term, ExcelReportService excel,
        ExamAnalysisService analysis, TermGuard terms, ReportFlowService flow)
    {
        _flow = flow;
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
        var viewer = await _access.ViewerAsync(User, exam.CourseId);   // [RAPOR] rol bazlı kırpma
        dto = dto with
        {
            CanWrite = await _access.CanAccessAsync(User, exam.CourseId), Flow = await _flow.StatusAsync(exam, User),   // [RAPOR2] [RAPOR]
            Anomalies = ReportAccess.Anomalies(dto), Viewer = viewer.ToString(),
        };
        return ReportAccess.Redact(dto, viewer);
    }

    /// <summary>[RAPOR] Örnek kâğıt sayıları (her başarı grubundan 0-5 öğrenci; yalnızca dersi verenler).</summary>
    [HttpPut("exams/{id:int}/report/exemplars")]
    public async Task<ExemplarCountsRequest> SetExemplars(int id, ExemplarCountsRequest req) => await _flow.SetExemplarsAsync(User, id, req);

    /// <summary>[RAPOR] Dönem değerlendirmesi raporunun durumu ve sınav raporlarının rozetleri.</summary>
    [HttpGet("courses/{id:int}/term-report/flow")]
    public async Task<TermFlowDto> TermFlow(int id) => await _flow.TermStatusAsync(User, id);

    /// <summary>[RAPOR] Dönem değerlendirmesi raporunu gönderir (sorumlu; bütün sınav raporları gönderildikten sonra).</summary>
    [HttpPost("courses/{id:int}/term-report/submit")]
    public async Task<TermFlowDto> SubmitTerm(int id, ReportFlowRequest? req) => await _flow.SubmitTermAsync(User, id, req?.Note);

    /// <summary>[RAPOR] Gönderilmiş dönem raporundan revizyon ister (bölüm başkanı/dekanlık; not zorunlu).</summary>
    [HttpPost("courses/{id:int}/term-report/request-revision")]
    public async Task<TermFlowDto> RequestTermRevision(int id, ReportFlowRequest? req) => await _flow.RequestTermRevisionAsync(User, id, req?.Note);

    /// <summary>[RAPOR] Raporu bölüm başkanlığına gönderir (yalnızca sorumlu öğretim elemanı). Kapalı dönemde de yapılabilir.</summary>
    [HttpPost("exams/{id:int}/report/submit")]
    public async Task<ReportFlowDto> Submit(int id, ReportFlowRequest? req) => await _flow.SubmitAsync(User, id, req?.Note);

    /// <summary>[RAPOR] Gönderilmiş raporun düzeltilmesini ister (bölüm başkanı/dekanlık; not zorunlu, en çok 1000 karakter).</summary>
    [HttpPost("exams/{id:int}/report/request-revision")]
    public async Task<ReportFlowDto> RequestRevision(int id, ReportFlowRequest? req) => await _flow.RequestRevisionAsync(User, id, req?.Note);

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
        if (!ReportAccess.StudentLevel(await _access.ViewerAsync(User, exam.CourseId)))   // [RAPOR] öğrenci listesi içerir
            throw ApiException.Forbidden(ReportAccess.StudentLevelMessage);
        var (bytes, file) = await _excel.BuildAsync(exam, User.UserId());
        await this.LogReportDownloadAsync("Sınav raporu", "xlsx", exam.CourseId, exam.Id);   // [KAYIT]
        return File(bytes, XlsxType, file);
    }

    [HttpGet("courses/{id:int}/term")]
    public async Task<TermDto> Term(int id)
    {
        var course = await _access.GetCourseForViewAsync(User, id);   // [ROLLER] okuma
        var t = await _term.BuildAsync(course, await _access.IsReviewerViewAsync(User, id));   // [RAPOR]
        // [RAPOR] öğrenci bazlı dönem notları yalnızca dersi verenlere
        return ReportAccess.StudentLevel(await _access.ViewerAsync(User, id)) ? t : t with { Rows = new() };
    }

    [HttpGet("courses/{id:int}/term.xlsx")]
    public async Task<IActionResult> TermExcel(int id)
    {
        var course = await _access.GetCourseForViewAsync(User, id);   // [ROLLER] okuma
        if (!ReportAccess.StudentLevel(await _access.ViewerAsync(User, id))) throw ApiException.Forbidden(ReportAccess.StudentLevelMessage);
        var term = await _term.BuildAsync(course, await _access.IsReviewerViewAsync(User, id));   // [RAPOR]
        if (!term.Available) throw ApiException.BadRequest(term.Reason ?? "Dönem değerlendirmesi henüz açılmadı.");
        await this.LogReportDownloadAsync("Dönem notları", "xlsx", course.Id);   // [KAYIT]
        return File(TermService.ToExcel(course, term), XlsxType, $"{course.Code}_{course.AcademicYear}_Donem_Notlari.xlsx");
    }

    /// <summary>Aktif not aralıkları (harf notu açıklamaları için tüm kullanıcılara açık).</summary>
    [HttpGet("settings/grade-ranges")]
    public async Task<List<GradeRangeDto>> GradeRanges()
        => (await _term.ActiveRangesAsync()).Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList();
}
