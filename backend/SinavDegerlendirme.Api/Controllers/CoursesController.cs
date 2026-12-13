using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/courses")]
public class CoursesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly TermGuard _terms;      // [ROLLER]
    private readonly AuditService _audit;   // [ROLLER]

    public CoursesController(AppDbContext db, CourseAccessService access, TermGuard terms, AuditService audit)
    {
        _db = db;
        _access = access;
        _terms = terms;
        _audit = audit;
    }


    /// <summary>Şu anki akademik yıl: Eylül ve sonrası yeni yıl başlar (örn. Ekim 2026 → 2026-2027).</summary>
    public static string CurrentAcademicYear()
    {
        var now = DateTime.Now;
        int start = now.Month >= 9 ? now.Year : now.Year - 1;
        return $"{start}-{start + 1}";
    }

    [HttpGet("years")]
    public async Task<List<string>> Years()
    {
        var me = User.UserId();
        var years = await _db.Courses.Where(c => c.Instructors.Any(i => i.UserId == me))
            .Select(c => c.AcademicYear).Distinct().ToListAsync();
        years.Add(CurrentAcademicYear());
        return years.Distinct().OrderByDescending(y => y).ToList();
    }

    /// <summary>Panodaki dersler: yalnızca kullanıcının eğitmeni olduğu dersler (rolü ne olursa olsun). year=all → tüm yıllar.</summary>
    [HttpGet]
    public async Task<List<CourseDto>> List([FromQuery] string? year)
    {
        var userId = User.UserId();
        year ??= CurrentAcademicYear();
        var allYears = year.Equals("all", StringComparison.OrdinalIgnoreCase);

        IQueryable<Course> q = _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .Where(c => (allYears || c.AcademicYear == year) && c.Instructors.Any(i => i.UserId == userId));

        var courses = await q.OrderBy(c => c.Code).ToListAsync();
        var ids = courses.Select(c => c.Id).ToList();
        var plans = await _db.CourseEvaluationPlans.Where(p => ids.Contains(p.CourseId)).ToDictionaryAsync(p => p.CourseId); // [SINAV]
        var list = courses.Select(c => ToDto(c, userId, plans.TryGetValue(c.Id, out var pl) ? EvaluationPlans.ParseWeights(pl.WeightsJson) : null)).ToList();
        for (int i = 0; i < list.Count; i++) list[i] = list[i] with { TermClosed = await _terms.IsClosedAsync(courses[i]) };   // [ROLLER]
        return list;
    }

    /// <summary>Ders detayı (okuma): dersi verenler, bölümün başkanı (salt-okuma) ve fakültenin dekanlığı görebilir.</summary>
    [HttpGet("{id:int}")]
    public async Task<CourseDto> Get(int id)
    {
        await _access.GetCourseForViewAsync(User, id);
        var course = await _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .Include(c => c.Exams).ThenInclude(e => e.Projects)   // 4. adımda eklenen proje notları kartta bileşen olarak görünür
            .FirstAsync(c => c.Id == id);
        var plan = await _db.CourseEvaluationPlans.FirstOrDefaultAsync(p => p.CourseId == id); // [SINAV]
        var dto = ToDto(course, User.UserId(), plan == null ? null : EvaluationPlans.ParseWeights(plan.WeightsJson)) with { TermClosed = await _terms.IsClosedAsync(course) };
        // [ROLLER] Bölüm başkanı (dersi vermiyorsa) yalnızca rapor sayfalarının başlığı için ders kimliğini alır; sınav listesi verilmez
        return await _access.CanOpenCoursePageAsync(User, id) ? dto : dto with { Exams = new() };
    }

    /// <summary>
    /// [ROLLER] Dersleri yalnızca bölüm başkanı açar (Bölüm Yönetimi > Dersler: <c>POST api/department/courses</c>, katalogdan
    /// <c>POST api/department/catalog/courses/{id}/open</c>). Bu eski uç artık ders açmaz.
    /// </summary>
    [HttpPost]
    public async Task<CourseDto> Create(CreateCourseRequest req)
    {
        await Task.CompletedTask;   // imza (async) API sözleşmesi için korunur
        throw ApiException.Forbidden("Dersleri bölüm başkanı Bölüm Yönetimi > Dersler sayfasından açar. Dersinizin açılması için bölüm başkanınıza başvurun.");
    }

    /// <summary>Ders bilgilerini düzenler (raporlarda kullanılan bölüm, öğretim türü, sınıf ve unvan dahil).</summary>
    [HttpPut("{id:int}")]
    public async Task<CourseDto> Update(int id, CreateCourseRequest req)
    {
        var course = await _access.EnsureResponsibleAsync(User, id);   // [ROLLER] asistan ders bilgilerini değiştiremez
        await _terms.EnsureWritableAsync(id);   // [ROLLER] kapalı/arşivli dönemde ders verisi değişmez
        var originalDeptId = course.DepartmentId;
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Ders adı zorunludur.");
        var before = new { course.Code, course.Name, course.AcademicYear, course.Semester, course.Department, course.DepartmentId, course.EducationType, course.ClassLevel };
        var newYear = !string.IsNullOrWhiteSpace(req.AcademicYear) ? NormalizeYear(req.AcademicYear) : course.AcademicYear;
        if (newYear != course.AcademicYear || req.Semester != course.Semester)
            await _terms.EnsureOpenForNewCourseAsync(newYear, req.Semester, req.DepartmentId ?? course.DepartmentId);   // dönem değişiyorsa yeni dönem açık olmalı
        course.Name = name;
        if (!string.IsNullOrWhiteSpace(req.Code)) course.Code = req.Code.Trim().ToUpperInvariant();
        course.Semester = req.Semester;
        course.AcademicYear = newYear;
        ApplyInfo(course, req);
        await ApplyDepartmentAsync(course, req, isNew: false, originalDeptId);
        await SaveTitleAsync(req.Title);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.CourseUpdated, "Course", id.ToString(), before,
            new { course.Code, course.Name, course.AcademicYear, course.Semester, course.Department, course.DepartmentId, course.EducationType, course.ClassLevel },
            null, course.DepartmentId);
        return await Get(id);
    }

    /// <summary>Dersi siler: yalnızca sorumlu öğretim elemanı; sınav verisi olan ders silinemez (geçmiş kayıtlar korunur).</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var course = await _access.EnsureResponsibleAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        if (await _db.Exams.AnyAsync(e => e.CourseId == id))
            throw new ApiException(409, "Sınav girişi yapılmış ders silinemez; geçmiş kayıtlar korunur.");
        var before = new { course.Code, course.Name, course.AcademicYear, course.Semester, course.DepartmentId };
        _db.CourseInstructors.RemoveRange(_db.CourseInstructors.Where(ci => ci.CourseId == id));
        _db.Courses.Remove(course);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.CourseDeleted, "Course", id.ToString(), before, null, null, course.DepartmentId);
        return NoContent();
    }

    /// <summary>"2026-2027" biçimini doğrular (ikinci yıl birincinin bir fazlası, 2000–2100 arası).</summary>
    public static string NormalizeYear(string input)
    {
        var m = System.Text.RegularExpressions.Regex.Match(input.Trim(), @"^(\d{4})\s*[-–/]\s*(\d{4})$");
        if (!m.Success || int.Parse(m.Groups[2].Value) != int.Parse(m.Groups[1].Value) + 1
            || int.Parse(m.Groups[1].Value) is < 2000 or > 2100)
            throw ApiException.BadRequest("Akademik yıl \"2026-2027\" biçiminde olmalıdır (ikinci yıl birincinin bir fazlası).");
        return $"{m.Groups[1].Value}-{m.Groups[2].Value}";
    }

    private static void ApplyInfo(Course c, CreateCourseRequest req)
    {
        c.Department = (req.Department ?? "").Trim();
        c.EducationType = (req.EducationType ?? "").Trim();
        c.ClassLevel = (req.ClassLevel ?? "").Trim();
    }

    /// <summary>
    /// [ROLLER] Bölüm kaydını (DepartmentId) çözer ve Department metnini bölüm adıyla eşitler. Öncelik: istekteki DepartmentId →
    /// metnin mevcut bir bölümle eşleşmesi → (yeni derste) kullanıcının bölümü. Hiçbiri yoksa yalnızca metin kalır.
    /// </summary>
    private async Task ApplyDepartmentAsync(Course c, CreateCourseRequest req, bool isNew, int? originalDeptId = null)
    {
        var me = await _db.Users.AsNoTracking().Where(u => u.Id == User.UserId()).Select(u => new { u.DepartmentId, u.FacultyId, u.Role }).FirstOrDefaultAsync();
        IQueryable<Department> depts = _db.Departments;
        if (me?.FacultyId != null) depts = depts.Where(d => d.FacultyId == me.FacultyId);

        Department? dept = null;
        if (req.DepartmentId != null)
            dept = await depts.FirstOrDefaultAsync(d => d.Id == req.DepartmentId) ?? throw ApiException.BadRequest("Seçilen bölüm bulunamadı.");
        else if (!string.IsNullOrWhiteSpace(c.Department))
        {
            var key = Logic.OrgRules.NameKey(c.Department);
            dept = (await depts.ToListAsync()).FirstOrDefault(d => Logic.OrgRules.NameKey(d.Name) == key);
        }
        else if (isNew && me?.DepartmentId != null)
            dept = await depts.FirstOrDefaultAsync(d => d.Id == me.DepartmentId);

        if (!isNew) EnsureDepartmentChangeAllowed(originalDeptId, dept?.Id, !string.IsNullOrWhiteSpace(c.Department),
            me?.Role == UserRole.DepartmentHead && (originalDeptId == null || originalDeptId == me.DepartmentId), me?.DepartmentId);
        if (dept != null && !dept.IsActive && (isNew || c.DepartmentId != dept.Id))
            throw ApiException.BadRequest($"{dept.Name} bölümü pasif; bu bölüme ders eklenemez.");
        if (dept != null) { c.DepartmentId = dept.Id; c.Department = dept.Name; }
        else if (!string.IsNullOrWhiteSpace(c.Department)) c.DepartmentId = null;   // listede olmayan serbest metin
    }

    public const string DepartmentChangeMessage = "Dersin bölümünü yalnızca bölüm başkanı değiştirebilir.";

    /// <summary>
    /// [ROLLER] Ders düzenlemede bölüm kuralı (saf): bölümü olan ders için farklı bölüm (ya da bölümü silen serbest metin) yalnızca bölüm başkanı;
    /// bölümü boş eski derse ilk atamada öğretim elemanı yalnızca kendi bölümünü seçebilir. Aksi halde 403.
    /// </summary>
    public static void EnsureDepartmentChangeAllowed(int? originalDeptId, int? resolvedDeptId, bool freeTextGiven, bool isHead, int? myDeptId)
    {
        if (isHead) return;
        if (originalDeptId != null)
        {
            if (resolvedDeptId != originalDeptId && (resolvedDeptId != null || freeTextGiven)) throw ApiException.Forbidden(DepartmentChangeMessage);
            return;
        }
        if (resolvedDeptId != null && resolvedDeptId != myDeptId) throw ApiException.Forbidden(DepartmentChangeMessage);
    }

    /// <summary>Dersi açan öğretim üyesinin unvanını profiline kaydeder.</summary>
    private async Task SaveTitleAsync(string? title)
    {
        if (title == null) return;
        var me = await _db.Users.FindAsync(User.UserId());
        if (me != null) me.Title = title.Trim();
    }

    /// <summary>
    /// Yeni sınav girişi başlatır. Her derste her sınav türünden (Vize/Final/Bütünleme) yalnızca bir giriş olabilir;
    /// giriş yapıldıktan sonra yeni giriş açılamaz, mevcut giriş yalnızca düzenlenir (eski "replace" ile silme kaldırıldı).
    /// </summary>
    [HttpPost("{id:int}/exams")]
    public async Task<ExamDto> CreateExam(int id, CreateExamRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER] kapalı/arşivli dönemde sınav oluşturulamaz
        // [SINAV] "Aynı türde sınav varsa 409" kuralı yalnızca Vize/Final/Bütünleme için; Proje/Ödev/Uygulama/Kısa sınav birden fazla olabilir.
        var exam = new Exam { CourseId = id, Course = course, Type = req.Type, Method = req.Method };
        // [SINAV] Proje / ödev / uygulama / kısa sınav bir ana sınava (Vize, Final, Bütünleme) bağlanır ve onun notunun bir yüzdesini oluşturur.
        if (ComponentMix.IsComponent(req.Type))
        {
            if (req.ParentType is not { } parent || !ComponentMix.IsMain(parent))
                throw ApiException.BadRequest("Bileşenin hangi sınava (Vize, Final ya da Bütünleme) ait olduğunu seçin.");
            exam.ParentType = parent;
            exam.ParentWeight = await ValidParentWeightAsync(id, parent, req.ParentWeight ?? 0, null);
        }
        else if (req.ParentType != null) throw ApiException.BadRequest("Vize, Final ve Bütünleme başka bir sınava bağlanamaz.");
        if (EvaluationPlans.IsSingle(req.Type))
        {
            if (await _db.Exams.AnyAsync(e => e.CourseId == id && e.Type == req.Type))
                throw new ApiException(409, "Bu ders için bu sınavın girişi zaten yapılmış. Yeni giriş açılamaz; mevcut girişi düzenleyebilirsiniz.");
        }
        else
        {
            var existing = await _db.Exams.Where(e => e.CourseId == id && e.Type == req.Type).Select(e => new { e.Sequence, e.Title }).ToListAsync();
            exam.Sequence = existing.Count == 0 ? 1 : existing.Max(e => e.Sequence) + 1;
            var title = (req.Title ?? "").Trim();
            if (title.Length == 0) title = $"{OpticalParser.ExamTypeName(req.Type)} {exam.Sequence}";
            if (title.Length > 80) throw ApiException.BadRequest("Bileşen adı en çok 80 karakter olabilir.");
            if (existing.Any(e => string.Equals(e.Title, title, StringComparison.OrdinalIgnoreCase)))
                throw ApiException.BadRequest($"\"{title}\" adlı bir bileşen zaten var.");
            exam.Title = title;
        }
        _db.Exams.Add(exam);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(AuditActions.ExamCreated, "Exam", exam.Id.ToString(), null,
            new { exam.Type, exam.Method, exam.Title, exam.ParentType }, null, course.DepartmentId, courseId: id);   // [KAYIT]
        return ExamService.ToDto(exam);
    }

    /// <summary>Bileşen yüzdesini doğrular: 1–99 arası ve aynı ana sınavdaki bileşenlerin toplamı %99'u geçmez.</summary>
    private async Task<double> ValidParentWeightAsync(int courseId, ExamType parent, double weight, int? exceptExamId)
    {
        if (double.IsNaN(weight) || weight < 1 || weight > ComponentMix.MaxTotalWeight)
            throw ApiException.BadRequest($"Bileşenin yüzdesi 1 ile {ComponentMix.MaxTotalWeight:0} arasında olmalıdır.");
        weight = Math.Round(weight, 2);
        var others = await _db.Exams.Where(e => e.CourseId == courseId && e.ParentType == parent && e.Id != exceptExamId).SumAsync(e => (double?)e.ParentWeight) ?? 0;
        if (others + weight > ComponentMix.MaxTotalWeight)
            throw ApiException.BadRequest($"{OpticalParser.ExamTypeName(parent)} için bileşenlerin toplamı en fazla %{ComponentMix.MaxTotalWeight:0} olabilir; " +
                $"diğer bileşenler %{others:0.##} kullanıyor, en fazla %{ComponentMix.MaxTotalWeight - others:0.##} ekleyebilirsiniz.");
        return weight;
    }

    /// <summary>[SINAV] Bileşenin bağlı olduğu sınavdaki yüzdesini değiştirir.</summary>
    [HttpPut("{id:int}/exams/{examId:int}/parent-weight")]
    public async Task<ExamSummaryDto> SetParentWeight(int id, int examId, SetParentWeightRequest req)
    {
        await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);
        var e = await _db.Exams.Include(x => x.Results).FirstOrDefaultAsync(x => x.Id == examId && x.CourseId == id) ?? throw ApiException.NotFound("Bileşen bulunamadı.");
        if (e.ParentType is not { } parent) throw ApiException.BadRequest("Bu kayıt bir sınava bağlı bileşen değil.");
        var before = e.ParentWeight;
        e.ParentWeight = await ValidParentWeightAsync(id, parent, req.ParentWeight, e.Id);
        await _db.SaveChangesAsync();
        await _audit.LogAsync("ComponentWeightChanged", "Exam", e.Id.ToString(), new { ParentWeight = before }, new { e.ParentWeight, Parent = parent }, null);
        var present = e.Results.Where(r => !r.Absent).ToList();
        double? avg = e.CompletedStep >= 5 && present.Count > 0 ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
        return new ExamSummaryDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg, e.UpdatedAt, e.Title, e.Sequence, e.ParentType, e.ParentWeight,
            null, e.ReportStatus, e.ReportSubmittedAt, e.ReportReviewNote);
    }

    // ------------------------------------------------------------- Öğrenme çıktıları (ders koduna bağlı)

    /// <summary>Dersin (ders koduna kayıtlı) öğrenme çıktıları ve Bologna listesinde kaç çıktı olduğu.</summary>
    [HttpGet("{id:int}/outcomes")]
    public async Task<CourseOutcomesDto> GetOutcomes(int id)
    {
        var course = await _access.GetCourseForPageAsync(User, id);   // [ROLLER] ders sayfası verisi
        // Çıktı yoksa bölüm kataloğundan gelir. [YETKI] Bu bir yazmadır: yalnızca dersi verenler tetikler (başkan/dekan bakışı salt-okuma)
        if (await _access.CanAccessAsync(User, id)) await CourseOutcomeSync.EnsureFromCatalogAsync(_db, course);
        var list = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code && o.IsActive).OrderBy(o => o.Code)
            .Select(o => new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive)).ToListAsync(); // [YZ] yalnızca etkin sürümler
        var bologna = (await BolognaCatalogService.OutcomesForCourseAsync(_db, course.DepartmentId, course.Code)).Count;
        return new CourseOutcomesDto(course.Code, list, bologna, course.OutcomeThreshold); // [YZ]
    }

    /// <summary>Bir çıktının daha önce tamamlanmış (5 adımı bitmiş) bir sınavda kullanılıp kullanılmadığı.</summary>
    private Task<bool> UsedInCompletedExamAsync(int outcomeId) =>
        _db.QuestionOutcomes.AnyAsync(q => q.LearningOutcomeId == outcomeId && _db.Exams.Any(e => e.Id == q.ExamId && e.CompletedStep >= 5));

    /// <summary>
    /// [YZ] Elle düzenleme sürüm kuralına uyar: çıktı tamamlanmış bir sınavda kullanıldıysa yeni sürüm açılır (eski kayıt pasif olur,
    /// eski sınavlar ve raporlar eski sürüme bağlı kalır); kullanılmadıysa yerinde düzenlenir.
    /// </summary>
    [HttpPut("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<OutcomeDto> UpdateOutcome(int id, int outcomeId, CreateOutcomeRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        var o = await _db.LearningOutcomes.FirstOrDefaultAsync(x => x.Id == outcomeId && x.CourseCode == course.Code && x.IsActive)
                ?? throw ApiException.NotFound("Öğrenme çıktısı bulunamadı.");
        var code = (req.Code ?? "").Trim();
        var desc = (req.Description ?? "").Trim();
        if (code.Length == 0 || desc.Length == 0) throw ApiException.BadRequest("Çıktı kodu ve açıklaması zorunludur.");
        if (await _db.LearningOutcomes.AnyAsync(x => x.CourseCode == course.Code && x.Code == code && x.IsActive && x.Id != outcomeId))
            throw ApiException.BadRequest($"{code} kodlu çıktı zaten tanımlı.");

        var maxVersion = await _db.LearningOutcomes.Where(x => x.CourseCode == course.Code && x.Code == code).Select(x => (int?)x.Version).MaxAsync() ?? o.Version;
        var (cur, created) = BolognaDiff.EditOutcome(o, code, desc, await UsedInCompletedExamAsync(o.Id), maxVersion, DateTime.UtcNow);
        if (created)
        {
            _db.LearningOutcomes.Add(cur);
            await _db.SaveChangesAsync();
            // Yarım kalan sınavların bağlantıları yeni sürüme taşınır; tamamlanmış sınavlar eski sürümde kalır
            await _db.QuestionOutcomes.Where(q => q.LearningOutcomeId == o.Id && _db.Exams.Any(e => e.Id == q.ExamId && e.CompletedStep < 5))
                .ExecuteUpdateAsync(set => set.SetProperty(q => q.LearningOutcomeId, cur.Id));
            await _audit.LogAsync("OutcomeVersioned", "LearningOutcome", o.Id.ToString(), new { o.Code, o.Description, o.Version },
                new { cur.Code, cur.Description, cur.Version }, null, course.DepartmentId);
        }
        else await _db.SaveChangesAsync();
        await CourseOutcomeSync.WriteBackToCatalogAsync(_db, course);   // bölüm kataloğu da güncellenir
        return new OutcomeDto(cur.Id, cur.Code, cur.Description, cur.Version, cur.IsActive);
    }

    [HttpPost("{id:int}/outcomes")]
    public async Task<OutcomeDto> AddOutcome(int id, CreateOutcomeRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        var code = (req.Code ?? "").Trim();
        var desc = (req.Description ?? "").Trim();
        if (code.Length == 0 || desc.Length == 0) throw ApiException.BadRequest("Çıktı kodu ve açıklaması zorunludur.");
        if (await _db.LearningOutcomes.AnyAsync(o => o.CourseCode == course.Code && o.Code == code && o.IsActive))
            throw ApiException.BadRequest($"{code} kodlu çıktı zaten tanımlı.");

        var maxVersion = await _db.LearningOutcomes.Where(x => x.CourseCode == course.Code && x.Code == code).Select(x => (int?)x.Version).MaxAsync() ?? 0;
        var o = new LearningOutcome { CourseCode = course.Code, Code = code, Description = desc, Version = maxVersion + 1, ValidFrom = DateTime.UtcNow, IsActive = true };
        _db.LearningOutcomes.Add(o);
        await _db.SaveChangesAsync();
        await CourseOutcomeSync.WriteBackToCatalogAsync(_db, course);
        return new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive);
    }

    /// <summary>Tamamlanmış bir sınavda kullanılan çıktı silinmez, pasifleştirilir (eski raporlar bozulmaz).</summary>
    [HttpDelete("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<IActionResult> DeleteOutcome(int id, int outcomeId)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        var o = await _db.LearningOutcomes.FirstOrDefaultAsync(x => x.Id == outcomeId && x.CourseCode == course.Code && x.IsActive)
                ?? throw ApiException.NotFound("Öğrenme çıktısı bulunamadı.");
        if (await UsedInCompletedExamAsync(o.Id)) o.IsActive = false;
        else _db.LearningOutcomes.Remove(o);
        await _db.SaveChangesAsync();
        await CourseOutcomeSync.WriteBackToCatalogAsync(_db, course);
        return NoContent();
    }

    /// <summary>Dersin çıktı başarı eşiği (%). null = sistem varsayılanı.</summary>
    [HttpPut("{id:int}/outcome-threshold")]
    public async Task<IActionResult> SetThreshold(int id, CourseThresholdRequest req)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        if (req.Threshold is { } t && (double.IsNaN(t) || t < 0 || t > 100)) throw ApiException.BadRequest("Eşik 0 ile 100 arasında olmalıdır.");
        course.OutcomeThreshold = req.Threshold;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Dersin Bologna çıktılarını getirir (var olan kodlar atlanır). Kaynak: bölüm başkanının Bologna'dan aktardığı bölüm kataloğu,
    /// yoksa eski CSV listesi.
    /// </summary>
    [HttpPost("{id:int}/outcomes/bologna")]
    public async Task<List<OutcomeDto>> ImportBologna(int id)
    {
        var course = await _access.GetCourseAsync(User, id);
        await _terms.EnsureWritableAsync(id);   // [ROLLER]
        var bologna = await BolognaCatalogService.OutcomesForCourseAsync(_db, course.DepartmentId, course.Code);
        if (bologna.Count == 0)
            throw ApiException.NotFound($"{course.Code} dersi için Bologna kataloğunda öğrenme çıktısı bulunamadı. Bölüm başkanı Bölüm Yönetimi'nden Bologna'dan dersleri getirmeli ya da ders kodu katalogdakiyle aynı olmalı.");

        var existing = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).ToListAsync();
        foreach (var b in bologna.Where(b => !existing.Any(e => e.IsActive && e.Code == b.Code)))
            _db.LearningOutcomes.Add(new LearningOutcome
            {
                CourseCode = course.Code, Code = b.Code, Description = b.Description,
                Version = existing.Where(e => e.Code == b.Code).Select(e => e.Version).DefaultIfEmpty(0).Max() + 1, ValidFrom = DateTime.UtcNow, IsActive = true,
            });
        await _db.SaveChangesAsync();

        return await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code && o.IsActive).OrderBy(o => o.Code)
            .Select(o => new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive)).ToListAsync();
    }

    // ------------------------------------------------------------- Dönüşüm

    public static CourseDto ToDto(Course c, int userId, IReadOnlyDictionary<string, double>? planWeights = null)
    {
        var mine = c.Instructors.FirstOrDefault(i => i.UserId == userId);
        // [RAPOR] Başkan/dekan bakışında Taslak sınavın ortalaması gösterilmez
        var exams = c.Exams.OrderBy(e => e.Type).ThenBy(e => e.Sequence).Select(e =>
        {
            var present = e.Results.Where(r => !r.Absent).ToList();
            double? avg = e.CompletedStep >= 5 && present.Count > 0 && ReportFlow.CountsInAggregate(mine != null, e.ReportStatus)
                ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
            return new ExamSummaryDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg, e.UpdatedAt, e.Title, e.Sequence,
                e.ParentType, e.ParentWeight,
                e.Projects.Where(p => p.IsActive).OrderBy(p => p.Id).Select(p => new ExamProjectSummaryDto(p.Name, p.Mode, p.Weight, p.Id, p.Kind, p.GetScores().Count)).ToList(),
                e.ReportStatus, e.ReportSubmittedAt, e.ReportReviewNote);
        }).ToList();
        bool hasUnreleased = mine == null && c.Exams.Any(e => e.CompletedStep >= 5 && !ReportFlow.IsReleased(e.ReportStatus));
        return new CourseDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester,
            c.Department, c.EducationType, c.ClassLevel,
            // Eğitmen listesinde yalnızca sorumlular (asistanlar yazılmaz)
            c.Instructors.Where(i => i.Role == CourseRole.Responsible).OrderBy(i => i.AssignedAt).Select(i => i.User.DisplayName).ToList(),
            exams,
            !hasUnreleased && EvaluationPlans.CanEvaluate(c.Exams, planWeights is { Count: > 0 } ? planWeights : EvaluationPlans.DefaultWeights), // [SINAV] plana göre; [RAPOR] gönderilmemiş sınav varken başkan/dekan için kapalı
            mine != null,
            mine?.Role, mine != null, mine?.Role == CourseRole.Responsible, c.DepartmentId,
            c.Credit, c.Ects, c.CurriculumSemester, c.OutcomeThreshold); // [YZ]
    }
}
