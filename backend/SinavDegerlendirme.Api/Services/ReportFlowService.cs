using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR] Sınav raporunun bölüm başkanlığına gönderilmesi ve revizyon istenmesi. Kurallar <see cref="ReportFlow"/>'dadır;
/// sınav verisi değişince Taslak'a dönüş <see cref="ReportDraftGuard"/>'ta (SaveChanges öncesi) yapılır.
/// </summary>
public class ReportFlowService
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditService _audit;

    public ReportFlowService(AppDbContext db, CourseAccessService access, AuditService audit)
    {
        _db = db;
        _access = access;
        _audit = audit;
    }

    private async Task<(Exam Exam, Subject S, CourseScope C)> LoadAsync(ClaimsPrincipal user, int examId)
    {
        var exam = await _db.Exams.FirstOrDefaultAsync(e => e.Id == examId) ?? throw ApiException.NotFound("Sınav bulunamadı.");
        var (s, c) = await _access.GetContextAsync(user, exam.CourseId);
        if (s == null || c == null || !AccessRules.CanView(s.Value, c.Value))
            throw ApiException.Forbidden("Bu sınava erişim yetkiniz yok.");
        return (exam, s.Value, c.Value);
    }

    public async Task<ReportFlowDto> StatusAsync(Exam exam, ClaimsPrincipal user)
    {
        var (s, c) = await _access.GetContextAsync(user, exam.CourseId);
        return await ToDtoAsync(exam, s, c);
    }

    private async Task<ReportFlowDto> ToDtoAsync(Exam exam, Subject? s, CourseScope? c)
    {
        var ids = new[] { exam.ReportSubmittedByUserId, exam.ReportReviewedByUserId }.Where(x => x != null).Select(x => x!.Value).ToList();
        var names = ids.Count == 0 ? new Dictionary<int, string>()
            : (await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync()).ToDictionary(u => u.Id, u => u.DisplayName);
        string? Name(int? id) => id != null && names.TryGetValue(id.Value, out var n) ? n : null;
        return new ReportFlowDto(exam.ReportStatus, exam.ReportSubmittedAt, Name(exam.ReportSubmittedByUserId), exam.ReportReviewNote,
            exam.ReportReviewedAt, Name(exam.ReportReviewedByUserId),
            s != null && c != null && ReportFlow.CanSubmit(s.Value, c.Value, exam),
            s != null && c != null && ReportFlow.CanRequestRevision(s.Value, c.Value, exam.ReportStatus));
    }

    /// <summary>Raporu bölüm başkanlığına gönderir (yalnızca sorumlu öğretim elemanı; not isteğe bağlı). Kapalı dönem engellemez.</summary>
    public async Task<ReportFlowDto> SubmitAsync(ClaimsPrincipal user, int examId, string? note)
    {
        var (exam, s, c) = await LoadAsync(user, examId);
        if (!AccessRules.IsResponsible(s, c))
            throw ApiException.Forbidden("Raporu bölüm başkanlığına yalnızca dersin sorumlu öğretim elemanı gönderebilir.");
        if (exam.CompletedStep < 5)
            throw ApiException.BadRequest("Rapor, sınav girişinin 5 adımı tamamlandıktan sonra gönderilebilir.");
        if (!ReportFlow.CanSubmit(s, c, exam))
            throw ApiException.BadRequest("Bu raporun gönderilmesi gerekmiyor; zaten bölüm başkanlığına gönderilmiş.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > ReportFlow.MaxNoteLength })
            throw ApiException.BadRequest($"Not en çok {ReportFlow.MaxNoteLength} karakter olabilir.");

        var before = exam.ReportStatus;
        exam.ReportStatus = ReportStatus.Submitted;
        exam.ReportSubmittedAt = DateTime.UtcNow;
        exam.ReportSubmittedByUserId = s.UserId;
        // Önceki revizyon notu yanıtlandı sayılır; göndericinin notu (varsa) gözden geçirme alanında tutulmaz.
        exam.ReportReviewNote = null; exam.ReportReviewedAt = null; exam.ReportReviewedByUserId = null;
        await _audit.LogAsync(AuditActions.ReportSubmitted, "Exam", exam.Id.ToString(), new { Status = before },
            new { Status = ReportStatus.Submitted }, note, c.DepartmentId);   // LogAsync kaydeder
        return await ToDtoAsync(exam, s, c);
    }

    /// <summary>Örnek kâğıt sayılarını kaydeder (dersi verenler; her grup 0-5). Rapor durumunu değiştirmez.</summary>
    public async Task<ExemplarCountsRequest> SetExemplarsAsync(ClaimsPrincipal user, int examId, ExemplarCountsRequest req)
    {
        var (exam, s, c) = await LoadAsync(user, examId);
        if (!AccessRules.CanWrite(s, c)) throw ApiException.Forbidden("Örnek kâğıt sayılarını yalnızca dersi verenler değiştirebilir.");
        foreach (var n in new[] { req.High, req.Mid, req.Low })
            if (n < 0 || n > ReportFlow.MaxExemplars) throw ApiException.BadRequest($"Her gruptan 0 ile {ReportFlow.MaxExemplars} arasında öğrenci seçilebilir.");
        var before = new { High = exam.ReportExemplarHigh, Mid = exam.ReportExemplarMid, Low = exam.ReportExemplarLow };
        exam.ReportExemplarHigh = req.High; exam.ReportExemplarMid = req.Mid; exam.ReportExemplarLow = req.Low;
        await _audit.LogAsync(AuditActions.ExemplarCountsChanged, "Exam", exam.Id.ToString(), before,
            new { req.High, req.Mid, req.Low }, null, c.DepartmentId);
        return req;
    }

    // ------------------------------------------------------------------ dönem değerlendirmesi raporu

    /// <summary>Dönem raporu kilidine yalnızca ana sınavlar (vize, final, bütünleme) katılır; bileşenler ana sınavın notunun parçasıdır.</summary>
    private static List<Exam> MainExams(IEnumerable<Exam> exams) => exams.Where(e => e.ParentType == null && ComponentMix.IsMain(e.Type)).ToList();
    private static ReportFlow.ExamState[] StatesOf(IEnumerable<Exam> exams) => MainExams(exams).Select(e => new ReportFlow.ExamState(e.CompletedStep, e.ReportStatus)).ToArray();

    /// <summary>Sınav tarafı uygunsa dönem değerlendirmesinin açılıp açılmadığına da bakar.</summary>
    private static string? BlockReason(List<Exam> exams)
        => ReportFlow.TermBlockReason(StatesOf(exams))
           ?? (TermService.CanEvaluate(exams) ? null : "Dönem değerlendirmesi henüz açılmadı: Vize ve Final (ya da Vize ve Bütünleme) tamamlanmalıdır.");

    public async Task<TermFlowDto> TermStatusAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        var (s, c) = await _access.GetContextAsync(user, courseId);
        if (s == null || c == null || !AccessRules.CanView(s.Value, c.Value)) throw ApiException.Forbidden("Bu derse erişim yetkiniz yok.");
        return await ToTermDtoAsync(course, s.Value, c.Value);
    }

    private async Task<TermFlowDto> ToTermDtoAsync(Course course, Subject s, CourseScope c)
    {
        var exams = await _db.Exams.AsNoTracking().Where(e => e.CourseId == course.Id).OrderBy(e => e.Type).ThenBy(e => e.Sequence).ToListAsync();
        var ids = new[] { course.TermReportSubmittedByUserId, course.TermReportReviewedByUserId }.Where(x => x != null).Select(x => x!.Value).ToList();
        var names = ids.Count == 0 ? new Dictionary<int, string>()
            : (await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync()).ToDictionary(u => u.Id, u => u.DisplayName);
        string? Name(int? id) => id != null && names.TryGetValue(id.Value, out var n) ? n : null;
        var block = BlockReason(exams);
        bool writer = AccessRules.CanWrite(s, c);
        return new TermFlowDto(course.TermReportStatus, course.TermReportSubmittedAt, Name(course.TermReportSubmittedByUserId),
            course.TermReportReviewNote, course.TermReportReviewedAt, Name(course.TermReportReviewedByUserId),
            block == null && ReportFlow.CanSubmitTerm(s, c, course.TermReportStatus, StatesOf(exams)),
            course.TermReportStatus == ReportStatus.Submitted && !writer && AccessRules.CanView(s, c),
            writer ? block : null,
            // Başkan/dekan taslak sınavın varlığını görür ama tarihini görmez
            MainExams(exams).Select(e => new ExamFlowItemDto(e.Id, e.Type, e.Sequence, e.Title, e.CompletedStep, e.ReportStatus,
                writer || ReportFlow.IsReleased(e.ReportStatus) ? e.ReportSubmittedAt : null)).ToList());
    }

    public async Task<TermFlowDto> SubmitTermAsync(ClaimsPrincipal user, int courseId, string? note)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        var (s0, c0) = await _access.GetContextAsync(user, courseId);
        if (s0 == null || c0 == null || !AccessRules.CanView(s0.Value, c0.Value)) throw ApiException.Forbidden("Bu derse erişim yetkiniz yok.");
        var (s, c) = (s0.Value, c0.Value);
        if (!AccessRules.IsResponsible(s, c))
            throw ApiException.Forbidden("Dönem değerlendirmesi raporunu yalnızca dersin sorumlu öğretim elemanı gönderebilir.");
        var exams = await _db.Exams.Where(e => e.CourseId == courseId).ToListAsync();
        var block = BlockReason(exams);
        if (block != null) throw ApiException.BadRequest(block);
        if (course.TermReportStatus == ReportStatus.Submitted)
            throw ApiException.BadRequest("Dönem değerlendirmesi raporu zaten gönderilmiş.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > ReportFlow.MaxNoteLength })
            throw ApiException.BadRequest($"Not en çok {ReportFlow.MaxNoteLength} karakter olabilir.");

        var before = course.TermReportStatus;
        course.TermReportStatus = ReportStatus.Submitted;
        course.TermReportSubmittedAt = DateTime.UtcNow;
        course.TermReportSubmittedByUserId = s.UserId;
        course.TermReportReviewNote = null; course.TermReportReviewedAt = null; course.TermReportReviewedByUserId = null;
        await _audit.LogAsync(AuditActions.TermReportSubmitted, "Course", course.Id.ToString(), new { Status = before },
            new { Status = ReportStatus.Submitted }, note, c.DepartmentId);
        return await ToTermDtoAsync(course, s, c);
    }

    public async Task<TermFlowDto> RequestTermRevisionAsync(ClaimsPrincipal user, int courseId, string? note)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        var (s0, c0) = await _access.GetContextAsync(user, courseId);
        if (s0 == null || c0 == null || !AccessRules.CanView(s0.Value, c0.Value) || AccessRules.CanWrite(s0.Value, c0.Value))
            throw ApiException.Forbidden("Revizyonu yalnızca dersin bölüm başkanı ya da dekanlık isteyebilir.");
        var (s, c) = (s0.Value, c0.Value);
        if (course.TermReportStatus != ReportStatus.Submitted)
            throw ApiException.BadRequest(course.TermReportStatus == ReportStatus.Draft
                ? ReportFlow.TermNotSubmittedMessage : "Bu rapor için zaten revizyon istendi.");
        var err = ReportFlow.CheckRevisionNote(note);
        if (err != null) throw ApiException.BadRequest(err);

        course.TermReportStatus = ReportStatus.RevisionRequested;
        course.TermReportReviewNote = note!.Trim();
        course.TermReportReviewedAt = DateTime.UtcNow;
        course.TermReportReviewedByUserId = s.UserId;
        await _audit.LogAsync(AuditActions.TermReportRevisionRequested, "Course", course.Id.ToString(), new { Status = ReportStatus.Submitted },
            new { Status = ReportStatus.RevisionRequested }, course.TermReportReviewNote, c.DepartmentId);
        return await ToTermDtoAsync(course, s, c);
    }

    /// <summary>Gönderilmiş raporun düzeltilmesini ister (bölüm başkanı/dekanlık; not zorunlu). Kapalı dönem engellemez.</summary>
    public async Task<ReportFlowDto> RequestRevisionAsync(ClaimsPrincipal user, int examId, string? note)
    {
        var (exam, s, c) = await LoadAsync(user, examId);
        if (AccessRules.CanWrite(s, c) || !AccessRules.CanView(s, c))
            throw ApiException.Forbidden("Revizyonu yalnızca dersin bölüm başkanı ya da dekanlık isteyebilir.");
        if (!ReportFlow.CanRequestRevision(s, c, exam.ReportStatus))
            throw ApiException.BadRequest(exam.ReportStatus == ReportStatus.Draft
                ? ReportFlow.NotSubmittedMessage : "Bu rapor için revizyon istenemez; rapor gönderilmiş durumda değil.");
        var err = ReportFlow.CheckRevisionNote(note);
        if (err != null) throw ApiException.BadRequest(err);

        var before = exam.ReportStatus;
        exam.ReportStatus = ReportStatus.RevisionRequested;
        exam.ReportReviewNote = note!.Trim();
        exam.ReportReviewedAt = DateTime.UtcNow;
        exam.ReportReviewedByUserId = s.UserId;
        await _audit.LogAsync(AuditActions.ReportRevisionRequested, "Exam", exam.Id.ToString(), new { Status = before },
            new { Status = ReportStatus.RevisionRequested }, exam.ReportReviewNote, c.DepartmentId);
        return await ToDtoAsync(exam, s, c);
    }
}
