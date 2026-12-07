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
/// [ROLLER] Bölüm paneli (/bolum). Bölüm başkanı kendi bölümünün derslerini ve sınav tamamlanma durumunu görür
/// (salt-okuma) ve bölümdeki derslere öğretim elemanı atar. Dekanlık raporlama amacıyla fakültesindeki bölümleri görür.
/// </summary>
[ApiController]
[Authorize]
[Route("api/department")]
public class DepartmentController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditService _audit;
    private readonly BolognaCatalogService _catalog;

    public DepartmentController(AppDbContext db, CourseAccessService access, AuditService audit, BolognaCatalogService catalog)
    {
        _db = db;
        _access = access;
        _audit = audit;
        _catalog = catalog;
    }

    private async Task<Subject> EnsureViewerAsync()
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !(AccessRules.IsDean(s.Value.Role) || s.Value.Role == UserRole.DepartmentHead))
            throw ApiException.Forbidden("Bölüm paneline yalnızca bölüm başkanları ve dekanlık erişebilir.");
        return s.Value;
    }

    private async Task<Department> ResolveAsync(Subject s, int? departmentId)
    {
        var id = s.Role == UserRole.DepartmentHead ? s.DepartmentId : departmentId;
        if (id == null) throw ApiException.BadRequest(s.Role == UserRole.DepartmentHead ? "Bir bölüme bağlı değilsiniz." : "Bir bölüm seçin.");
        var dept = await _db.Departments.Include(d => d.Faculty).FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (!AccessRules.CanViewDepartment(s, dept.Id, dept.FacultyId))
            throw ApiException.Forbidden("Bu bölüme erişim yetkiniz yok.");
        return dept;
    }

    /// <summary>Kullanıcının görebildiği bölümler (başkan: kendi bölümü; dekanlık: fakültesindeki bölümler).</summary>
    [HttpGet("list")]
    public async Task<List<DepartmentDto>> List()
    {
        var s = await EnsureViewerAsync();
        var q = _db.Departments.AsQueryable();
        if (s.Role == UserRole.DepartmentHead) q = q.Where(d => d.Id == s.DepartmentId);
        else if (s.FacultyId != null) q = q.Where(d => d.FacultyId == s.FacultyId);
        var depts = await q.OrderBy(d => d.Name).ToListAsync();
        return depts.Select(d => new DepartmentDto(d.Id, d.FacultyId, d.Name, d.Code, d.HeadUserId, null, 0, 0)).ToList();
    }

    /// <summary>Bölümün veritabanındaki Bologna ders kataloğu (başkan: kendi bölümü; dekanlık: departmentId).</summary>
    [HttpGet("catalog")]
    public async Task<DepartmentCatalogResponse> Catalog([FromQuery] int? departmentId)
    {
        var s = await EnsureViewerAsync();
        var dept = await ResolveAsync(s, departmentId);
        return await _catalog.ReadAsync(dept);
    }

    private async Task<Department> EnsureHeadDepartmentAsync(string what)
    {
        var s = await EnsureViewerAsync();
        if (s.Role != UserRole.DepartmentHead) throw ApiException.Forbidden($"{what} bölüm başkanı yapar.");
        return await ResolveAsync(s, null);
    }

    private async Task<CatalogSyncResultDto> SyncAsync(Department dept, string url, bool overwriteEdited, string reason)
    {
        var fetched = await _catalog.FetchAsync(url);
        var before = dept.BolognaUrl;
        var (added, kept) = await _catalog.ReplaceCatalogAsync(dept, url, fetched, overwriteEdited);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", dept.Id.ToString(), before == dept.BolognaUrl ? null : new { BolognaUrl = before },
            new { dept.BolognaUrl, Courses = added, KeptEdited = kept, Outcomes = fetched.Outcomes.Values.Sum(o => o.Count), OutcomeFailures = fetched.OutcomeFailures.Count },
            reason, dept.Id);
        return new CatalogSyncResultDto(await _catalog.ReadAsync(dept), added, kept, fetched.OutcomeFailures);
    }

    /// <summary>
    /// Bölüm başkanı: kayıtlı Bologna "Dersler" adresinden ders kodlarını, adlarını ve her dersin öğrenim çıktılarını çeker.
    /// Elle düzenlenmiş dersler <c>overwriteEdited</c> verilmedikçe korunur.
    /// </summary>
    [HttpPost("bologna-sync")]
    public async Task<CatalogSyncResultDto> SyncBologna([FromQuery] bool overwriteEdited = false)
    {
        var dept = await EnsureHeadDepartmentAsync("Bologna'dan ders getirme işlemini");
        if (string.IsNullOrWhiteSpace(dept.BolognaUrl))
            throw ApiException.BadRequest("Bu bölüm için kayıtlı bir Bologna adresi yok. Önce kaynak adresini girin.");
        return await SyncAsync(dept, dept.BolognaUrl, overwriteEdited, "Bologna'dan dersler getirildi");
    }

    /// <summary>Bölüm başkanı: kaynak (Bologna "Dersler") adresini değiştirir ve kataloğu yeni adresten getirir. Sayfa okunamazsa adres değişmez.</summary>
    [HttpPut("bologna-url")]
    public async Task<CatalogSyncResultDto> SaveBolognaUrl(SaveBolognaUrlRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Kaynak adresini");
        var err = BolognaCatalogParser.ValidateUrl(req.Url, out _);
        if (err != null) throw ApiException.BadRequest(err);
        return await SyncAsync(dept, req.Url!.Trim(), req.OverwriteEdited, "Bologna kaynak adresi değiştirildi");
    }

    /// <summary>Bölüm başkanı: katalogdaki bir dersin bilgilerini ve öğrenim çıktılarını düzenler.</summary>
    [HttpPut("catalog/courses/{id:int}")]
    public async Task<DepartmentCatalogDto> UpdateCatalogCourse(int id, SaveCatalogCourseRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Katalog düzenlemesini");
        var before = await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).FirstOrDefaultAsync(c => c.Id == id && c.DepartmentId == dept.Id);
        var c = await _catalog.UpdateCourseAsync(dept.Id, id, req);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "DepartmentCatalogCourse", id.ToString(),
            before == null ? null : BolognaCatalogService.ToDto(before), BolognaCatalogService.ToDto(c), "Katalog dersi düzenlendi", dept.Id);
        return BolognaCatalogService.ToDto(c);
    }

    [HttpGet("overview")]
    public async Task<DeptOverviewDto> Overview([FromQuery] int? departmentId, [FromQuery] string? year)
    {
        var s = await EnsureViewerAsync();
        var dept = await ResolveAsync(s, departmentId);

        var years = await _db.Courses.Where(c => c.DepartmentId == dept.Id).Select(c => c.AcademicYear).Distinct().ToListAsync();
        var current = CoursesController.CurrentAcademicYear();
        if (!years.Contains(current)) years.Add(current);
        years = years.OrderByDescending(y => y).ToList();
        year = string.IsNullOrWhiteSpace(year) ? current : year;
        var all = year.Equals("all", StringComparison.OrdinalIgnoreCase);

        var courses = await _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .Where(c => c.DepartmentId == dept.Id && (all || c.AcademicYear == year))
            .OrderBy(c => c.Code).ToListAsync();

        var courseDtos = courses.OrderByDescending(c => c.AcademicYear).ThenBy(c => c.Semester).ThenBy(c => c.Code).Select(c => new DeptCourseDto(
            c.Id, c.Code, c.Name, c.AcademicYear, c.Semester, c.ClassLevel,
            c.Instructors.OrderBy(i => i.Role).ThenBy(i => i.User.FullName).Select(i => new DeptInstructorDto(i.UserId, i.User.DisplayName, i.User.Email, i.Role)).ToList(),
            c.Exams.OrderBy(e => e.Type).Select(e =>
            {
                var present = e.Results.Where(r => !r.Absent).ToList();
                double? avg = e.CompletedStep >= 5 && present.Count > 0 ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
                return new DeptExamDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg);
            }).ToList(),
            TermService.CanEvaluate(c.Exams))).ToList();

        var people = (await _db.Users.Where(u => u.IsActive && u.DepartmentId == dept.Id && u.Role != UserRole.Dean).OrderBy(u => u.FullName).ToListAsync())
            .Select(u => new DeptPersonDto(u.Id, u.DisplayName, u.Email, u.Role)).ToList();

        var head = dept.HeadUserId != null ? await _db.Users.FirstOrDefaultAsync(u => u.Id == dept.HeadUserId) : null;
        var deptDto = new DepartmentDto(dept.Id, dept.FacultyId, dept.Name, dept.Code, dept.HeadUserId, head?.DisplayName, courseDtos.Count, people.Count);
        return new DeptOverviewDto(deptDto, dept.Faculty.Name, all ? "all" : year, years, courseDtos, people, s.Role == UserRole.DepartmentHead);
    }

    /// <summary>Bölüm başkanı: bölümündeki dersin sorumlu öğretim elemanlarını belirler (yardımcılar korunur). En az bir kişi seçilmelidir.</summary>
    [HttpPut("courses/{courseId:int}/instructors")]
    public async Task<DeptCourseDto> SetInstructors(int courseId, SetCourseInstructorsRequest req)
    {
        var s = await EnsureViewerAsync();
        var course = await _db.Courses.Include(c => c.Instructors).FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!AccessRules.CanAssignInstructors(s, course.DepartmentId))
            throw ApiException.Forbidden("Öğretim elemanını yalnızca dersin bölümünün başkanı atayabilir; bölüm dışındaki derslere atama yapılamaz.");

        var wanted = (req.UserIds ?? new()).Distinct().ToHashSet();
        if (wanted.Count == 0) throw ApiException.BadRequest("Derse en az bir sorumlu öğretim elemanı atanmalıdır.");
        var users = await _db.Users.Where(u => wanted.Contains(u.Id)).ToListAsync();
        if (users.Count != wanted.Count) throw ApiException.BadRequest("Geçersiz kullanıcı seçimi.");
        // Derste zaten görevli olanlar korunabilir; yeni eklenenler kendi bölümünden, aktif ve ders verebilen kullanıcı olmalı
        var already = course.Instructors.Select(i => i.UserId).ToHashSet();
        if (users.Any(u => !already.Contains(u.Id) && (!u.IsActive || u.DepartmentId != s.DepartmentId || !AccessRules.CanBeResponsible(u.Role))))
            throw ApiException.BadRequest("Yalnızca kendi bölümünüzdeki aktif öğretim elemanları sorumlu olarak atanabilir.");

        // Yardımcılar: bölümdeki aktif Yardımcı Öğretim Elemanı hesapları. Listede olmayan yardımcılar dersten çıkarılır.
        var assistantIds = (req.AssistantUserIds ?? new()).Distinct().ToHashSet();
        if (assistantIds.Overlaps(wanted)) throw ApiException.BadRequest("Aynı kişi hem sorumlu hem yardımcı olarak atanamaz.");
        var assistants = await _db.Users.Where(u => assistantIds.Contains(u.Id)).ToListAsync();
        if (assistants.Count != assistantIds.Count) throw ApiException.BadRequest("Geçersiz yardımcı seçimi.");
        if (assistants.Any(u => !u.IsActive || u.DepartmentId != s.DepartmentId || u.Role != UserRole.Assistant))
            throw ApiException.BadRequest("Yardımcı olarak yalnızca kendi bölümünüzdeki aktif Yardımcı Öğretim Elemanı hesapları atanabilir.");

        var before = course.Instructors.Where(i => i.Role == CourseRole.Responsible).Select(i => i.UserId).OrderBy(x => x).ToList();
        foreach (var ci in course.Instructors.Where(i => i.Role == CourseRole.Responsible && !wanted.Contains(i.UserId)).ToList())
        {
            _db.CourseInstructors.Remove(ci);
            course.Instructors.Remove(ci);
        }
        foreach (var uid in wanted)
        {
            var existing = course.Instructors.FirstOrDefault(i => i.UserId == uid);
            if (existing == null)
                course.Instructors.Add(new CourseInstructor { CourseId = courseId, UserId = uid, Role = CourseRole.Responsible, AssignedByUserId = s.UserId, AssignedAt = DateTime.UtcNow });
            else if (existing.Role != CourseRole.Responsible)
                existing.Role = CourseRole.Responsible;
        }
        // Yardımcılar: liste gönderildiyse dersin yardımcıları buna göre eşitlenir (gönderilmediyse olduğu gibi kalır).
        if (req.AssistantUserIds != null)
        {
            foreach (var ci in course.Instructors.Where(i => i.Role == CourseRole.Assistant && !assistantIds.Contains(i.UserId)).ToList())
            {
                _db.CourseInstructors.Remove(ci);
                course.Instructors.Remove(ci);
            }
            foreach (var uid in assistantIds)
                if (!course.Instructors.Any(i => i.UserId == uid))
                    course.Instructors.Add(new CourseInstructor { CourseId = courseId, UserId = uid, Role = CourseRole.Assistant, AssignedByUserId = s.UserId, AssignedAt = DateTime.UtcNow });
        }
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.InstructorsAssigned, "Course", courseId.ToString(), new { Responsible = before },
            new { Responsible = wanted.OrderBy(x => x).ToList() }, null, course.DepartmentId);

        var fresh = await _db.Courses.Include(c => c.Instructors).ThenInclude(i => i.User).Include(c => c.Exams).ThenInclude(e => e.Results)
            .FirstAsync(c => c.Id == courseId);
        return new DeptCourseDto(fresh.Id, fresh.Code, fresh.Name, fresh.AcademicYear, fresh.Semester, fresh.ClassLevel,
            fresh.Instructors.OrderBy(i => i.Role).ThenBy(i => i.User.FullName).Select(i => new DeptInstructorDto(i.UserId, i.User.DisplayName, i.User.Email, i.Role)).ToList(),
            fresh.Exams.OrderBy(e => e.Type).Select(e => new DeptExamDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, null)).ToList(),
            TermService.CanEvaluate(fresh.Exams));
    }
}
