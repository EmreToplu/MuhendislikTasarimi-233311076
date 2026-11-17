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

    public CoursesController(AppDbContext db, CourseAccessService access)
    {
        _db = db;
        _access = access;
    }

    private void EnsureNotPureAdmin()
    {
        if (User.Role() == UserRole.Admin)
            throw ApiException.Forbidden("Yönetici hesabının dersi bulunmaz; yalnızca yönetim panelini kullanabilir.");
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
        EnsureNotPureAdmin();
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
        EnsureNotPureAdmin();
        var userId = User.UserId();
        year ??= CurrentAcademicYear();
        var allYears = year.Equals("all", StringComparison.OrdinalIgnoreCase);

        IQueryable<Course> q = _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .Where(c => (allYears || c.AcademicYear == year) && c.Instructors.Any(i => i.UserId == userId));

        var courses = await q.OrderBy(c => c.Code).ToListAsync();
        return courses.Select(c => ToDto(c, userId)).ToList();
    }

    [HttpGet("{id:int}")]
    public async Task<CourseDto> Get(int id)
    {
        EnsureNotPureAdmin();
        await _access.GetCourseAsync(User, id);
        var course = await _db.Courses
            .Include(c => c.Instructors).ThenInclude(i => i.User)
            .Include(c => c.Exams).ThenInclude(e => e.Results)
            .FirstAsync(c => c.Id == id);
        return ToDto(course, User.UserId());
    }

    [HttpPost]
    public async Task<CourseDto> Create(CreateCourseRequest req)
    {
        EnsureNotPureAdmin();
        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        var name = (req.Name ?? "").Trim();
        var year = string.IsNullOrWhiteSpace(req.AcademicYear) ? CurrentAcademicYear() : NormalizeYear(req.AcademicYear);
        if (code.Length == 0 || name.Length == 0) throw ApiException.BadRequest("Ders kodu ve ders adı zorunludur.");

        var userId = User.UserId();
        if (await _db.Courses.AnyAsync(c => c.Code == code && c.AcademicYear == year && c.Semester == req.Semester
                                             && c.Instructors.Any(i => i.UserId == userId)))
            throw ApiException.BadRequest("Bu ders bu dönem için zaten panonuzda var.");

        var course = new Course { Code = code, Name = name, AcademicYear = year, Semester = req.Semester };
        ApplyInfo(course, req);
        course.Instructors.Add(new CourseInstructor { UserId = userId });
        _db.Courses.Add(course);
        await SaveTitleAsync(req.Title);
        await _db.SaveChangesAsync();
        return await Get(course.Id);
    }

    /// <summary>Ders bilgilerini düzenler (raporlarda kullanılan bölüm, öğretim türü, sınıf ve unvan dahil).</summary>
    [HttpPut("{id:int}")]
    public async Task<CourseDto> Update(int id, CreateCourseRequest req)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw ApiException.BadRequest("Ders adı zorunludur.");
        course.Name = name;
        if (!string.IsNullOrWhiteSpace(req.Code)) course.Code = req.Code.Trim().ToUpperInvariant();
        course.Semester = req.Semester;
        if (!string.IsNullOrWhiteSpace(req.AcademicYear)) course.AcademicYear = NormalizeYear(req.AcademicYear);
        ApplyInfo(course, req);
        await SaveTitleAsync(req.Title);
        await _db.SaveChangesAsync();
        return await Get(id);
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
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        if (await _db.Exams.AnyAsync(e => e.CourseId == id && e.Type == req.Type))
            throw new ApiException(409, "Bu ders için bu sınavın girişi zaten yapılmış. Yeni giriş açılamaz; mevcut girişi düzenleyebilirsiniz.");

        var exam = new Exam { CourseId = id, Course = course, Type = req.Type, Method = req.Method };
        _db.Exams.Add(exam);
        await _db.SaveChangesAsync();
        return ExamService.ToDto(exam);
    }

    // ------------------------------------------------------------- Öğrenme çıktıları (ders koduna bağlı)

    /// <summary>Dersin (ders koduna kayıtlı) öğrenme çıktıları ve Bologna listesinde kaç çıktı olduğu.</summary>
    [HttpGet("{id:int}/outcomes")]
    public async Task<CourseOutcomesDto> GetOutcomes(int id)
    {
        var course = await _access.GetCourseAsync(User, id);
        var list = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code && o.IsActive).OrderBy(o => o.Code)
            .Select(o => new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive)).ToListAsync(); // [YZ] yalnızca etkin sürümler
        var bologna = await _db.BolognaOutcomes.CountAsync(b => b.CourseCode == course.Code);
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
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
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
            // TODO-AUDIT: öğrenme çıktısı yeni sürüm (eski → yeni açıklama)
        }
        else await _db.SaveChangesAsync();
        return new OutcomeDto(cur.Id, cur.Code, cur.Description, cur.Version, cur.IsActive);
    }

    [HttpPost("{id:int}/outcomes")]
    public async Task<OutcomeDto> AddOutcome(int id, CreateOutcomeRequest req)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var code = (req.Code ?? "").Trim();
        var desc = (req.Description ?? "").Trim();
        if (code.Length == 0 || desc.Length == 0) throw ApiException.BadRequest("Çıktı kodu ve açıklaması zorunludur.");
        if (await _db.LearningOutcomes.AnyAsync(o => o.CourseCode == course.Code && o.Code == code && o.IsActive))
            throw ApiException.BadRequest($"{code} kodlu çıktı zaten tanımlı.");

        var maxVersion = await _db.LearningOutcomes.Where(x => x.CourseCode == course.Code && x.Code == code).Select(x => (int?)x.Version).MaxAsync() ?? 0;
        var o = new LearningOutcome { CourseCode = course.Code, Code = code, Description = desc, Version = maxVersion + 1, ValidFrom = DateTime.UtcNow, IsActive = true };
        _db.LearningOutcomes.Add(o);
        await _db.SaveChangesAsync();
        return new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive);
    }

    /// <summary>Tamamlanmış bir sınavda kullanılan çıktı silinmez, pasifleştirilir (eski raporlar bozulmaz).</summary>
    [HttpDelete("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<IActionResult> DeleteOutcome(int id, int outcomeId)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var o = await _db.LearningOutcomes.FirstOrDefaultAsync(x => x.Id == outcomeId && x.CourseCode == course.Code && x.IsActive)
                ?? throw ApiException.NotFound("Öğrenme çıktısı bulunamadı.");
        if (await UsedInCompletedExamAsync(o.Id)) o.IsActive = false;
        else _db.LearningOutcomes.Remove(o);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Dersin çıktı başarı eşiği (%). null = sistem varsayılanı.</summary>
    [HttpPut("{id:int}/outcome-threshold")]
    public async Task<IActionResult> SetThreshold(int id, CourseThresholdRequest req)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        if (req.Threshold is { } t && (double.IsNaN(t) || t < 0 || t > 100)) throw ApiException.BadRequest("Eşik 0 ile 100 arasında olmalıdır.");
        course.OutcomeThreshold = req.Threshold;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Ders kodu Bologna listesinde varsa çıktıları getirir (var olan kodlar atlanır).</summary>
    [HttpPost("{id:int}/outcomes/bologna")]
    public async Task<List<OutcomeDto>> ImportBologna(int id)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var bologna = await _db.BolognaOutcomes.Where(b => b.CourseCode == course.Code).ToListAsync();
        if (bologna.Count == 0) throw ApiException.NotFound($"{course.Code} dersi için Bologna listesinde öğrenme çıktısı bulunamadı.");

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

    public static CourseDto ToDto(Course c, int userId)
    {
        var exams = c.Exams.OrderBy(e => e.Type).Select(e =>
        {
            var present = e.Results.Where(r => !r.Absent).ToList();
            double? avg = e.CompletedStep >= 5 && present.Count > 0 ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
            return new ExamSummaryDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg, e.UpdatedAt);
        }).ToList();

        return new CourseDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester,
            c.Department, c.EducationType, c.ClassLevel,
            c.Instructors.Select(i => i.User.DisplayName).ToList(),
            exams,
            TermService.CanEvaluate(c.Exams),
            c.Instructors.Any(i => i.UserId == userId),
            c.Credit, c.Ects, c.CurriculumSemester, c.OutcomeThreshold); // [YZ]
    }
}
