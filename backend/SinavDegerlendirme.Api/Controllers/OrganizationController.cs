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
    private readonly BolognaCatalogService _catalog;

    public OrganizationController(AppDbContext db, CourseAccessService access, AuditService audit, OrganizationService org, BolognaCatalogService catalog)
    {
        _db = db;
        _access = access;
        _audit = audit;
        _org = org;
        _catalog = catalog;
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
            courseCounts.GetValueOrDefault(d.Id), userCounts.GetValueOrDefault(d.Id), d.BolognaUrl)).ToList();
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
        // Bologna ders sayfası zorunlu: önce çekilir; sayfa okunamazsa bölüm hiç oluşturulmaz.
        var rows = await _catalog.FetchAsync(req.BolognaUrl ?? "");
        var dept = new Department { FacultyId = f.Id, Name = name, Code = code };
        _db.Departments.Add(dept);
        await _db.SaveChangesAsync();
        await _catalog.ReplaceCatalogAsync(dept, req.BolognaUrl!, rows);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentCreated, "Department", dept.Id.ToString(), null, new { dept.Name, dept.Code, Courses = rows.Count }, null, dept.Id);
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
        var before = new { dept.Name, dept.Code, dept.BolognaUrl };
        var newUrl = string.IsNullOrWhiteSpace(req.BolognaUrl) ? null : req.BolognaUrl.Trim();
        var rows = newUrl == null ? null : await _catalog.FetchAsync(newUrl);
        dept.Name = name;
        dept.Code = code;
        await _org.SyncCourseDepartmentNamesAsync(dept);
        if (rows != null) await _catalog.ReplaceCatalogAsync(dept, newUrl!, rows);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", id.ToString(), before, new { dept.Name, dept.Code, dept.BolognaUrl, Courses = rows?.Count }, null, id);
        return (await DepartmentDtosAsync(dept.FacultyId)).First(d => d.Id == id);
    }

    /// <summary>Kayıtlı Bologna adresinden ders kataloğunu yeniden çeker (dekan).</summary>
    [HttpPost("admin/departments/{id:int}/bologna-sync")]
    public async Task<DepartmentDto> SyncBologna(int id)
    {
        var s = await EnsureDeanAsync();
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (s.FacultyId != null && dept.FacultyId != s.FacultyId) throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümleri güncelleyebilirsiniz.");
        if (string.IsNullOrWhiteSpace(dept.BolognaUrl)) throw ApiException.BadRequest("Bu bölüm için kayıtlı bir Bologna adresi yok. Bölümü düzenleyip adresi girin.");
        var rows = await _catalog.FetchAsync(dept.BolognaUrl);
        await _catalog.ReplaceCatalogAsync(dept, dept.BolognaUrl, rows);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", id.ToString(), null, new { dept.BolognaUrl, Courses = rows.Count }, "Bologna kataloğu yenilendi", id);
        return (await DepartmentDtosAsync(dept.FacultyId)).First(d => d.Id == id);
    }

    /// <summary>Bölümün Bologna ders kataloğu (ders formunda kod seçimi ve bölüm yönetimi için).</summary>
    [HttpGet("departments/{id:int}/catalog")]
    public async Task<List<DepartmentCatalogDto>> Catalog(int id)
    {
        return await _db.DepartmentCatalogCourses.AsNoTracking().Where(c => c.DepartmentId == id)
            .OrderBy(c => c.CurriculumSemester).ThenBy(c => c.Code)
            .Select(c => new DepartmentCatalogDto(c.Code, c.Name, c.CurriculumSemester, c.Ects, c.CourseType, c.Coordinator))
            .ToListAsync();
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

    // ------------------------------------------------------------------ Akademik dönemler (dekanlık, bölüm bazlı)

    /// <summary>Seçili yıl ve yarıyıl için her bölümün durumu (kaydı olmayan bölüm Açık sayılır).</summary>
    [HttpGet("admin/terms")]
    public async Task<List<TermDepartmentDto>> Terms([FromQuery] string year, [FromQuery] Semester semester)
    {
        var s = await EnsureDeanAsync();
        var y = CoursesController.NormalizeYear(year ?? "");
        var depts = await _db.Departments.Where(d => d.FacultyId == s.FacultyId).OrderBy(d => d.Name).ToListAsync();
        var terms = await _db.AcademicTerms.Where(t => t.Year == y && t.Semester == semester).ToListAsync();
        var counts = await _db.Courses.Where(c => c.AcademicYear == y && c.Semester == semester)
            .GroupBy(c => c.DepartmentId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return depts.Select(d =>
        {
            var t = terms.FirstOrDefault(x => x.DepartmentId == d.Id);
            return new TermDepartmentDto(d.Id, d.Name, d.Code, t?.Id, t?.Status ?? TermStatus.Open, t?.ClosedAt, t?.ArchivedAt,
                counts.FirstOrDefault(c => c.Key == d.Id)?.N ?? 0);
        }).ToList();
    }

    /// <summary>Seçili bölümlerin dönemini toplu açar, kapatır ya da arşivler. Geçersiz geçişler atlanır ve listelenir.</summary>
    [HttpPost("admin/terms/bulk")]
    public async Task<BulkTermResult> BulkTerms(BulkTermRequest req)
    {
        await EnsureDeanAsync();
        if (req.DepartmentIds == null || req.DepartmentIds.Count == 0) throw ApiException.BadRequest("En az bir bölüm seçin.");
        var y = CoursesController.NormalizeYear(req.Year ?? "");
        var depts = await _db.Departments.Where(d => req.DepartmentIds.Contains(d.Id)).ToListAsync();
        var changed = 0;
        var skipped = new List<string>();
        foreach (var d in depts)
        {
            var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Year == y && t.Semester == req.Semester && t.DepartmentId == d.Id);
            var from = term?.Status ?? TermStatus.Open;
            if (from == req.Status) { skipped.Add($"{d.Name}: zaten {StatusLabel(from)}"); continue; }
            if (!AccessRules.CanTransition(from, req.Status))
            {
                skipped.Add($"{d.Name}: {StatusLabel(from)} dönem {StatusLabel(req.Status)} yapılamaz");
                continue;
            }
            if (term == null)
            {
                term = new AcademicTerm { Year = y, Semester = req.Semester, DepartmentId = d.Id, Status = TermStatus.Open, OpenedAt = DateTime.UtcNow };
                _db.AcademicTerms.Add(term);
                await _db.SaveChangesAsync();
            }
            await ChangeStatusAsync(term, req.Status, req.Reason);
            changed++;
        }
        return new BulkTermResult(changed, skipped);
    }

    private static string StatusLabel(TermStatus s) => s switch { TermStatus.Open => "açık", TermStatus.Closed => "kapalı", _ => "arşivli" };

    [HttpPut("admin/terms/{id:int}/status")]
    public async Task<AcademicTermDto> SetStatus(int id, SetTermStatusRequest req)
    {
        await EnsureDeanAsync();
        var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == id) ?? throw ApiException.NotFound("Dönem bulunamadı.");
        await ChangeStatusAsync(term, req.Status, req.Reason);
        return ToDto(term, await CourseCountAsync(term));
    }

    private static AcademicTermDto ToDto(AcademicTerm t, int courseCount)
        => new(t.Id, t.Year, t.Semester, t.DepartmentId, t.Status, t.OpenedAt, t.ClosedAt, t.ArchivedAt, courseCount);

    private async Task<int> CourseCountAsync(AcademicTerm t) => await _db.Courses.CountAsync(c => c.AcademicYear == t.Year && c.Semester == t.Semester && c.DepartmentId == t.DepartmentId);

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
        await _audit.LogAsync(action, "AcademicTerm", term.Id.ToString(), new { term.Year, term.Semester, term.DepartmentId, Status = from },
            new { term.Year, term.Semester, term.DepartmentId, Status = to }, reason, term.DepartmentId);
    }
}
