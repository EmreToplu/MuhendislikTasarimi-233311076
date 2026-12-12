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
/// [ROLLER] Yardımcı öğretim elemanı: dersin sorumlu öğretim elemanı ya da bölüm başkanı atar ve yetkisini kaldırır.
/// Yardımcı sınav, puanlama, eşleştirme ve rapor işlemlerini yapar; başka yardımcı atayamaz, ders bilgilerini değiştiremez.
/// </summary>
[ApiController]
[Authorize]
[Route("api/courses/{courseId:int}/assistants")]
public class AssistantsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditService _audit;
    private readonly TermGuard _terms;

    public AssistantsController(AppDbContext db, CourseAccessService access, AuditService audit, TermGuard terms)
    {
        _terms = terms;
        _db = db;
        _access = access;
        _audit = audit;
    }

    [HttpGet]
    public async Task<List<AssistantDto>> List(int courseId)
    {
        await _access.GetCourseForViewAsync(User, courseId);   // atanmış yardımcıları dersi görebilen herkes görür
        var rows = await _db.CourseInstructors.Include(ci => ci.User)
            .Where(ci => ci.CourseId == courseId && ci.Role == CourseRole.Assistant)
            .OrderBy(ci => ci.AssignedAt).ToListAsync();
        var byIds = rows.Where(r => r.AssignedByUserId != null).Select(r => r.AssignedByUserId!.Value).Distinct().ToList();
        var assigners = (await _db.Users.Where(u => byIds.Contains(u.Id)).ToListAsync()).ToDictionary(u => u.Id, u => u.DisplayName);
        var depts = await DepartmentNamesAsync(rows.Select(r => r.User.DepartmentId));
        return rows.Select(r => new AssistantDto(r.UserId, r.User.DisplayName, r.User.Email, r.User.StaffNo,
            r.User.DepartmentId != null ? depts.GetValueOrDefault(r.User.DepartmentId.Value) : null, r.AssignedAt,
            r.AssignedByUserId != null ? assigners.GetValueOrDefault(r.AssignedByUserId.Value) : null)).ToList();
    }

    /// <summary>Yardımcıyı dersin sorumlu öğretim elemanı ya da dersin bölümünün başkanı atar / kaldırır.</summary>
    private async Task<(Course Course, Subject Actor)> EnsureCanManageAsync(int courseId)
    {
        var course = await _access.GetCourseForViewAsync(User, courseId);
        var actor = (await _access.GetSubjectAsync(User))!.Value;
        var scope = (await _access.GetScopeAsync(courseId, actor.UserId))!.Value;
        if (!AccessRules.CanManageAssistants(actor, scope))
            throw ApiException.Forbidden("Derse yardımcıyı dersin sorumlu öğretim elemanı ya da bölüm başkanı atar.");
        return (course, actor);
    }

    /// <summary>Yardımcı olarak atanabilecek hesapları arar (ad, e-posta, personel no): aktif Yardımcı hesapları, derste henüz yer almayanlar.</summary>
    [HttpGet("candidates")]
    public async Task<List<AssistantCandidateDto>> Candidates(int courseId, [FromQuery] string? q)
    {
        await EnsureCanManageAsync(courseId);
        var me = await _access.GetSubjectAsync(User);
        var inCourse = _db.CourseInstructors.Where(ci => ci.CourseId == courseId).Select(ci => ci.UserId);
        var courseDeptId = await _db.Courses.Where(c => c.Id == courseId).Select(c => c.DepartmentId).FirstOrDefaultAsync();
        courseDeptId ??= me!.Value.DepartmentId;   // dersin bölümü yoksa atayan kişinin bölümü
        // Yardımcı olarak yalnızca Yardımcı Öğretim Elemanı hesapları (bölüm başkanı tarafından açılır) seçilebilir.
        var query = _db.Users.Where(u => u.IsActive && u.Role == UserRole.Assistant && !inCourse.Contains(u.Id)
                                         && (courseDeptId == null || u.DepartmentId == courseDeptId)
                                         && (me!.Value.FacultyId == null || u.FacultyId == null || u.FacultyId == me.Value.FacultyId));
        var text = (q ?? "").Trim().ToLower();
        if (text.Length > 0)
            query = query.Where(u => (u.Title + " " + u.FullName).ToLower().Contains(text) || u.Email.ToLower().Contains(text) || u.StaffNo.ToLower().Contains(text));
        var users = await query.OrderBy(u => u.FullName).Take(20).ToListAsync();
        var depts = await DepartmentNamesAsync(users.Select(u => u.DepartmentId));
        return users.Select(u => new AssistantCandidateDto(u.Id, u.DisplayName, u.Email, u.StaffNo,
            u.DepartmentId != null ? depts.GetValueOrDefault(u.DepartmentId.Value) : null)).ToList();
    }

    [HttpPost]
    public async Task<AssistantDto> Add(int courseId, AddAssistantRequest req)
    {
        var (course, actor) = await EnsureCanManageAsync(courseId);
        await _terms.EnsureWritableAsync(courseId);   // [ROLLER] kapalı/arşivli dönemde atama yapılamaz
        var scope = (await _access.GetScopeAsync(courseId, actor.UserId))!.Value;
        var target = await _db.Users.FirstOrDefaultAsync(u => u.Id == req.UserId) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        var current = await _db.CourseInstructors.Where(ci => ci.CourseId == courseId && ci.UserId == target.Id)
            .Select(ci => (CourseRole?)ci.Role).FirstOrDefaultAsync();
        var error = AccessRules.CheckAssistantAssignment(actor, scope, new Subject(target.Role, target.Id, target.DepartmentId, target.FacultyId), target.IsActive, current);
        if (error != null) throw ApiException.BadRequest(error);

        var ci = new CourseInstructor { CourseId = courseId, UserId = target.Id, Role = CourseRole.Assistant, AssignedByUserId = actor.UserId, AssignedAt = DateTime.UtcNow };
        _db.CourseInstructors.Add(ci);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.AssistantAssigned, "CourseInstructor", $"{courseId}:{target.Id}", null,
            new { CourseId = courseId, course.Code, UserId = target.Id, target.Email, Role = CourseRole.Assistant }, null, course.DepartmentId);
        var depts = await DepartmentNamesAsync(new[] { target.DepartmentId });
        return new AssistantDto(target.Id, target.DisplayName, target.Email, target.StaffNo,
            target.DepartmentId != null ? depts.GetValueOrDefault(target.DepartmentId.Value) : null, ci.AssignedAt, null);
    }

    [HttpDelete("{userId:int}")]
    public async Task<IActionResult> Remove(int courseId, int userId)
    {
        var (course, _) = await EnsureCanManageAsync(courseId);
        await _terms.EnsureWritableAsync(courseId);
        var ci = await _db.CourseInstructors.Include(x => x.User)
                     .FirstOrDefaultAsync(x => x.CourseId == courseId && x.UserId == userId && x.Role == CourseRole.Assistant)
                 ?? throw ApiException.NotFound("Bu kullanıcı dersin yardımcısı değil.");
        _db.CourseInstructors.Remove(ci);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.AssistantRemoved, "CourseInstructor", $"{courseId}:{userId}",
            new { CourseId = courseId, course.Code, UserId = userId, ci.User.Email, Role = CourseRole.Assistant }, null, null, course.DepartmentId);
        return NoContent();
    }

    private async Task<Dictionary<int, string>> DepartmentNamesAsync(IEnumerable<int?> ids)
    {
        var list = ids.Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
        return await _db.Departments.Where(d => list.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name);
    }
}
