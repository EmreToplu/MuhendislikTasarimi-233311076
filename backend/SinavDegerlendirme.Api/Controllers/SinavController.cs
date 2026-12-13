using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [SINAV] Not değişikliği geçmişi, optik yeniden ayrıştırma, ders değerlendirme planı, dönem kesinleştirme ve sürümlü kurallar.
/// Ders erişimi her uçta CourseAccessService ile denetlenir.
/// </summary>
[ApiController]
[Authorize]
[Route("api")]
public class SinavController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly ExamService _exams;
    private readonly TermService _term;
    private readonly TermGuard _terms;
    private readonly AuditService _audit;
    private readonly TermReportService _termReport; // [RAPOR2]

    public SinavController(AppDbContext db, CourseAccessService access, ExamService exams, TermService term, TermGuard terms, AuditService audit,
        TermReportService termReport)
    {
        _termReport = termReport;
        _terms = terms;
        _audit = audit;
        _db = db;
        _access = access;
        _exams = exams;
        _term = term;
    }

    // ------------------------------------------------------------------ Not değişikliği geçmişi

    /// <summary>Sınavdaki not değişiklikleri (eski/yeni değer, kullanıcı, tarih, gerekçe). studentNo verilirse o öğrenci (+ tüm sınıfı etkileyenler).</summary>
    [HttpGet("exams/{id:int}/grade-changes")]
    public async Task<List<GradeChangeDto>> GradeChanges(int id, [FromQuery] string? studentNo)
        => await _exams.GetChangesAsync(await _access.GetExamForViewAsync(User, id), studentNo);

    /// <summary>
    /// [KABUL] Bir toplu not değişikliğini geri alır (gerekçe zorunlu). Alanlar sonradan yeniden değiştiyse 409 UNDO_CONFLICT;
    /// proje değişikliği içeriyorsa 400 UNDO_UNSUPPORTED. Kapalı dönemde TERM_CLOSED.
    /// </summary>
    [HttpPost("exams/{id:int}/grade-changes/{batchId:guid}/undo")]
    public async Task<UndoGradeChangeResultDto> UndoGradeChange(int id, Guid batchId, UndoGradeChangeRequest req)
    {
        var exam = await _access.GetExamAsync(User, id, ExamService.IncludeAll);
        await _terms.EnsureWritableAsync(exam.CourseId);
        return await _exams.UndoGradeChangeAsync(exam, batchId, req.Reason, User);
    }

    /// <summary>Saklanan optik dosyayı sınavın şablon kopyasıyla (yoksa aktif şablonla) yeniden ayrıştırır.</summary>
    [HttpPost("exams/{id:int}/optical/reparse")]
    public async Task<IActionResult> Reparse(int id)
    {
        var exam = await _access.GetExamAsync(User, id, ExamService.IncludeAll);
        await _terms.EnsureWritableAsync(exam.CourseId);
        var n = await _exams.ReparseOpticalAsync(exam);
        return Ok(new { records = n });
    }

    // ------------------------------------------------------------------ Ders değerlendirme planı

    [HttpGet("courses/{id:int}/evaluation-plan")]
    public async Task<EvaluationPlanDto> GetPlan(int id)
    {
        var course = await _access.GetCourseForPageAsync(User, id);   // [ROLLER] ders sayfası verisi
        return await BuildPlanDtoAsync(course);
    }

    [HttpPut("courses/{id:int}/evaluation-plan")]
    public async Task<EvaluationPlanDto> SavePlan(int id, SaveEvaluationPlanRequest req)
    {
        var course = await _access.EnsureResponsibleAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        var weights = (req.Weights ?? new()).Where(w => w.Value > 0).ToDictionary(w => w.Key, w => w.Value);
        var err = EvaluationPlans.Validate(weights);
        if (err != null) throw ApiException.BadRequest(err);

        var plan = await _db.CourseEvaluationPlans.FirstOrDefaultAsync(p => p.CourseId == id);
        if (plan == null) _db.CourseEvaluationPlans.Add(plan = new CourseEvaluationPlan { CourseId = id });
        plan.WeightsJson = EvaluationPlans.SerializeWeights(weights);
        plan.MakeupRule = req.MakeupRule;
        plan.UpdatedAt = DateTime.UtcNow;
        plan.UpdatedBy = await RuleService.UserLabelAsync(_db, User.UserId());
        await _audit.LogAsync("EvaluationPlanChanged", "Course", id.ToString(), null, new { weights, req.MakeupRule }, null, course.DepartmentId);
        await _db.SaveChangesAsync();
        return await BuildPlanDtoAsync(course);
    }

    /// <summary>Ders planını siler; ders sistem varsayılanına (sürümlü kurallar) döner.</summary>
    [HttpDelete("courses/{id:int}/evaluation-plan")]
    public async Task<EvaluationPlanDto> ResetPlan(int id)
    {
        var course = await _access.EnsureResponsibleAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        var plan = await _db.CourseEvaluationPlans.FirstOrDefaultAsync(p => p.CourseId == id);
        if (plan != null)
        {
            _db.CourseEvaluationPlans.Remove(plan);
            await _db.SaveChangesAsync();
        }
        return await BuildPlanDtoAsync(course);
    }

    private async Task<EvaluationPlanDto> BuildPlanDtoAsync(Course course)
    {
        var rules = await RuleService.ResolveAsync(_db, course.AcademicYear, course.Semester);
        var plan = await _term.PlanOfAsync(course.Id);
        var planWeights = plan == null ? new() : EvaluationPlans.ParseWeights(plan.WeightsJson);
        var counts = await _db.Exams.Where(e => e.CourseId == course.Id).GroupBy(e => e.Type).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var options = EvaluationPlans.Keys.Select(k => new PlanComponentOptionDto(k, EvaluationPlans.Label(k),
            counts.Where(c => EvaluationPlans.KeyOf(c.Key) == k).Sum(c => c.N))).ToList();
        bool finalized = await _db.TermResultSnapshots.AnyAsync(s => s.CourseId == course.Id);
        return new EvaluationPlanDto(planWeights.Count > 0 ? planWeights : rules.Weights, plan?.MakeupRule, planWeights.Count == 0,
            rules.Weights, rules.Makeup, options, finalized);
    }

    // ------------------------------------------------------------------ Dönem kesinleştirme

    [HttpPost("courses/{id:int}/term/finalize")]
    public async Task<TermDto> Finalize(int id, FinalizeTermRequest req)
    {
        var course = await _access.EnsureResponsibleAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER] kapalı/arşivli dönemde kesinleştirilemez
        var dto = await _term.FinalizeAsync(course, req.Reason, await RuleService.UserLabelAsync(_db, User.UserId()));
        await _termReport.StoreOutcomesAsync(course); // [RAPOR2] dönem sonu çıktı başarısı da kesinleşir
        return dto;
    }

    [HttpGet("courses/{id:int}/term/snapshots")]
    public async Task<List<TermSnapshotInfoDto>> Snapshots(int id)
    {
        await _access.GetCourseForPageAsync(User, id);   // [ROLLER] ders sayfası verisi
        return (await _db.TermResultSnapshots.AsNoTracking().Where(s => s.CourseId == id)
                .OrderByDescending(s => s.FinalizedAt).ThenByDescending(s => s.Id).ToListAsync())
            .Select(s => new TermSnapshotInfoDto(s.Id, s.FinalizedAt, s.FinalizedBy, s.Reason)).ToList();
    }

    // ------------------------------------------------------------------ Sürümlü kurallar (yönetim paneli)

    /// <summary>Ağırlık, harf aralığı ve bütünleme kuralı sürümleri (yeniden eskiye). Yalnızca yöneticiler.</summary>
    [HttpGet("admin/rule-versions")]
    public async Task<List<RuleVersionDto>> RuleVersions()
    {
        await _access.EnsureDeanAsync(User, "Yönetim paneline yalnızca dekanlık yönetimi erişebilir."); // [YETKI] rol veritabanından
        return (await _db.RuleVersions.AsNoTracking().ToListAsync())
            .OrderByDescending(v => RuleVersioning.PeriodOrder(v.EffectiveYear, v.EffectiveSemester)).ThenByDescending(v => v.Id)
            .Select(v => new RuleVersionDto(v.Id, v.Kind, v.JsonValue, v.EffectiveYear, v.EffectiveSemester, v.EffectiveFrom, v.CreatedBy, v.CreatedAt)).ToList();
    }
}
