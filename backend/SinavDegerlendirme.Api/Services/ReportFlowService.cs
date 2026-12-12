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
