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
    public const string NotOpenCode = "TERM_NOT_OPEN";

    private readonly AppDbContext _db;
    public TermGuard(AppDbContext db) => _db = db;

    public async Task EnsureWritableAsync(int courseId)
    {
        var course = await _db.Courses.AsNoTracking().Where(c => c.Id == courseId)
            .Select(c => new { c.AcademicYear, c.Semester }).FirstOrDefaultAsync()
            ?? throw ApiException.NotFound("Ders bulunamadı.");
        var term = await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t => t.Year == course.AcademicYear && t.Semester == course.Semester);
        if (term == null || AccessRules.IsTermWritable(term.Status)) return;
        throw Closed(term);
    }

    /// <summary>Yeni ders yalnızca açık döneme eklenebilir.</summary>
    public async Task EnsureOpenForNewCourseAsync(string year, Semester semester)
    {
        var term = await _db.AcademicTerms.AsNoTracking().FirstOrDefaultAsync(t => t.Year == year && t.Semester == semester);
        if (term == null)
            throw new ApiException(409, $"{year} {Label(semester)} dönemi açılmamış. Ders eklemek için Dekanlığın dönemi açması gerekir.") { Code = NotOpenCode };
        if (!AccessRules.IsTermWritable(term.Status)) throw Closed(term);
    }

    private static ApiException Closed(AcademicTerm t) => new(409,
        t.Status == TermStatus.Archived
            ? $"{t.Year} {Label(t.Semester)} dönemi arşivlenmiştir; yalnızca görüntülenebilir. Sınav oluşturulamaz ve notlar değiştirilemez."
            : $"{t.Year} {Label(t.Semester)} dönemi kapatılmıştır. Sınav oluşturulamaz ve notlar değiştirilemez; Dekanlık dönemi yeniden açabilir.")
    { Code = ClosedCode };

    public static string Label(Semester s) => s switch { Semester.Guz => "Güz", Semester.Bahar => "Bahar", _ => "Yaz" };
}
