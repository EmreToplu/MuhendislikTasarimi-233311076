using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services.Reports;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR] Sürekli iyileştirme (MÜDEK): kararlaştırılan önlemler ve sonraki dönemdeki etkileri.
/// Kayıtlar ders koduna bağlıdır; aynı ders kodunun sonraki dönemlerinde açık önlemler listelenir ve
/// takip oranı (aynı çıktının o dönemdeki başarı oranı) otomatik önerilir.
/// </summary>
public class ImprovementService
{
    private readonly AppDbContext _db;
    private readonly ReportService _reports;

    private readonly AuditService? _audit;
    public ImprovementService(AppDbContext db, ReportService reports, AuditService? audit = null)
    {
        _audit = audit;
        _db = db;
        _reports = reports;
    }

    /// <summary>Akademik yıl + dönem sıralama anahtarı: "2025-2026" Güz → 2025*10+0.</summary>
    public static int TermKey(string academicYear, Semester s)
    {
        int y = int.TryParse(academicYear.Split('-')[0], out var v) ? v : 0;
        return y * 10 + (int)s;
    }

    private async Task<List<Exam>> CompletedExamsAsync(Course course) =>
        await ExamService.IncludeAll(_db.Exams.Include(e => e.Course)).Where(e => e.CourseId == course.Id && e.CompletedStep >= 5).ToListAsync();

    /// <summary>Bu dersin tamamlanmış sınavlarından çıktı başarı oranları: (sınav türü, çıktı kodu) → oran, ve çıktı kodu → ortalama.</summary>
    private async Task<(Dictionary<(ExamType, string), double> ByExam, Dictionary<string, double> Mean)> RatesAsync(List<Exam> exams)
    {
        var byExam = new Dictionary<(ExamType, string), double>();
        foreach (var e in exams)
            foreach (var o in (await _reports.BuildAsync(e)).Outcomes)
                byExam[(e.Type, o.Code)] = o.SuccessRate;
        var mean = byExam.GroupBy(kv => kv.Key.Item2).ToDictionary(g => g.Key, g => Math.Round(g.Average(x => x.Value), 1, MidpointRounding.AwayFromZero));
        return (byExam, mean);
    }

    public async Task<ImprovementDto> GetAsync(Course course)
    {
        var actions = await _db.ImprovementActions.Where(a => a.CourseCode == course.Code)
            .OrderByDescending(a => a.DecidedAt).ToListAsync();
        var exams = await CompletedExamsAsync(course);
        var (byExam, mean) = await RatesAsync(exams);
        int now = TermKey(course.AcademicYear, course.Semester);

        // Önlemin alındığı sınavın türü (sonraki dönemde aynı türdeki sınavla karşılaştırmak için)
        var examTypes = await _db.Exams.Where(e => actions.Select(a => a.ExamId).Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Type);

        var dtos = actions.Select(a =>
        {
            bool earlier = TermKey(a.AcademicYear, a.Semester) < now;
            double? suggested = null;
            if (earlier && a.OutcomeCode != null)
            {
                if (a.ExamId is { } id && examTypes.TryGetValue(id, out var t) && byExam.TryGetValue((t, a.OutcomeCode), out var same)) suggested = same;
                else if (mean.TryGetValue(a.OutcomeCode, out var m)) suggested = m;
            }
            string? label = a.ExamId is { } eid && examTypes.TryGetValue(eid, out var et) ? $"{a.AcademicYear} {ReportBuilders.SemesterName(a.Semester)} {Logic.OpticalParser.ExamTypeName(et)}" : null;
            return new ImprovementActionDto(a.Id, a.CourseCode, a.AcademicYear, a.Semester, a.ExamId, label, a.OutcomeCode, a.Problem, a.Action,
                a.DecidedBy, a.DecidedAt, a.Status, a.EffectNote, a.BaselineRate, a.FollowUpRate, suggested,
                earlier && a.Status != ImprovementStatus.Evaluated);
        }).ToList();

        var codes = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).OrderBy(o => o.Code).Select(o => o.Code).ToListAsync();
        return new ImprovementDto(course.Code, course.Name, course.AcademicYear, course.Semester, dtos,
            exams.Select(e => new ImprovementExamOptionDto(e.Id, e.Type, true)).OrderBy(e => e.Type).ToList(), codes,
            mean.Select(kv => new ImprovementOutcomeRateDto(kv.Key, kv.Value)).OrderBy(x => x.Code).ToList());
    }

    private static void Validate(SaveImprovementRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Problem)) throw ApiException.BadRequest("Sorun / tespit alanı boş olamaz.");
        if (string.IsNullOrWhiteSpace(req.Action)) throw ApiException.BadRequest("Alınan önlem alanı boş olamaz.");
        if (req.BaselineRate is < 0 or > 100 || req.FollowUpRate is < 0 or > 100)
            throw ApiException.BadRequest("Başarı oranları 0 ile 100 arasında olmalıdır.");
        if (!Enum.IsDefined(req.Status)) throw ApiException.BadRequest("Geçersiz durum.");
    }

    public async Task<ImprovementActionDto> CreateAsync(Course course, ClaimsPrincipal user, SaveImprovementRequest req)
    {
        Validate(req);
        var me = await _db.Users.FirstAsync(u => u.Id == user.UserId());
        var action = new ImprovementAction
        {
            CourseCode = course.Code, AcademicYear = course.AcademicYear, Semester = course.Semester,
            DecidedBy = me.DisplayName, DecidedAt = DateTime.UtcNow,
        };
        await ApplyAsync(course, action, req);
        _db.ImprovementActions.Add(action);
        await _db.SaveChangesAsync();
        if (_audit != null) await _audit.LogAsync("ImprovementCreated", "ImprovementAction", action.Id.ToString(), null, req, null, course.DepartmentId);
        return (await GetAsync(course)).Actions.First(a => a.Id == action.Id);
    }

    public async Task<ImprovementActionDto> UpdateAsync(Course course, int actionId, SaveImprovementRequest req)
    {
        Validate(req);
        var action = await _db.ImprovementActions.FirstOrDefaultAsync(a => a.Id == actionId && a.CourseCode == course.Code)
                     ?? throw ApiException.NotFound("İyileştirme kaydı bulunamadı.");
        var before = new { action.Problem, action.Action, action.Status, action.EffectNote, action.FollowUpRate };
        await ApplyAsync(course, action, req);
        if (_audit != null) await _audit.LogAsync("ImprovementUpdated", "ImprovementAction", action.Id.ToString(), before, req, null, course.DepartmentId);
        await _db.SaveChangesAsync();
        return (await GetAsync(course)).Actions.First(a => a.Id == action.Id);
    }

    public async Task DeleteAsync(Course course, int actionId)
    {
        var action = await _db.ImprovementActions.FirstOrDefaultAsync(a => a.Id == actionId && a.CourseCode == course.Code)
                     ?? throw ApiException.NotFound("İyileştirme kaydı bulunamadı.");
        _db.ImprovementActions.Remove(action);
        if (_audit != null) await _audit.LogAsync("ImprovementDeleted", "ImprovementAction", action.Id.ToString(), new { action.Problem, action.Action }, null, null, course.DepartmentId);
        await _db.SaveChangesAsync();
    }

    private async Task ApplyAsync(Course course, ImprovementAction a, SaveImprovementRequest req)
    {
        var outcome = string.IsNullOrWhiteSpace(req.OutcomeCode) ? null : req.OutcomeCode.Trim();
        if (outcome != null && !await _db.LearningOutcomes.AnyAsync(o => o.CourseCode == course.Code && o.Code == outcome))
            throw ApiException.BadRequest($"{outcome} kodlu öğrenme çıktısı bu derste tanımlı değil.");

        // Sınav: yeni kayıtta bu dersin sınavı olmalı; düzenlemede eski dönemin sınavı korunur
        if (req.ExamId != a.ExamId)
        {
            if (req.ExamId is { } eid && !await _db.Exams.AnyAsync(e => e.Id == eid && e.CourseId == course.Id))
                throw ApiException.BadRequest("Seçilen sınav bu derse ait değil.");
            a.ExamId = req.ExamId;
        }
        a.OutcomeCode = outcome;
        a.Problem = req.Problem.Trim();
        a.Action = req.Action.Trim();
        a.Status = req.Status;
        a.EffectNote = (req.EffectNote ?? "").Trim();
        a.FollowUpRate = req.FollowUpRate;
        a.BaselineRate = req.BaselineRate;

        // Başlangıç oranı boşsa, seçilen sınavın o çıktıdaki başarısı otomatik yazılır
        if (a.BaselineRate == null && a.ExamId is { } id && outcome != null)
        {
            var exam = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course)).FirstOrDefaultAsync(e => e.Id == id);
            if (exam is { CompletedStep: >= 5 })
                a.BaselineRate = (await _reports.BuildAsync(exam)).Outcomes.FirstOrDefault(o => o.Code == outcome)?.SuccessRate;
        }
    }
}
