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
/// [ROLLER] Dekanlık yönetim paneli: fakülte/bölüm tanımı, bölüm başkanı atama ve akademik dönem yönetimi.
/// Ayrıca ders formu için herkese açık bölüm listesi.
/// </summary>
[ApiController]
[Authorize]
[Route("api")]
public class OrganizationController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditService _audit;
    private readonly OrganizationService _org;

    public OrganizationController(AppDbContext db, CourseAccessService access, AuditService audit, OrganizationService org)
    {
        _db = db;
        _access = access;
        _audit = audit;
        _org = org;
    }

    private async Task<Subject> EnsureDeanAsync()
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !AccessRules.IsDean(s.Value.Role))
            throw ApiException.Forbidden("Bu işlemi yalnızca dekanlık yönetimi yapabilir.");
        return s.Value;
    }

    private async Task<Faculty> FacultyOfAsync(Subject s)
    {
        var f = s.FacultyId != null ? await _db.Faculties.FirstOrDefaultAsync(x => x.Id == s.FacultyId) : null;
        return f ?? await RolesMigration.EnsureFacultyAsync(_db);
    }

    private async Task<List<DepartmentDto>> DepartmentDtosAsync(int? facultyId)
    {
        var depts = await _db.Departments.Where(d => facultyId == null || d.FacultyId == facultyId).OrderBy(d => d.Name).ToListAsync();
        var heads = depts.Where(d => d.HeadUserId != null).Select(d => d.HeadUserId!.Value).ToList();
        var headUsers = (await _db.Users.Where(u => heads.Contains(u.Id)).ToListAsync()).ToDictionary(u => u.Id);
        var courseCounts = await _db.Courses.Where(c => c.DepartmentId != null).GroupBy(c => c.DepartmentId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var userCounts = await _db.Users.Where(u => u.DepartmentId != null).GroupBy(u => u.DepartmentId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return depts.Select(d => new DepartmentDto(d.Id, d.FacultyId, d.Name, d.Code, d.HeadUserId,
            d.HeadUserId != null && headUsers.TryGetValue(d.HeadUserId.Value, out var h) ? h.DisplayName : null,
            courseCounts.GetValueOrDefault(d.Id), userCounts.GetValueOrDefault(d.Id))).ToList();
    }

    // ------------------------------------------------------------------ Herkese açık: ders formu bölüm listesi

    [HttpGet("organization/departments")]
    public async Task<List<DepartmentDto>> PublicDepartments()
    {
        var s = await _access.GetSubjectAsync(User) ?? throw ApiException.Forbidden();
        return await DepartmentDtosAsync(s.FacultyId);
    }

    // ------------------------------------------------------------------ Fakülte / bölüm yönetimi (dekanlık)

    [HttpGet("admin/organization")]
    public async Task<OrganizationDto> Organization()
    {
        var s = await EnsureDeanAsync();
        var f = await FacultyOfAsync(s);
        return new OrganizationDto(new FacultyDto(f.Id, f.Name, f.Code), await DepartmentDtosAsync(f.Id));
    }

    [HttpPut("admin/organization/faculty")]
    public async Task<FacultyDto> UpdateFaculty(SaveFacultyRequest req)
    {
        var s = await EnsureDeanAsync();
        var f = await FacultyOfAsync(s);
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Fakülte adı zorunludur.");
        var before = new { f.Name, f.Code };
        f.Name = name;
        if (!string.IsNullOrWhiteSpace(req.Code)) f.Code = req.Code.Trim().ToUpperInvariant();
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.FacultyUpdated, "Faculty", f.Id.ToString(), before, new { f.Name, f.Code }, null);
        return new FacultyDto(f.Id, f.Name, f.Code);
    }

    [HttpPost("admin/departments")]
    public async Task<DepartmentDto> CreateDepartment(SaveDepartmentRequest req)
    {
        var s = await EnsureDeanAsync();
        var f = await FacultyOfAsync(s);
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Bölüm adı zorunludur.");
        var all = await _db.Departments.Where(d => d.FacultyId == f.Id).ToListAsync();
        if (all.Any(d => OrgRules.NameKey(d.Name) == OrgRules.NameKey(name)))
            throw ApiException.BadRequest("Bu adla bir bölüm zaten tanımlı.");
        var code = string.IsNullOrWhiteSpace(req.Code) ? OrgRules.MakeCode(name, all.Select(d => d.Code)) : req.Code.Trim().ToUpperInvariant();
        if (all.Any(d => d.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            throw ApiException.BadRequest("Bu bölüm kodu zaten kullanılıyor.");
        var dept = new Department { FacultyId = f.Id, Name = name, Code = code };
        _db.Departments.Add(dept);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentCreated, "Department", dept.Id.ToString(), null, new { dept.Name, dept.Code }, null, dept.Id);
        return (await DepartmentDtosAsync(f.Id)).First(d => d.Id == dept.Id);
    }

    [HttpPut("admin/departments/{id:int}")]
    public async Task<DepartmentDto> UpdateDepartment(int id, SaveDepartmentRequest req)
    {
        var s = await EnsureDeanAsync();
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (s.FacultyId != null && dept.FacultyId != s.FacultyId) throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümleri düzenleyebilirsiniz.");
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Bölüm adı zorunludur.");
        var others = await _db.Departments.Where(d => d.FacultyId == dept.FacultyId && d.Id != id).ToListAsync();
        if (others.Any(d => OrgRules.NameKey(d.Name) == OrgRules.NameKey(name))) throw ApiException.BadRequest("Bu adla bir bölüm zaten tanımlı.");
        var code = string.IsNullOrWhiteSpace(req.Code) ? dept.Code : req.Code.Trim().ToUpperInvariant();
        if (others.Any(d => d.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) throw ApiException.BadRequest("Bu bölüm kodu zaten kullanılıyor.");
        var before = new { dept.Name, dept.Code };
        dept.Name = name;
        dept.Code = code;
        await _org.SyncCourseDepartmentNamesAsync(dept);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", id.ToString(), before, new { dept.Name, dept.Code }, null, id);
        return (await DepartmentDtosAsync(dept.FacultyId)).First(d => d.Id == id);
    }

    /// <summary>Bölüm başkanı atama (kullanıcının rolü DepartmentHead olur) ya da userId boşsa başkanı kaldırma.</summary>
    [HttpPut("admin/departments/{id:int}/head")]
    public async Task<DepartmentDto> SetHead(int id, SetHeadRequest req)
    {
        var s = await EnsureDeanAsync();
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (s.FacultyId != null && dept.FacultyId != s.FacultyId) throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümlere başkan atayabilirsiniz.");
        var oldHeadId = dept.HeadUserId;

        if (req.UserId == null)
        {
            if (oldHeadId != null)
            {
                var prev = await _db.Users.FirstOrDefaultAsync(u => u.Id == oldHeadId);
                dept.HeadUserId = null;
                if (prev != null && prev.Role == UserRole.DepartmentHead && !await _db.Departments.AnyAsync(d => d.Id != id && d.HeadUserId == prev.Id))
                    prev.Role = UserRole.Instructor;
            }
        }
        else
        {
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == req.UserId) ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
            if (!user.IsActive) throw ApiException.BadRequest("Pasif kullanıcı bölüm başkanı yapılamaz.");
            if (!AccessRules.CanBecomeDepartmentHead(user.Role))
                throw ApiException.BadRequest("Yönetici (dekanlık) hesapları bölüm başkanı yapılamaz; öğretim elemanı hesabı seçin.");
            if (s.FacultyId != null && user.FacultyId != null && user.FacultyId != s.FacultyId)
                throw ApiException.Forbidden("Başka fakültedeki kullanıcı başkan yapılamaz.");
            await _org.AssignHeadAsync(dept, user);
        }
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentHeadAssigned, "Department", id.ToString(), new { HeadUserId = oldHeadId },
            new { HeadUserId = dept.HeadUserId }, null, id);
        return (await DepartmentDtosAsync(dept.FacultyId)).First(d => d.Id == id);
    }

    /// <summary>Başkan olarak atanabilecek kullanıcılar: fakültedeki aktif öğretim elemanları.</summary>
    [HttpGet("admin/head-candidates")]
    public async Task<List<HeadCandidateDto>> HeadCandidates()
    {
        var s = await EnsureDeanAsync();
        var users = await _db.Users.Where(u => u.IsActive && (u.Role == UserRole.Instructor || u.Role == UserRole.DepartmentHead)
                                               && (s.FacultyId == null || u.FacultyId == null || u.FacultyId == s.FacultyId))
            .OrderBy(u => u.FullName).ToListAsync();
        return users.Select(u => new HeadCandidateDto(u.Id, u.DisplayName, u.Email, u.Role, u.DepartmentId)).ToList();
    }

    // ------------------------------------------------------------------ Akademik dönemler (dekanlık)

    [HttpGet("admin/terms")]
    public async Task<List<AcademicTermDto>> Terms()
    {
        await EnsureDeanAsync();
        var terms = await _db.AcademicTerms.OrderByDescending(t => t.Year).ThenBy(t => t.Semester).ToListAsync();
        var counts = await _db.Courses.GroupBy(c => new { c.AcademicYear, c.Semester })
            .Select(g => new { g.Key.AcademicYear, g.Key.Semester, N = g.Count() }).ToListAsync();
        return terms.Select(t => ToDto(t, counts.FirstOrDefault(c => c.AcademicYear == t.Year && c.Semester == t.Semester)?.N ?? 0)).ToList();
    }

    private static AcademicTermDto ToDto(AcademicTerm t, int courseCount)
        => new(t.Id, t.Year, t.Semester, t.Status, t.OpenedAt, t.ClosedAt, t.ArchivedAt, courseCount);

    private async Task<int> CourseCountAsync(AcademicTerm t) => await _db.Courses.CountAsync(c => c.AcademicYear == t.Year && c.Semester == t.Semester);

    /// <summary>Yeni dönem açar; kapalı bir dönem varsa yeniden açar. Arşivli dönem yeniden açılamaz.</summary>
    [HttpPost("admin/terms")]
    public async Task<AcademicTermDto> OpenTerm(OpenTermRequest req)
    {
        await EnsureDeanAsync();
        var year = CoursesController.NormalizeYear(req.Year ?? "");
        var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Year == year && t.Semester == req.Semester);
        if (term == null)
        {
            term = new AcademicTerm { Year = year, Semester = req.Semester, Status = TermStatus.Open, OpenedAt = DateTime.UtcNow };
            _db.AcademicTerms.Add(term);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(AuditActions.TermOpened, "AcademicTerm", term.Id.ToString(), null, new { term.Year, term.Semester, term.Status }, null);
        }
        else
        {
            if (term.Status == TermStatus.Open) throw new ApiException(409, "Bu dönem zaten açık.");
            await ChangeStatusAsync(term, TermStatus.Open, null);
        }
        return ToDto(term, await CourseCountAsync(term));
    }

    [HttpPut("admin/terms/{id:int}/status")]
    public async Task<AcademicTermDto> SetStatus(int id, SetTermStatusRequest req)
    {
        await EnsureDeanAsync();
        var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == id) ?? throw ApiException.NotFound("Dönem bulunamadı.");
        await ChangeStatusAsync(term, req.Status, req.Reason);
        return ToDto(term, await CourseCountAsync(term));
    }

    private async Task ChangeStatusAsync(AcademicTerm term, TermStatus to, string? reason)
    {
        var from = term.Status;
        if (!AccessRules.CanTransition(from, to))
            throw ApiException.BadRequest(from == TermStatus.Archived
                ? "Arşivlenmiş dönem yeniden açılamaz; yalnızca görüntülenir."
                : "Bu durum değişikliği yapılamaz.");
        term.Status = to;
        var now = DateTime.UtcNow;
        switch (to)
        {
            case TermStatus.Open: term.ClosedAt = null; term.OpenedAt = now; break;
            case TermStatus.Closed: term.ClosedAt = now; break;
            case TermStatus.Archived: term.ArchivedAt = now; term.ClosedAt ??= now; break;
        }
        await _db.SaveChangesAsync();
        var action = to switch { TermStatus.Open => AuditActions.TermReopened, TermStatus.Closed => AuditActions.TermClosed, _ => AuditActions.TermArchived };
        await _audit.LogAsync(action, "AcademicTerm", term.Id.ToString(), new { term.Year, term.Semester, Status = from },
            new { term.Year, term.Semester, Status = to }, reason);
    }
}
