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
    private readonly BolognaSyncJobs _jobs;
    private readonly TermGuard _terms;

    public DepartmentController(AppDbContext db, CourseAccessService access, AuditService audit, BolognaCatalogService catalog, BolognaSyncJobs jobs, TermGuard terms)
    {
        _jobs = jobs;
        _terms = terms;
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
        return depts.Select(d => new DepartmentDto(d.Id, d.FacultyId, d.Name, d.Code, d.HeadUserId, null, 0, 0, d.BolognaUrl, d.IsActive)).ToList();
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

    /// <summary>Aktarımı arka planda başlatır; işlem kullanıcı sayfadan ayrılsa da sürer.</summary>
    private async Task<BolognaSyncStatusDto> StartSyncAsync(Department dept, string url, bool overwriteEdited, string reason, string kind)
    {
        var s = await EnsureViewerAsync();
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == s.UserId);
        var userName = me.DisplayName;
        var deptId = dept.Id;
        return _jobs.Start(deptId, kind, async (sp, progress, phase) =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var catalog = sp.GetRequiredService<BolognaCatalogService>();
            var audit = sp.GetRequiredService<AuditService>();
            var r = await catalog.SyncTwoPhaseAsync(deptId, url, overwriteEdited, progress, phase);
            await audit.LogAsync(AuditActions.DepartmentUpdated, "Department", deptId.ToString(), r.BeforeUrl == r.Url ? null : new { BolognaUrl = r.BeforeUrl },
                new { BolognaUrl = r.Url, Courses = r.Added, KeptEdited = r.KeptEdited, Outcomes = r.Outcomes, OutcomeFailures = r.Failures.Count },
                reason, deptId, userName, s.UserId);
            var d = await db.Departments.AsNoTracking().FirstAsync(x => x.Id == deptId);
            // Bologna'da bulunamayan ve hâlâ açık olan dersler: başkana kapatıp kapatmayacağı sorulur
            var missingOpen = r.Missing == null ? new List<string>() : await db.DepartmentCatalogCourses.AsNoTracking()
                .Where(c => c.DepartmentId == deptId && c.IsActive && r.Missing.Contains(c.Code)).OrderBy(c => c.Code).Select(c => c.Code).ToListAsync();
            return new CatalogSyncResultDto(await catalog.ReadAsync(d), r.Added, r.KeptEdited, r.Failures, missingOpen);
        });
    }

    /// <summary>
    /// 13.12.2026: Bölüm başkanı katalog derslerini aktif ya da pasif yapar (14.12.2026: ad Aktif/Pasif). Pasif ders dönem için açılamaz
    /// ve Dersler sayfasında hiç görünmez. Daha önce açılmış dönem dersleri ve sınavları değişmez.
    /// </summary>
    [HttpPut("catalog/active")]
    public async Task<DepartmentCatalogResponse> SetCatalogActive(SetCatalogActiveRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Dersleri açma ve kapatmayı");
        var ids = (req.Ids ?? new()).Distinct().ToHashSet();
        if (ids.Count == 0) throw ApiException.BadRequest("Ders seçilmedi.");
        var rows = await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && ids.Contains(c.Id)).ToListAsync();
        if (rows.Count != ids.Count) throw ApiException.BadRequest("Seçilen derslerden bazıları bu bölümün kataloğunda yok.");
        var changed = rows.Where(r => r.IsActive != req.IsActive).ToList();
        foreach (var r in changed) r.IsActive = req.IsActive;
        await _db.SaveChangesAsync();
        if (changed.Count > 0)
            await _audit.LogAsync(AuditActions.DepartmentUpdated, "DepartmentCatalogCourse", string.Join(",", changed.Select(r => r.Id)),
                new { IsActive = !req.IsActive }, new { IsActive = req.IsActive, Codes = changed.Select(r => r.Code).ToList() },
                req.IsActive ? "Katalog dersi aktif yapıldı" : "Katalog dersi pasife alındı", dept.Id);
        return await _catalog.ReadAsync(dept);
    }

    /// <summary>
    /// Bölüm başkanı: kayıtlı Bologna "Dersler" adresinden ders kodlarını, adlarını ve her dersin öğrenim çıktılarını çeker (arka planda).
    /// Elle düzenlenmiş dersler <c>overwriteEdited</c> verilmedikçe korunur.
    /// </summary>
    [HttpPost("bologna-sync")]
    public async Task<BolognaSyncStatusDto> SyncBologna([FromQuery] bool overwriteEdited = false)
    {
        var dept = await EnsureHeadDepartmentAsync("Bologna'dan ders getirme işlemini");
        if (string.IsNullOrWhiteSpace(dept.BolognaUrl))
            throw ApiException.BadRequest("Bu bölüm için kayıtlı bir Bologna adresi yok. Önce kaynak adresini girin.");
        return await StartSyncAsync(dept, dept.BolognaUrl, overwriteEdited, "Bologna'dan dersler getirildi", "sync");
    }

    /// <summary>
    /// Bölüm başkanı: öğrenim çıktıları okunamayan derslerin yalnızca çıktılarını yeniden getirir (arka planda; diğer dersler değişmez).
    /// Sonuçta OutcomeFailures hâlâ okunamayanlar, Added çıktısı getirilen ders sayısıdır.
    /// </summary>
    [HttpPost("bologna-sync/retry-outcomes")]
    public async Task<BolognaSyncStatusDto> RetryOutcomes(RetryOutcomesRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Öğrenim çıktılarını yeniden getirme işlemini");
        var codes = req.Codes ?? new();
        if (codes.Count == 0) throw ApiException.BadRequest("Yeniden denenecek ders seçilmedi.");
        var s = (await EnsureViewerAsync());
        var userName = (await _db.Users.AsNoTracking().FirstAsync(u => u.Id == s.UserId)).DisplayName;
        var deptId = dept.Id;
        return _jobs.Start(deptId, "retry", async (sp, progress) =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var catalog = sp.GetRequiredService<BolognaCatalogService>();
            var audit = sp.GetRequiredService<AuditService>();
            var d = await db.Departments.FirstAsync(x => x.Id == deptId);
            var (fixedCount, outcomes, failures) = await catalog.RetryOutcomesAsync(d, codes, progress);
            await db.SaveChangesAsync();
            await CourseOutcomeSync.ApplyCatalogAsync(db, deptId, codes);
            await audit.LogAsync(AuditActions.DepartmentUpdated, "Department", deptId.ToString(), new { Codes = codes },
                new { Courses = fixedCount, Outcomes = outcomes, OutcomeFailures = failures.Count }, "Okunamayan öğrenim çıktıları yeniden getirildi", deptId, userName, s.UserId);
            return new CatalogSyncResultDto(await catalog.ReadAsync(d), fixedCount, 0, failures);
        });
    }

    /// <summary>Arka plandaki Bologna aktarımının durumu (başkan: kendi bölümü; dekanlık: departmentId).</summary>
    [HttpGet("bologna-sync/status")]
    public async Task<BolognaSyncStatusDto> SyncStatus([FromQuery] int? departmentId)
    {
        var s = await EnsureViewerAsync();
        var dept = await ResolveAsync(s, departmentId);
        return _jobs.Status(dept.Id);
    }

    /// <summary>Bölüm başkanı: kaynak (Bologna "Dersler") adresini değiştirir ve kataloğu yeni adresten getirir (arka planda). Sayfa okunamazsa adres değişmez.</summary>
    [HttpPut("bologna-url")]
    public async Task<BolognaSyncStatusDto> SaveBolognaUrl(SaveBolognaUrlRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Kaynak adresini");
        var err = BolognaCatalogParser.ValidateUrl(req.Url, out _);
        if (err != null) throw ApiException.BadRequest(err);
        return await StartSyncAsync(dept, req.Url!.Trim(), req.OverwriteEdited, "Bologna kaynak adresi değiştirildi", "url");
    }

    /// <summary>Bölüm başkanı: katalogdaki bir dersin bilgilerini ve öğrenim çıktılarını düzenler.</summary>
    [HttpPut("catalog/courses/{id:int}")]
    public async Task<DepartmentCatalogDto> UpdateCatalogCourse(int id, SaveCatalogCourseRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Katalog düzenlemesini");
        var before = await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).FirstOrDefaultAsync(c => c.Id == id && c.DepartmentId == dept.Id);
        var c = await _catalog.UpdateCourseAsync(dept.Id, id, req);
        await _db.SaveChangesAsync();
        // Bu dersin açılmış ders kayıtlarındaki öğrenme çıktıları da güncellenir (tek kaynak)
        await CourseOutcomeSync.ApplyCatalogAsync(_db, dept.Id, before == null ? new[] { c.Code } : new[] { c.Code, before.Code });
        await _audit.LogAsync(AuditActions.DepartmentUpdated, "DepartmentCatalogCourse", id.ToString(),
            before == null ? null : BolognaCatalogService.ToDto(before), BolognaCatalogService.ToDto(c), "Katalog dersi düzenlendi", dept.Id);
        return BolognaCatalogService.ToDto(c);
    }

    [HttpGet("overview")]
    public async Task<DeptOverviewDto> Overview([FromQuery] int? departmentId, [FromQuery] string? year, [FromQuery] string? semester)
    {
        var s = await EnsureViewerAsync();
        var dept = await ResolveAsync(s, departmentId);

        // Bölüm başkanına kapatılmış/arşivlenmiş dönemler gösterilmez (dönem seçici, yıl listesi ve ders listesi).
        var isHead = s.Role == UserRole.DepartmentHead;
        var closed = await ClosedTermsAsync(dept.Id);
        var termOptions = await TermOptionsAsync(dept.Id, hideClosed: isHead);
        // Yıl listesi: dersi ya da dekanlığın açtığı dönem kaydı olan yıllar + içinde bulunulan yıl (dönem açılınca hemen görünür)
        var current = CoursesController.CurrentAcademicYear();
        var years = termOptions.Select(t => t.Year).Concat(isHead ? Array.Empty<string>() : new[] { current }).Distinct().OrderByDescending(y => y).ToList();
        year = string.IsNullOrWhiteSpace(year) ? current : year;
        var all = year.Equals("all", StringComparison.OrdinalIgnoreCase);

        var courses = await _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .Where(c => c.DepartmentId == dept.Id && (all || c.AcademicYear == year))
            .OrderBy(c => c.Code).ToListAsync();
        Semester? sem = Enum.TryParse<Semester>(semester, true, out var sv) ? sv : null;
        if (sem != null) courses = courses.Where(c => c.Semester == sem).ToList();
        if (isHead) courses = courses.Where(c => !closed.Contains((c.AcademicYear, c.Semester))).ToList();
        // Kataloğda kapatılmış derslerin açılmış dönem kayıtları "Kapalı ders" olarak işaretlenir
        var closedCodes = (await _db.DepartmentCatalogCourses.AsNoTracking().Where(c => c.DepartmentId == dept.Id && !c.IsActive).Select(c => c.Code).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var courseDtos = courses.OrderByDescending(c => c.AcademicYear).ThenBy(c => c.Semester).ThenBy(c => c.Code).Select(c => new DeptCourseDto(
            c.Id, c.Code, c.Name, c.AcademicYear, c.Semester, c.ClassLevel,
            c.Instructors.OrderBy(i => i.Role).ThenBy(i => i.User.FullName).Select(i => new DeptInstructorDto(i.UserId, i.User.DisplayName, i.User.Email, i.Role)).ToList(),
            c.Exams.OrderBy(e => e.Type).Select(e =>
            {
                // [RAPOR] Taslak sınav: ortalama gösterilmez, rapora bağlantı verilmez (dersi veren kendi dersinde her zaman görür)
                bool open = ReportFlow.CountsInAggregate(c.Instructors.Any(i => i.UserId == s.UserId), e.ReportStatus);
                var present = e.Results.Where(r => !r.Absent).ToList();
                double? avg = e.CompletedStep >= 5 && present.Count > 0 && open ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
                return new DeptExamDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg, e.ReportStatus, e.ReportSubmittedAt, open);
            }).ToList(),
            TermService.CanEvaluate(c.Exams) && (c.Instructors.Any(i => i.UserId == s.UserId) || !c.Exams.Any(e => e.CompletedStep >= 5 && !ReportFlow.IsReleased(e.ReportStatus))),
            c.CurriculumSemester, closed.Contains((c.AcademicYear, c.Semester)), closedCodes.Contains(c.Code))).ToList();

        var people = (await _db.Users.Where(u => u.IsActive && u.DepartmentId == dept.Id && u.Role != UserRole.Dean).OrderBy(u => u.FullName).ToListAsync())
            .Select(u => new DeptPersonDto(u.Id, u.DisplayName, u.Email, u.Role)).ToList();

        var head = dept.HeadUserId != null ? await _db.Users.FirstOrDefaultAsync(u => u.Id == dept.HeadUserId) : null;
        var deptDto = new DepartmentDto(dept.Id, dept.FacultyId, dept.Name, dept.Code, dept.HeadUserId, head?.DisplayName, courseDtos.Count, people.Count, dept.BolognaUrl, dept.IsActive);
        // "Tümü"de açılmamış katalog dersleri içinde bulunulan yıl için listelenir
        var pending = s.Role == UserRole.DepartmentHead
            ? await PendingAsync(dept.Id, all ? CoursesController.CurrentAcademicYear() : year, all ? null : sem)
            : new List<DeptCatalogPendingDto>();
        return new DeptOverviewDto(deptDto, dept.Faculty.Name, all ? "all" : year, years, courseDtos, people, s.Role == UserRole.DepartmentHead,
            sem?.ToString() ?? "all", pending, termOptions);
    }

    /// <summary>İçinde bulunulan dönem: Eylül–Ocak Güz, Şubat–Haziran Bahar, Temmuz–Ağustos Yaz.</summary>
    public static Semester CurrentSemester(DateTime? now = null)
    {
        var m = (now ?? DateTime.Now).Month;
        return m >= 9 || m == 1 ? Semester.Guz : m <= 6 ? Semester.Bahar : Semester.Yaz;
    }

    /// <summary>
    /// Süzgeç seçenekleri: bölümde dersi ya da dönem kaydı olan yıl/dönemler, ayrıca içinde bulunulan yılın Güz ve Bahar'ı (yeniden eskiye).
    /// <paramref name="hideClosed"/>: dekanlığın kapattığı ya da arşivlediği dönemler çıkarılır.
    /// </summary>
    private async Task<List<DeptTermOptionDto>> TermOptionsAsync(int deptId, bool hideClosed = false)
    {
        var counts = (await _db.Courses.Where(c => c.DepartmentId == deptId).GroupBy(c => new { c.AcademicYear, c.Semester })
            .Select(g => new { g.Key.AcademicYear, g.Key.Semester, N = g.Count() }).ToListAsync())
            .ToDictionary(x => (x.AcademicYear, x.Semester), x => x.N);
        var keys = counts.Keys.ToHashSet();
        foreach (var t in await _db.AcademicTerms.Where(t => t.DepartmentId == deptId).Select(t => new { t.Year, t.Semester }).ToListAsync())
            keys.Add((t.Year, t.Semester));
        var cur = CoursesController.CurrentAcademicYear();
        keys.Add((cur, Semester.Guz));
        keys.Add((cur, Semester.Bahar));
        var curSem = CurrentSemester();
        keys.Add((cur, curSem));
        if (hideClosed) keys.ExceptWith(await ClosedTermsAsync(deptId));
        return keys.OrderByDescending(k => k.Item1).ThenByDescending(k => (int)k.Item2)
            .Select(k => new DeptTermOptionDto(k.Item1, k.Item2, counts.GetValueOrDefault(k), k.Item1 == cur && k.Item2 == curSem)).ToList();
    }

    /// <summary>Güz döneminde tek, Bahar döneminde çift müfredat dönemindeki dersler okutulur; Yaz için katalogdan ders önerilmez.</summary>
    private static Semester? TermOf(int curriculumSemester) => curriculumSemester <= 0 ? null : curriculumSemester % 2 == 1 ? Semester.Guz : Semester.Bahar;

    /// <summary>Bölümün dekanlıkça kapatılmış ya da arşivlenmiş dönemleri.</summary>
    private async Task<HashSet<(string, Semester)>> ClosedTermsAsync(int deptId) =>
        (await _db.AcademicTerms.AsNoTracking().Where(t => t.DepartmentId == deptId && t.Status != TermStatus.Open)
            .Select(t => new { t.Year, t.Semester }).ToListAsync()).Select(t => (t.Year, t.Semester)).ToHashSet();

    /// <summary>Katalogda olup seçili yıl/dönemde açılmamış dersler; koordinatör adı bölüm hesaplarıyla eşleştirilir.</summary>
    private async Task<List<DeptCatalogPendingDto>> PendingAsync(int deptId, string year, Semester? sem)
    {
        var closed = await ClosedTermsAsync(deptId);
        var opened = (await _db.Courses.Where(c => c.DepartmentId == deptId && c.AcademicYear == year).Select(c => new { c.Code, c.Semester }).ToListAsync())
            .Select(c => (c.Code.ToUpperInvariant(), c.Semester)).ToHashSet();
        // Koordinatör önce bölüm hesaplarıyla, bulunamazsa fakültedeki öğretim elemanlarıyla eşleştirilir (başka bölümde kayıtlı hoca)
        var facultyId = await _db.Departments.Where(d => d.Id == deptId).Select(d => d.FacultyId).FirstAsync();
        var facultyPeople = await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && AccessRules.ResponsibleRoles.Contains(u.Role)
                        && (u.DepartmentId == deptId || u.FacultyId == facultyId || _db.Departments.Any(d => d.Id == u.DepartmentId && d.FacultyId == facultyId)))
            .ToListAsync();
        var people = facultyPeople.Where(u => u.DepartmentId == deptId).ToList();
        var catalog = await _db.DepartmentCatalogCourses.AsNoTracking().Where(c => c.DepartmentId == deptId)
            .OrderBy(c => c.CurriculumSemester).ThenBy(c => c.Code).ToListAsync();
        return catalog
            .Select(c => (c, term: TermOf(c.CurriculumSemester)))
            .Where(x => x.term != null && (sem == null || x.term == sem) && !opened.Contains((x.c.Code.ToUpperInvariant(), x.term!.Value)))
            .Select(x =>
            {
                var m = PersonNameMatcher.Match(x.c.Coordinator, people, u => u.FullName) ?? PersonNameMatcher.Match(x.c.Coordinator, facultyPeople, u => u.FullName);
                return new DeptCatalogPendingDto(x.c.Id, x.c.Code, x.c.Name, x.term!.Value, x.c.CurriculumSemester, x.c.Ects, x.c.CourseType,
                    x.c.Coordinator, m?.Id, m?.DisplayName, year, closed.Contains((year, x.term!.Value)), !x.c.IsActive);
            }).ToList();
    }

    /// <summary>Katalog dersinden seçili yıl/dönem için ders kaydı oluşturur (kaydetmez).</summary>
    private async Task<Course> NewCourseFromCatalogAsync(Department dept, DepartmentCatalogCourse cc, string year, Semester semester)
    {
        if (!cc.IsActive)
            throw new ApiException(409, $"{cc.Code} dersi pasif. Açmak için Dersleri Güncelle sayfasından dersi aktif yapın.") { Code = "COURSE_CLOSED" };
        if (await _db.Courses.AnyAsync(c => c.DepartmentId == dept.Id && c.AcademicYear == year && c.Semester == semester && c.Code == cc.Code))
            throw new ApiException(409, $"{cc.Code} dersi {year} {TermGuard.Label(semester)} döneminde zaten açılmış.");
        if (!dept.IsActive) throw new ApiException(409, $"{dept.Name} bölümü pasif olduğu için yeni ders açılamaz.");
        await _terms.EnsureOpenForNewCourseAsync(year, semester, dept.Id);
        var course = new Course
        {
            Code = cc.Code, Name = cc.Name, AcademicYear = year, Semester = semester, DepartmentId = dept.Id, Department = dept.Name,
            ClassLevel = ((cc.CurriculumSemester + 1) / 2).ToString(), CurriculumSemester = cc.CurriculumSemester, Ects = cc.Ects,
        };
        _db.Courses.Add(course);
        return course;
    }

    /// <summary>Bölüm başkanı: katalogdaki dersi seçili yıl/dönemde açar ve öğretim elemanlarını atar.</summary>
    [HttpPost("catalog/courses/{catalogId:int}/open")]
    public async Task<DeptCourseDto> OpenCatalogCourse(int catalogId, OpenCatalogCourseRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Katalogdan ders açmayı");
        var s = (await _access.GetSubjectAsync(User))!.Value;
        var cc = await _db.DepartmentCatalogCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == catalogId && c.DepartmentId == dept.Id)
                 ?? throw ApiException.NotFound("Katalogda bu ders bulunamadı.");
        var year = CoursesController.NormalizeYear(req.Year ?? "");
        var course = await NewCourseFromCatalogAsync(dept, cc, year, req.Semester);
        await ApplyInstructorsAsync(course, new SetCourseInstructorsRequest(req.UserIds ?? new(), req.AssistantUserIds ?? new()), s, allowEmpty: true);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.InstructorsAssigned, "Course", course.Id.ToString(), null,
            new { course.Code, course.AcademicYear, course.Semester, Responsible = req.UserIds, FromCatalog = true }, "Katalogdan ders açıldı", dept.Id);
        return await CourseDtoAsync(course.Id);
    }

    /// <summary>
    /// Bölüm başkanı: elle yeni ders açar (katalogda olmasa da). Dönem yarıyıldan çıkar: tek yarıyıl Güz, çift Bahar.
    /// Öğretim elemanı ve asistan seçimi isteğe bağlıdır; seçilmezse ders "öğretim elemanı atanmamış" görünür.
    /// </summary>
    [HttpPost("courses")]
    public async Task<DeptCourseDto> CreateCourse(CreateDeptCourseRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Ders açmayı");
        var s = (await _access.GetSubjectAsync(User))!.Value;
        var year = CoursesController.NormalizeYear(string.IsNullOrWhiteSpace(req.Year) ? CoursesController.CurrentAcademicYear() : req.Year);
        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        var name = (req.Name ?? "").Trim();
        if (code.Length == 0 || code.Length > 20) throw ApiException.BadRequest("Ders kodu zorunludur (en fazla 20 karakter).");
        if (name.Length == 0 || name.Length > 200) throw ApiException.BadRequest("Ders adı zorunludur (en fazla 200 karakter).");
        if (req.CurriculumSemester is < 1 or > 12) throw ApiException.BadRequest("Yarıyıl 1 ile 12 arasında olmalıdır.");
        if (req.Ects is { } e && (double.IsNaN(e) || e < 0 || e > 60)) throw ApiException.BadRequest("AKTS 0 ile 60 arasında olmalıdır.");
        var cc = new DepartmentCatalogCourse { Code = code, Name = name, CurriculumSemester = req.CurriculumSemester, Ects = req.Ects ?? 0 };
        var course = await NewCourseFromCatalogAsync(dept, cc, year, TermOf(req.CurriculumSemester)!.Value);
        if (req.Ects == null) course.Ects = null;
        await ApplyInstructorsAsync(course, new SetCourseInstructorsRequest(req.UserIds ?? new(), req.AssistantUserIds ?? new()), s, allowEmpty: true);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.InstructorsAssigned, "Course", course.Id.ToString(), null,
            new { course.Code, course.Name, course.AcademicYear, course.Semester, course.CurriculumSemester, Responsible = req.UserIds }, "Bölüm başkanı ders açtı", dept.Id);
        return await CourseDtoAsync(course.Id);
    }

    /// <summary>Bölüm başkanı: koordinatörü bir bölüm hesabıyla eşleşen bütün katalog derslerini açar ve o hesabı sorumlu atar.</summary>
    [HttpPost("catalog/open-matched")]
    public async Task<OpenMatchedResultDto> OpenMatched(OpenMatchedRequest req)
    {
        var dept = await EnsureHeadDepartmentAsync("Katalogdan ders açmayı");
        var s = (await _access.GetSubjectAsync(User))!.Value;
        var year = CoursesController.NormalizeYear(req.Year ?? "");
        var pending = await PendingAsync(dept.Id, year, req.Semester);
        var errors = new List<string>();
        var opened = 0;
        foreach (var p in pending.Where(p => p.MatchedUserId != null && !p.CourseClosed))
        {
            try
            {
                var cc = await _db.DepartmentCatalogCourses.AsNoTracking().FirstAsync(c => c.Id == p.CatalogCourseId);
                var course = await NewCourseFromCatalogAsync(dept, cc, year, p.Semester);
                await ApplyInstructorsAsync(course, new SetCourseInstructorsRequest(new List<int> { p.MatchedUserId!.Value }, new()), s);
                await _db.SaveChangesAsync();
                opened++;
            }
            catch (ApiException ex)
            {
                _db.ChangeTracker.Clear();
                errors.Add($"{p.Code}: {ex.Message}");
            }
        }
        if (opened > 0)
            await _audit.LogAsync(AuditActions.InstructorsAssigned, "Department", dept.Id.ToString(), null, new { Year = year, req.Semester, Opened = opened },
                "Koordinatörü eşleşen katalog dersleri açıldı", dept.Id);
        return new OpenMatchedResultDto(opened, pending.Count(p => !p.CourseClosed) - opened, errors);
    }

    /// <summary>Bölüm başkanı: bölümündeki dersin sorumlu öğretim elemanlarını belirler (asistanlar korunur). En az bir kişi seçilmelidir.</summary>
    [HttpPut("courses/{courseId:int}/instructors")]
    public async Task<DeptCourseDto> SetInstructors(int courseId, SetCourseInstructorsRequest req)
    {
        var s = await EnsureViewerAsync();
        var course = await _db.Courses.Include(c => c.Instructors).FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!AccessRules.CanAssignInstructors(s, course.DepartmentId))
            throw ApiException.Forbidden("Öğretim elemanını yalnızca dersin bölümünün başkanı atayabilir; bölüm dışındaki derslere atama yapılamaz.");
        await _terms.EnsureWritableAsync(courseId);   // [ROLLER] kapalı/arşivli dönemde atama yapılamaz

        var before = course.Instructors.Where(i => i.Role == CourseRole.Responsible).Select(i => i.UserId).OrderBy(x => x).ToList();
        await ApplyInstructorsAsync(course, req, s);
        var wanted = (req.UserIds ?? new()).Distinct().ToHashSet();
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.InstructorsAssigned, "Course", courseId.ToString(), new { Responsible = before },
            new { Responsible = wanted.OrderBy(x => x).ToList() }, null, course.DepartmentId);

        return await CourseDtoAsync(courseId);
    }

    private async Task<DeptCourseDto> CourseDtoAsync(int courseId)
    {
        var fresh = await _db.Courses.Include(c => c.Instructors).ThenInclude(i => i.User).Include(c => c.Exams).ThenInclude(e => e.Results)
            .FirstAsync(c => c.Id == courseId);
        return new DeptCourseDto(fresh.Id, fresh.Code, fresh.Name, fresh.AcademicYear, fresh.Semester, fresh.ClassLevel,
            fresh.Instructors.OrderBy(i => i.Role).ThenBy(i => i.User.FullName).Select(i => new DeptInstructorDto(i.UserId, i.User.DisplayName, i.User.Email, i.Role)).ToList(),
            fresh.Exams.OrderBy(e => e.Type).Select(e => new DeptExamDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, null, e.ReportStatus, e.ReportSubmittedAt, ReportFlow.IsReleased(e.ReportStatus))).ToList(),
            TermService.CanEvaluate(fresh.Exams), fresh.CurriculumSemester);
    }

    /// <summary>Kullanıcıların fakültesi: hesaptaki fakülte, yoksa bölümünün fakültesi.</summary>
    private async Task<Dictionary<int, int?>> FacultyOfUsersAsync(IEnumerable<int> ids)
    {
        var set = ids.ToHashSet();
        return await _db.Users.AsNoTracking().Where(u => set.Contains(u.Id))
            .Select(u => new { u.Id, F = u.FacultyId ?? _db.Departments.Where(d => d.Id == u.DepartmentId).Select(d => (int?)d.FacultyId).FirstOrDefault() })
            .ToDictionaryAsync(x => x.Id, x => x.F);
    }

    /// <summary>
    /// 13.12.2026: Bölüm başkanı: fakültedeki bütün aktif öğretim elemanları (öğretim elemanı ata penceresindeki
    /// "Fakültedeki tüm öğretim elemanları" seçeneği). Başka bölümdeki hoca bu bölümün dersine sorumlu atanabilir.
    /// </summary>
    [HttpGet("faculty-people")]
    public async Task<List<FacultyPersonDto>> FacultyPeople()
    {
        var dept = await EnsureHeadDepartmentAsync("Fakültedeki öğretim elemanlarını listelemeyi");
        var depts = await _db.Departments.AsNoTracking().Where(d => d.FacultyId == dept.FacultyId).ToDictionaryAsync(d => d.Id, d => d.Name);
        var ids = depts.Keys.ToList();
        var users = await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && AccessRules.ResponsibleRoles.Contains(u.Role) && ((u.DepartmentId != null && ids.Contains(u.DepartmentId.Value)) || u.FacultyId == dept.FacultyId))
            .OrderBy(u => u.FullName).ToListAsync();
        return users.Select(u => new FacultyPersonDto(u.Id, u.DisplayName, u.Email, u.Role, u.DepartmentId,
            u.DepartmentId != null && depts.TryGetValue(u.DepartmentId.Value, out var n) ? n : "Dekanlık")).ToList();
    }

    /// <summary>Sorumlu ve asistan atamasını doğrulayıp derse uygular (kaydetmez). Yeni (henüz kaydedilmemiş) derste de çalışır.</summary>
    private async Task ApplyInstructorsAsync(Course course, SetCourseInstructorsRequest req, Subject s, bool allowEmpty = false)
    {
        var wanted = (req.UserIds ?? new()).Distinct().ToHashSet();
        if (wanted.Count == 0 && !allowEmpty) throw ApiException.BadRequest("Derse en az bir sorumlu öğretim elemanı atanmalıdır.");
        var users = await _db.Users.Where(u => wanted.Contains(u.Id)).ToListAsync();
        if (users.Count != wanted.Count) throw ApiException.BadRequest("Geçersiz kullanıcı seçimi.");
        // Derste zaten görevli olanlar korunabilir; yeni eklenenler kendi bölümünden, aktif ve ders verebilen kullanıcı olmalı
        var already = course.Instructors.Select(i => i.UserId).ToHashSet();
        if (users.FirstOrDefault(u => u.Role == UserRole.Assistant) is { } asst)
            throw ApiException.BadRequest($"{asst.DisplayName} asistandır; dersin sorumlusu olamaz, yalnızca asistan olarak atanabilir.");
        // 13.12.2026: Sorumlu, fakültedeki herhangi bir bölümden olabilir (hoca birden fazla bölümde ders verebilir)
        var facultyOf = await FacultyOfUsersAsync(users.Select(u => u.Id));
        var myFaculty = await _db.Departments.Where(d => d.Id == s.DepartmentId).Select(d => (int?)d.FacultyId).FirstOrDefaultAsync();
        if (users.Any(u => !already.Contains(u.Id) && (!u.IsActive || !AccessRules.CanBeResponsible(u.Role)
                || (u.DepartmentId != s.DepartmentId && (myFaculty == null || facultyOf.GetValueOrDefault(u.Id) != myFaculty)))))
            throw ApiException.BadRequest("Yalnızca fakültenizdeki aktif öğretim elemanları sorumlu olarak atanabilir.");

        // Asistanlar: bölümdeki aktif Asistan hesapları. Listede olmayan asistanlar dersten çıkarılır.
        var assistantIds = (req.AssistantUserIds ?? new()).Distinct().ToHashSet();
        if (assistantIds.Overlaps(wanted)) throw ApiException.BadRequest("Aynı kişi hem sorumlu hem asistan olarak atanamaz.");
        var assistants = await _db.Users.Where(u => assistantIds.Contains(u.Id)).ToListAsync();
        if (assistants.Count != assistantIds.Count) throw ApiException.BadRequest("Geçersiz asistan seçimi.");
        if (assistants.Any(u => !u.IsActive || u.DepartmentId != s.DepartmentId || u.Role != UserRole.Assistant))
            throw ApiException.BadRequest("Asistan olarak yalnızca kendi bölümünüzdeki aktif Asistan hesapları atanabilir.");

        foreach (var ci in course.Instructors.Where(i => i.Role == CourseRole.Responsible && !wanted.Contains(i.UserId)).ToList())
        {
            _db.CourseInstructors.Remove(ci);
            course.Instructors.Remove(ci);
        }
        foreach (var uid in wanted)
        {
            var existing = course.Instructors.FirstOrDefault(i => i.UserId == uid);
            if (existing == null)
                course.Instructors.Add(new CourseInstructor { UserId = uid, Role = CourseRole.Responsible, AssignedByUserId = s.UserId, AssignedAt = DateTime.UtcNow });
            else if (existing.Role != CourseRole.Responsible)
                existing.Role = CourseRole.Responsible;
        }
        // Asistanlar: liste gönderildiyse dersin asistanları buna göre eşitlenir (gönderilmediyse olduğu gibi kalır).
        if (req.AssistantUserIds != null)
        {
            foreach (var ci in course.Instructors.Where(i => i.Role == CourseRole.Assistant && !assistantIds.Contains(i.UserId)).ToList())
            {
                _db.CourseInstructors.Remove(ci);
                course.Instructors.Remove(ci);
            }
            foreach (var uid in assistantIds)
            {
                var existing = course.Instructors.FirstOrDefault(i => i.UserId == uid);
                if (existing == null)
                    course.Instructors.Add(new CourseInstructor { UserId = uid, Role = CourseRole.Assistant, AssignedByUserId = s.UserId, AssignedAt = DateTime.UtcNow });
                else existing.Role = CourseRole.Assistant; // yanlışlıkla sorumlu yazılmışsa asistana çevrilir
            }
        }
    }
}
