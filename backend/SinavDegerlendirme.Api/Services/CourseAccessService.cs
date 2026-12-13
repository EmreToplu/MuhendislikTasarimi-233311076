using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Ders erişim kuralı — tek nokta. Kararlar <see cref="AccessRules"/> (saf kurallar) ile verilir.
///  - Yazma (<see cref="CanAccessAsync"/>): yalnızca dersin sorumlusu ya da asistanı (CourseInstructors kaydı).
///  - Okuma (<see cref="CanViewAsync"/>): yazabilenler + Bölüm Başkanı (kendi bölümü) + Dekanlık (kendi fakültesi).
///  - Sorumlu (<see cref="IsResponsibleAsync"/>): ders bilgisi düzenleme/silme, asistan atama.
///  - Admin: ders işlemi yapmaz (yalnızca yönetim paneli / raporlama).
/// Rol ve bölüm bilgisi her çağrıda veritabanından okunur (belirteçteki rol eski kalmış olabilir).
/// </summary>
public class CourseAccessService
{
    private readonly AppDbContext _db;
    public CourseAccessService(AppDbContext db) => _db = db;

    /// <summary>Kullanıcıyı veritabanından yükler (rol, bölüm, fakülte); pasif/silinmişse null.</summary>
    public async Task<Subject?> GetSubjectAsync(ClaimsPrincipal user)
    {
        var id = user.UserId();
        var u = await _db.Users.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Role, x.DepartmentId, x.FacultyId, x.IsActive }).FirstOrDefaultAsync();
        return u is { IsActive: true } ? new Subject(u.Role, id, u.DepartmentId, u.FacultyId) : null;
    }

    /// <summary>
    /// [YETKI] Dekanlık yetkisi: rol veritabanından okunur (belirteçteki rol eski olabilir). Pasif/silinmiş hesap ya da
    /// başka rol → 403. Yan etkili her işlemden önce çağrılmalıdır.
    /// </summary>
    public async Task<Subject> EnsureDeanAsync(ClaimsPrincipal user, string message = "Bu işlemi yalnızca dekanlık yönetimi yapabilir.")
    {
        var s = await GetSubjectAsync(user);
        if (s == null || !AccessRules.IsDean(s.Value.Role)) throw ApiException.Forbidden(message);
        return s.Value;
    }

    /// <summary>Dersin bölümü, fakültesi ve kullanıcının dersteki rolü.</summary>
    public async Task<CourseScope?> GetScopeAsync(int courseId, int userId)
    {
        var c = await _db.Courses.AsNoTracking().Where(x => x.Id == courseId).Select(x => new { x.DepartmentId }).FirstOrDefaultAsync();
        if (c == null) return null;
        int? facultyId = null;
        if (c.DepartmentId != null)
            facultyId = await _db.Departments.Where(d => d.Id == c.DepartmentId).Select(d => (int?)d.FacultyId).FirstOrDefaultAsync();
        // Bölümü olmayan eski dersler: dersi verenlerin fakültesi
        facultyId ??= await _db.CourseInstructors.Where(ci => ci.CourseId == courseId && ci.User.FacultyId != null)
            .Select(ci => ci.User.FacultyId).FirstOrDefaultAsync();
        var role = await _db.CourseInstructors.Where(ci => ci.CourseId == courseId && ci.UserId == userId)
            .Select(ci => (CourseRole?)ci.Role).FirstOrDefaultAsync();
        return new CourseScope(c.DepartmentId, facultyId, role);
    }

    private async Task<(Subject? s, CourseScope? c)> LoadAsync(ClaimsPrincipal user, int courseId)
    {
        var s = await GetSubjectAsync(user);
        if (s == null) return (null, null);
        return (s, await GetScopeAsync(courseId, s.Value.UserId));
    }

    /// <summary>Kullanıcı ve dersteki kapsamı (rapor akışı kuralları için).</summary>
    public Task<(Subject? s, CourseScope? c)> GetContextAsync(ClaimsPrincipal user, int courseId) => LoadAsync(user, courseId);

    /// <summary>Yazma yetkisi: sorumlu ya da asistan.</summary>
    public async Task<bool> CanAccessAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s != null && c != null && AccessRules.CanWrite(s.Value, c.Value);
    }

    /// <summary>Okuma yetkisi (ders detayı, rapor, dönem, Excel).</summary>
    public async Task<bool> CanViewAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s != null && c != null && AccessRules.CanView(s.Value, c.Value);
    }

    /// <summary>
    /// [RAPOR] Dersi yalnızca görüntüleyen mi (başkan/dekan)? Böyle bakışta Taslak sınavlar toplu rapor verisine katılmaz.
    /// Okuma yetkisi yoksa false.
    /// </summary>
    public async Task<bool> IsReviewerViewAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s != null && c != null && AccessRules.CanView(s.Value, c.Value) && !AccessRules.CanWrite(s.Value, c.Value);
    }

    /// <summary>[RAPOR] Raporu kimin gördüğü (rol bazlı kırpma). Erişimi olmayan için de başkan sayılır; erişim denetimi ayrıca yapılır.</summary>
    public async Task<ReportViewer> ViewerAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s == null || c == null ? ReportViewer.DepartmentHead : ReportAccess.ViewerOf(s.Value, c.Value);
    }

    public async Task<bool> IsResponsibleAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s != null && c != null && AccessRules.IsResponsible(s.Value, c.Value);
    }

    /// <summary>Sorumlu değilse 403; sorumluysa dersi döner (ders düzenleme/silme, asistan atama).</summary>
    public async Task<Course> EnsureResponsibleAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId) ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!await IsResponsibleAsync(user, courseId))
            throw ApiException.Forbidden("Bu işlemi yalnızca dersin sorumlu öğretim elemanı yapabilir. Asistanlar ders bilgilerini değiştiremez, asistan atayamaz.");
        return course;
    }

    private const string WriteDenied = "Sınav ve not işlemlerini yalnızca dersin sorumlu ya da asistan yapabilir.";

    /// <summary>Yazma yetkisiyle dersi getirir (sınav girişi, ders düzenleme dışı işlemler).</summary>
    public async Task<Course> GetCourseAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId)
                     ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!await CanAccessAsync(user, courseId))
            throw ApiException.Forbidden(await CanViewAsync(user, courseId)
                ? "Bu derste yalnızca görüntüleme yetkiniz var. " + WriteDenied
                : "Bu derse erişim yetkiniz yok. Sadece sorumlu ya da asistan olduğunuz derslere erişebilirsiniz.");
        return course;
    }

    /// <summary>Okuma yetkisiyle dersi getirir (ders detayı, dönem raporu).</summary>
    public async Task<Course> GetCourseForViewAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId)
                     ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!await CanViewAsync(user, courseId))
            throw ApiException.Forbidden("Bu derse erişim yetkiniz yok. Sadece kendi derslerinizi (Bölüm Başkanı için bölümünüzün derslerini) görebilirsiniz.");
        return course;
    }

    public const string CoursePageDenied = "Bölüm başkanı başka öğretim elemanlarının ders sayfasını açamaz. Gönderilen sınav ve dönem raporlarına Bölüm Yönetimi > Raporlar sayfasından ulaşabilirsiniz.";

    /// <summary>[ROLLER] Ders sayfası verisi: dersi verenler ve dekanlık (bölüm başkanı kendi dersi değilse 403).</summary>
    public async Task<Course> GetCourseForPageAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await GetCourseForViewAsync(user, courseId);
        var (s, c) = await LoadAsync(user, courseId);
        if (!AccessRules.CanOpenCoursePage(s!.Value, c!.Value)) throw ApiException.Forbidden(CoursePageDenied);
        return course;
    }

    public async Task<bool> CanOpenCoursePageAsync(ClaimsPrincipal user, int courseId)
    {
        var (s, c) = await LoadAsync(user, courseId);
        return s != null && c != null && AccessRules.CanOpenCoursePage(s.Value, c.Value);
    }

    private async Task<Exam> LoadExamAsync(int examId, Func<IQueryable<Exam>, IQueryable<Exam>>? include)
    {
        IQueryable<Exam> q = _db.Exams.Include(e => e.Course);
        if (include != null) q = include(q);
        return await q.FirstOrDefaultAsync(e => e.Id == examId) ?? throw ApiException.NotFound("Sınav bulunamadı.");
    }

    /// <summary>Sınavı yükler ve kullanıcının o sınavın dersine yazma erişimini doğrular.</summary>
    public async Task<Exam> GetExamAsync(ClaimsPrincipal user, int examId, Func<IQueryable<Exam>, IQueryable<Exam>>? include = null)
    {
        var exam = await LoadExamAsync(examId, include);
        if (!await CanAccessAsync(user, exam.CourseId))
            throw ApiException.Forbidden(await CanViewAsync(user, exam.CourseId)
                ? "Bu sınavı yalnızca görüntüleyebilirsiniz. " + WriteDenied
                : "Bu sınava erişim yetkiniz yok. Sadece sorumlu ya da asistan olduğunuz derslere erişebilirsiniz.");
        return exam;
    }

    /// <summary>Sınavı yükler ve okuma erişimini doğrular (rapor, Excel). Başkan/dekan için rapor gönderilmiş olmalıdır.</summary>
    public async Task<Exam> GetExamForViewAsync(ClaimsPrincipal user, int examId, Func<IQueryable<Exam>, IQueryable<Exam>>? include = null)
    {
        var exam = await LoadExamAsync(examId, include);
        var (s, c) = await LoadAsync(user, exam.CourseId);
        if (s == null || c == null || !AccessRules.CanView(s.Value, c.Value))
            throw ApiException.Forbidden("Bu sınava erişim yetkiniz yok. Sadece kendi derslerinizi (Bölüm Başkanı için bölümünüzün derslerini) görebilirsiniz.");
        // [RAPOR] Başkan/dekan taslak raporu göremez; öğretim elemanı gönderince açılır.
        if (!ReportFlow.CanViewReport(s.Value, c.Value, exam.ReportStatus))
            throw new ApiException(403, ReportFlow.NotSubmittedMessage) { Code = ReportFlow.NotSubmittedCode };
        return exam;
    }
}
