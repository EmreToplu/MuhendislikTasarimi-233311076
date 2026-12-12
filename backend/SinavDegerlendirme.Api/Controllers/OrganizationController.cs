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
    private readonly BolognaSyncJobs _jobs;

    public OrganizationController(AppDbContext db, CourseAccessService access, AuditService audit, OrganizationService org, BolognaCatalogService catalog,
        BolognaSyncJobs jobs)
    {
        _jobs = jobs;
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
        return depts.Select(d =>
        {
            // Arka plandaki Bologna aktarımı: sürüyorsa ya da son aktarım başarısızsa satırda gösterilir.
            var st = _jobs.Status(d.Id);
            var shown = st.State is "Running" or "Failed";
            return new DepartmentDto(d.Id, d.FacultyId, d.Name, d.Code, d.HeadUserId,
                d.HeadUserId != null && headUsers.TryGetValue(d.HeadUserId.Value, out var h) ? h.DisplayName : null,
                courseCounts.GetValueOrDefault(d.Id), userCounts.GetValueOrDefault(d.Id), d.BolognaUrl, d.IsActive,
                shown ? st.State : null, st.State == "Failed" ? st.Error : null, st.Done, st.Total);
        }).ToList();
    }

    /// <summary>
    /// Bölümün ders kataloğunu arka planda Bologna'dan çeker; istek beklemez, pencere ya da site kapansa da sürer.
    /// Adres yalnızca aktarım başarılı olursa bölüme yazılır. Durum bölüm listesinde (SyncState) görünür.
    /// </summary>
    private async Task StartCatalogJobAsync(Subject s, int deptId, string url, string reason, string kind)
    {
        var userName = (await _db.Users.AsNoTracking().FirstAsync(u => u.Id == s.UserId)).DisplayName;
        _jobs.Start(deptId, kind, async (sp, progress) =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var catalog = sp.GetRequiredService<BolognaCatalogService>();
            var audit = sp.GetRequiredService<AuditService>();
            var fetched = await catalog.FetchAsync(url, default, progress);
            var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == deptId)
                    ?? throw ApiException.NotFound("Bölüm aktarım sürerken silinmiş.");
            var before = d.BolognaUrl;
            var (added, kept) = await catalog.ReplaceCatalogAsync(d, url, fetched);
            await db.SaveChangesAsync();
            await CourseOutcomeSync.ApplyCatalogAsync(db, deptId);
            await audit.LogAsync(AuditActions.DepartmentUpdated, "Department", deptId.ToString(), before == d.BolognaUrl ? null : new { BolognaUrl = before },
                new { d.BolognaUrl, Courses = added, KeptEdited = kept, Outcomes = fetched.Outcomes.Values.Sum(o => o.Count), OutcomeFailures = fetched.OutcomeFailures.Count },
                reason, deptId, userName, s.UserId);
            return new CatalogSyncResultDto(await catalog.ReadAsync(d), added, kept, fetched.OutcomeFailures);
        });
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
        if (!f.IsActive) throw new ApiException(409, "Fakülte sistem yöneticisi tarafından pasife alınmış; yeni bölüm açılamaz.");   // [YONETIM]
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Bölüm adı zorunludur.");
        var all = await _db.Departments.Where(d => d.FacultyId == f.Id).ToListAsync();
        if (all.Any(d => OrgRules.NameKey(d.Name) == OrgRules.NameKey(name)))
            throw ApiException.BadRequest("Bu adla bir bölüm zaten tanımlı.");
        var code = string.IsNullOrWhiteSpace(req.Code) ? OrgRules.MakeCode(name, all.Select(d => d.Code)) : req.Code.Trim().ToUpperInvariant();
        if (all.Any(d => d.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            throw ApiException.BadRequest("Bu bölüm kodu zaten kullanılıyor.");
        // Bologna ders sayfası zorunlu. Adres biçimi hemen denetlenir; dersler bölüm kaydedildikten sonra arka planda çekilir.
        var urlErr = BolognaCatalogParser.ValidateUrl(req.BolognaUrl, out _);
        if (urlErr != null) throw ApiException.BadRequest(urlErr);
        var url = req.BolognaUrl!.Trim();
        var dept = new Department { FacultyId = f.Id, Name = name, Code = code };
        _db.Departments.Add(dept);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentCreated, "Department", dept.Id.ToString(), null, new { dept.Name, dept.Code, BolognaUrl = url }, null, dept.Id);
        await StartCatalogJobAsync(s, dept.Id, url, "Bölüm oluşturuldu; ders kataloğu Bologna'dan çekildi", "create");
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
        var before = new { dept.Name, dept.Code, dept.BolognaUrl, dept.IsActive };
        var newUrl = string.IsNullOrWhiteSpace(req.BolognaUrl) ? null : req.BolognaUrl.Trim();
        if (newUrl != null)
        {
            var urlErr = BolognaCatalogParser.ValidateUrl(newUrl, out _);
            if (urlErr != null) throw ApiException.BadRequest(urlErr);
            if (_jobs.Status(id).State == "Running") throw new ApiException(409, "Bu bölümün dersleri şu anda çekiliyor; adresi aktarım bitince değiştirebilirsiniz.");
        }
        dept.Name = name;
        dept.Code = code;
        if (req.IsActive != null) dept.IsActive = req.IsActive.Value;
        await _org.SyncCourseDepartmentNamesAsync(dept);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "Department", id.ToString(), before, new { dept.Name, dept.Code, dept.BolognaUrl, dept.IsActive }, null, id);
        if (newUrl != null) await StartCatalogJobAsync(s, id, newUrl, "Bölümün Bologna adresi değiştirildi; ders kataloğu yeniden çekildi", "url");
        return (await DepartmentDtosAsync(dept.FacultyId)).First(d => d.Id == id);
    }

    /// <summary>
    /// Bölümü siler. Bölüme bağlı ders ya da kullanıcı varsa silinmez (409); bu durumda bölüm pasife alınabilir.
    /// Ders kataloğu ve bölümün dönem kayıtları bölümle birlikte silinir.
    /// </summary>
    [HttpDelete("admin/departments/{id:int}")]
    public async Task<IActionResult> DeleteDepartment(int id)
    {
        var s = await EnsureDeanAsync();
        var dept = await _db.Departments.FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (s.FacultyId != null && dept.FacultyId != s.FacultyId) throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümleri silebilirsiniz.");
        if (_jobs.Status(id).State == "Running") throw new ApiException(409, "Bu bölümün dersleri şu anda çekiliyor; aktarım bitince silebilirsiniz.");
        var courses = await _db.Courses.CountAsync(c => c.DepartmentId == id);
        var users = await _db.Users.CountAsync(u => u.DepartmentId == id);
        if (courses > 0 || users > 0)
        {
            var parts = new List<string>();
            if (courses > 0) parts.Add($"{courses} ders");
            if (users > 0) parts.Add($"{users} kullanıcı");
            throw new ApiException(409, $"Bu bölüme bağlı {string.Join(" ve ", parts)} olduğu için bölüm silinemez. Bölümü pasife alabilirsiniz.");
        }
        _db.AcademicTerms.RemoveRange(_db.AcademicTerms.Where(t => t.DepartmentId == id));
        _db.Departments.Remove(dept);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.DepartmentDeleted, "Department", id.ToString(), new { dept.Name, dept.Code, dept.BolognaUrl }, null, null);
        return NoContent();
    }

    /// <summary>Bölümün Bologna ders kataloğu (ders formunda kod seçimi ve bölüm yönetimi için).</summary>
    [HttpGet("departments/{id:int}/catalog")]
    public async Task<DepartmentCatalogResponse> Catalog(int id)
    {
        // [YETKI] Katalog: dekanlık (kendi fakültesi) ve bölümün başkanı
        var s = await _access.GetSubjectAsync(User) ?? throw ApiException.Forbidden("Oturum geçersiz ya da hesap pasif.");
        var dept = await _db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id) ?? throw ApiException.NotFound("Bölüm bulunamadı.");
        if (!AccessRules.CanViewDepartment(s, dept.Id, dept.FacultyId))
            throw ApiException.Forbidden("Bu bölümün kataloğunu görme yetkiniz yok.");
        return await _catalog.ReadAsync(dept);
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
        var s = await EnsureDeanAsync();
        if (req.DepartmentIds == null || req.DepartmentIds.Count == 0) throw ApiException.BadRequest("En az bir bölüm seçin.");
        var y = CoursesController.NormalizeYear(req.Year ?? "");
        var depts = await _db.Departments.Where(d => req.DepartmentIds.Contains(d.Id)).ToListAsync();
        // [YETKI] Başka fakültenin bölümü seçilmişse hiçbir dönem değiştirilmeden reddedilir
        if (s.FacultyId != null && depts.Any(d => d.FacultyId != s.FacultyId))
            throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümlerin dönemlerini değiştirebilirsiniz.");
        var changed = 0;
        var skipped = new List<string>();
        foreach (var d in depts)
        {
            var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Year == y && t.Semester == req.Semester && t.DepartmentId == d.Id);
            if (term == null && req.Status == TermStatus.Open)
            {
                // Kaydı olmayan dönem zaten açık sayılır; yine de kayıt açılır ki bölüm yönetimindeki dönem ve yıl seçicilerinde görünsün.
                term = new AcademicTerm { Year = y, Semester = req.Semester, DepartmentId = d.Id, Status = TermStatus.Open, OpenedAt = DateTime.UtcNow };
                _db.AcademicTerms.Add(term);
                await _db.SaveChangesAsync();
                await _audit.LogAsync(AuditActions.TermOpened, "AcademicTerm", term.Id.ToString(), null,
                    new { term.Year, term.Semester, term.DepartmentId, Status = TermStatus.Open }, req.Reason, d.Id);
                changed++;
                continue;
            }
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
        var s = await EnsureDeanAsync();
        var term = await _db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == id) ?? throw ApiException.NotFound("Dönem bulunamadı.");
        // [YETKI] Dönemin bölümü dekanın fakültesinde olmalı
        if (s.FacultyId != null && term.DepartmentId != null
            && !await _db.Departments.AnyAsync(d => d.Id == term.DepartmentId && d.FacultyId == s.FacultyId))
            throw ApiException.Forbidden("Yalnızca kendi fakültenizdeki bölümlerin dönemlerini değiştirebilirsiniz.");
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
