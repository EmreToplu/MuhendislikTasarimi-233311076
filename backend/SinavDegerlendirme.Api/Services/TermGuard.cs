using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [ROLLER] Akademik dönem kilidi. Kapalı ya da arşivli dönemdeki derslerde sınav oluşturma / not değiştirme
/// engellenir (409, kod TERM_CLOSED). Sınav yazma uçları <see cref="EnsureWritableAsync"/> çağırmalıdır.
/// Dönem kaydı hiç yoksa (eski veri) yazmaya izin verilir; OneTimeFixes mevcut dönemleri Açık olarak oluşturur.
/// </summary>
public class TermGuard
{
    public const string ClosedCode = "TERM_CLOSED";

    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor? _http;
    public TermGuard(AppDbContext db, IHttpContextAccessor? http = null) { _db = db; _http = http; }

    /// <summary>Dersin dönemi (yıl, yarıyıl, bölüm) kapalı ya da arşivliyse 409. Kaydı olmayan dönem açıktır.</summary>
    public async Task EnsureWritableAsync(int courseId)
    {
        var course = await _db.Courses.AsNoTracking().Where(c => c.Id == courseId)
            .Select(c => new { c.AcademicYear, c.Semester, c.DepartmentId }).FirstOrDefaultAsync()
            ?? throw ApiException.NotFound("Ders bulunamadı.");
        var term = await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t =>
            t.Year == course.AcademicYear && t.Semester == course.Semester && t.DepartmentId == course.DepartmentId);
        if (term == null || AccessRules.IsTermWritable(term.Status)) return;
        throw new ApiException(409, MessageFor(term.Status, await CurrentRoleAsync())) { Code = ClosedCode };
    }

    /// <summary>
    /// [ROLLER] Kapalı dönem iletisi (tek yer). Dönemleri yalnızca Dekanlık açar/kapatır/arşivler (Dekanlık &gt; Dönemler):
    /// öğretim elemanı/yardımcı dersin bölüm başkanından, bölüm başkanı Dekanlıktan açtırmalıdır. Arşivden geri dönüş yoktur.
    /// </summary>
    public static string MessageFor(TermStatus status, UserRole? role)
    {
        if (status == TermStatus.Archived)
            return "Bu dersin dönemi arşivlenmiştir; değişiklik yapılamaz, yalnızca görüntülenebilir.";
        return role switch
        {
            UserRole.Dean => "Bu dönem kapalı. Değişiklik için önce dönemi açın.",
            UserRole.DepartmentHead => "Bu dönem kapalı. Değişiklik için dekanlıktan dönemin açılmasını isteyin.",
            _ => "Bu dersin dönemi kapalı. Değişiklik yapabilmek için dersin bölüm başkanından dönemi açtırmasını isteyin.",
        };
    }

    /// <summary>Oturumdaki kullanıcının veritabanındaki rolü (oturum yoksa null).</summary>
    private async Task<UserRole?> CurrentRoleAsync()
    {
        var principal = _http?.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true) return null;
        int id;
        try { id = principal.UserId(); } catch { return null; }
        return await _db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => (UserRole?)u.Role).FirstOrDefaultAsync();
    }

    /// <summary>Dersin dönemi kapalı/arşivli mi (okuma; arayüz bilgi kutusu için).</summary>
    public async Task<bool> IsClosedAsync(Course course)
    {
        var term = await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t =>
            t.Year == course.AcademicYear && t.Semester == course.Semester && t.DepartmentId == course.DepartmentId);
        return term != null && !AccessRules.IsTermWritable(term.Status);
    }

    /// <summary>Yeni ders yalnızca bölümünde açık döneme eklenebilir (kayıt yoksa dönem açıktır).</summary>
    public async Task EnsureOpenForNewCourseAsync(string year, Semester semester, int? departmentId)
    {
        var term = await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t =>
            t.Year == year && t.Semester == semester && t.DepartmentId == departmentId);
        if (term != null && !AccessRules.IsTermWritable(term.Status)) throw Closed(term);
    }

    private static ApiException Closed(AcademicTerm t) => new(409,
        t.Status == TermStatus.Archived
            ? $"{t.Year} {Label(t.Semester)} dönemi arşivlenmiştir; yalnızca görüntülenebilir. Sınav oluşturulamaz ve notlar değiştirilemez."
            : $"{t.Year} {Label(t.Semester)} dönemi kapatılmıştır. Sınav oluşturulamaz ve notlar değiştirilemez; Dekanlık dönemi yeniden açabilir.")
    { Code = ClosedCode };

    public static string Label(Semester s) => s switch { Semester.Guz => "Güz", Semester.Bahar => "Bahar", _ => "Yaz" };
}
