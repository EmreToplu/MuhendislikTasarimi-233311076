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
        var ids = courses.Select(c => c.Id).ToList();
        var plans = await _db.CourseEvaluationPlans.Where(p => ids.Contains(p.CourseId)).ToDictionaryAsync(p => p.CourseId); // [SINAV]
        return courses.Select(c => ToDto(c, userId, plans.TryGetValue(c.Id, out var pl) ? EvaluationPlans.ParseWeights(pl.WeightsJson) : null)).ToList();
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
        var plan = await _db.CourseEvaluationPlans.FirstOrDefaultAsync(p => p.CourseId == id); // [SINAV]
        return ToDto(course, User.UserId(), plan == null ? null : EvaluationPlans.ParseWeights(plan.WeightsJson));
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
        // [SINAV] "Aynı türde sınav varsa 409" kuralı yalnızca Vize/Final/Bütünleme için; Proje/Ödev/Uygulama/Kısa sınav birden fazla olabilir.
        var exam = new Exam { CourseId = id, Course = course, Type = req.Type, Method = req.Method };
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
        return ExamService.ToDto(exam);
    }

    // ------------------------------------------------------------- Öğrenme çıktıları (ders koduna bağlı)

    /// <summary>Dersin (ders koduna kayıtlı) öğrenme çıktıları ve Bologna listesinde kaç çıktı olduğu.</summary>
    [HttpGet("{id:int}/outcomes")]
    public async Task<CourseOutcomesDto> GetOutcomes(int id)
    {
        var course = await _access.GetCourseAsync(User, id);
        var list = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).OrderBy(o => o.Code)
            .Select(o => new OutcomeDto(o.Id, o.Code, o.Description)).ToListAsync();
        var bologna = await _db.BolognaOutcomes.CountAsync(b => b.CourseCode == course.Code);
        return new CourseOutcomesDto(course.Code, list, bologna);
    }

    [HttpPut("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<OutcomeDto> UpdateOutcome(int id, int outcomeId, CreateOutcomeRequest req)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var o = await _db.LearningOutcomes.FirstOrDefaultAsync(x => x.Id == outcomeId && x.CourseCode == course.Code)
                ?? throw ApiException.NotFound("Öğrenme çıktısı bulunamadı.");
        var code = (req.Code ?? "").Trim();
        var desc = (req.Description ?? "").Trim();
        if (code.Length == 0 || desc.Length == 0) throw ApiException.BadRequest("Çıktı kodu ve açıklaması zorunludur.");
        if (await _db.LearningOutcomes.AnyAsync(x => x.CourseCode == course.Code && x.Code == code && x.Id != outcomeId))
            throw ApiException.BadRequest($"{code} kodlu çıktı zaten tanımlı.");
        o.Code = code;
        o.Description = desc;
        await _db.SaveChangesAsync();
        return new OutcomeDto(o.Id, o.Code, o.Description);
    }

    [HttpPost("{id:int}/outcomes")]
    public async Task<OutcomeDto> AddOutcome(int id, CreateOutcomeRequest req)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var code = (req.Code ?? "").Trim();
        var desc = (req.Description ?? "").Trim();
        if (code.Length == 0 || desc.Length == 0) throw ApiException.BadRequest("Çıktı kodu ve açıklaması zorunludur.");
        if (await _db.LearningOutcomes.AnyAsync(o => o.CourseCode == course.Code && o.Code == code))
            throw ApiException.BadRequest($"{code} kodlu çıktı zaten tanımlı.");

        var o = new LearningOutcome { CourseCode = course.Code, Code = code, Description = desc };
        _db.LearningOutcomes.Add(o);
        await _db.SaveChangesAsync();
        return new OutcomeDto(o.Id, o.Code, o.Description);
    }

    [HttpDelete("{id:int}/outcomes/{outcomeId:int}")]
    public async Task<IActionResult> DeleteOutcome(int id, int outcomeId)
    {
        EnsureNotPureAdmin();
        var course = await _access.GetCourseAsync(User, id);
        var o = await _db.LearningOutcomes.FirstOrDefaultAsync(x => x.Id == outcomeId && x.CourseCode == course.Code)
                ?? throw ApiException.NotFound("Öğrenme çıktısı bulunamadı.");
        _db.LearningOutcomes.Remove(o);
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

        var existing = await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).Select(o => o.Code).ToListAsync();
        foreach (var b in bologna.Where(b => !existing.Contains(b.Code)))
            _db.LearningOutcomes.Add(new LearningOutcome { CourseCode = course.Code, Code = b.Code, Description = b.Description });
        await _db.SaveChangesAsync();

        return await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).OrderBy(o => o.Code)
            .Select(o => new OutcomeDto(o.Id, o.Code, o.Description)).ToListAsync();
    }

    // ------------------------------------------------------------- Dönüşüm

    public static CourseDto ToDto(Course c, int userId, IReadOnlyDictionary<string, double>? planWeights = null)
    {
        var exams = c.Exams.OrderBy(e => e.Type).ThenBy(e => e.Sequence).Select(e =>
        {
            var present = e.Results.Where(r => !r.Absent).ToList();
            double? avg = e.CompletedStep >= 5 && present.Count > 0 ? Math.Round(present.Average(r => r.FinalScore), 2) : null;
            return new ExamSummaryDto(e.Id, e.Type, e.Method, e.CompletedStep, e.CompletedStep >= 5, e.Results.Count, avg, e.UpdatedAt, e.Title, e.Sequence);
        }).ToList();

        return new CourseDto(c.Id, c.Code, c.Name, c.AcademicYear, c.Semester,
            c.Department, c.EducationType, c.ClassLevel,
            c.Instructors.Select(i => i.User.DisplayName).ToList(),
            exams,
            EvaluationPlans.CanEvaluate(c.Exams, planWeights is { Count: > 0 } ? planWeights : EvaluationPlans.DefaultWeights), // [SINAV] plana göre
            c.Instructors.Any(i => i.UserId == userId));
    }
}
