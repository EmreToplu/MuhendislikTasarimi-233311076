using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Data;

/// <summary>
/// [RAPOR] Tek merkez: SaveChanges öncesi, değişen kayıtlar arasında sınav verisi (sınavın kendisi, cevap anahtarı, optik kayıt,
/// sonuç/not, bileşen notu, soru-çıktı eşleştirmesi) varsa ve sınavın raporu "Gönderildi" ise raporu Taslak'a döndürür
/// (<see cref="ReportFlow.StatusAfterDataChange"/>) ve ReportReturnedToDraft kaydı yazar. Durumu bu kayıtta açıkça değiştirilen
/// sınavlara (gönderim, revizyon isteği) dokunmaz. Bir sınav raporu Gönderildi'den çıkarsa, derse sınav eklenir/silinirse ya da
/// dönem planı/kesinleştirme değişirse dersin gönderilmiş dönem değerlendirmesi raporu da Taslak'a döner (TermReportReturnedToDraft).
/// </summary>
public static class ReportDraftGuard
{
    /// <summary>Bu kayıt tipi sınav verisidir; ait olduğu sınavın numarasını döner.</summary>
    internal static int? ExamIdOf(object entity) => entity switch
    {
        AnswerKey a => a.ExamId,
        OpticalRecord o => o.ExamId,
        ExamResult r => r.ExamId,
        QuestionOutcome q => q.ExamId,
        ExamProject p => p.ExamId,
        _ => null
    };

    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var touched = new HashSet<int>();
        var explicitChange = new HashSet<int>();
        var termCourses = new HashSet<int>();   // dönem raporu taslağa dönecek dersler
        foreach (var e in db.ChangeTracker.Entries())
        {
            if (e.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (e.Entity is Exam ex)
            {
                // Yeni ya da silinen sınav dönem değerlendirmesini değiştirir
                if (e.State != EntityState.Modified) { termCourses.Add(ex.CourseId); continue; }
                var st = e.Property(nameof(Exam.ReportStatus));
                if (st.IsModified)
                {
                    explicitChange.Add(ex.Id);
                    if ((ReportStatus)st.OriginalValue! == ReportStatus.Submitted && ex.ReportStatus != ReportStatus.Submitted) termCourses.Add(ex.CourseId);
                }
                if (e.Properties.Any(p => p.IsModified && !ReportFlow.IsReportField(p.Metadata.Name))) touched.Add(ex.Id);
            }
            else if (e.Entity is CourseEvaluationPlan plan) termCourses.Add(plan.CourseId);
            else if (e.Entity is TermResultSnapshot snap) termCourses.Add(snap.CourseId);
            else if (ExamIdOf(e.Entity) is { } id && id > 0) touched.Add(id);
        }
        touched.ExceptWith(explicitChange);
        if (touched.Count == 0 && termCourses.Count == 0) return;

        int? uid = null; string? uname = null; string? ip = null;
        var ctx = db.Http?.HttpContext;
        if (ctx?.User.Identity?.IsAuthenticated == true)
        {
            if (int.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)) uid = parsed;
            uname = ctx.User.FindFirstValue(ClaimTypes.Name);
            ip = ctx.Connection.RemoteIpAddress?.ToString();
        }
        void Log(string action, string entity, int entityId, int? deptId) => db.AuditLogs.Add(new AuditLog
        {
            At = DateTime.UtcNow, UserId = uid, UserName = uname ?? "(sistem)",
            Action = action, Entity = entity, EntityId = entityId.ToString(), Ip = ip, DepartmentId = deptId,
        });

        foreach (var id in touched)
        {
            var exam = await db.Exams.FindAsync(new object[] { id }, ct);
            if (exam == null || db.Entry(exam).State == EntityState.Deleted) continue;
            var next = ReportFlow.StatusAfterDataChange(exam.ReportStatus);
            if (next == exam.ReportStatus) continue;
            exam.ReportStatus = next;
            termCourses.Add(exam.CourseId);
            var deptId = await db.Courses.Where(c => c.Id == exam.CourseId).Select(c => c.DepartmentId).FirstOrDefaultAsync(ct);
            Log(AuditActions.ReportReturnedToDraft, "Exam", exam.Id, deptId);
        }

        foreach (var cid in termCourses)
        {
            var course = await db.Courses.FindAsync(new object[] { cid }, ct);
            if (course == null || db.Entry(course).State == EntityState.Deleted) continue;
            var next = ReportFlow.TermStatusAfterExamChange(course.TermReportStatus);
            if (next == course.TermReportStatus) continue;
            course.TermReportStatus = next;
            Log(AuditActions.TermReportReturnedToDraft, "Course", course.Id, course.DepartmentId);
        }
    }
}
