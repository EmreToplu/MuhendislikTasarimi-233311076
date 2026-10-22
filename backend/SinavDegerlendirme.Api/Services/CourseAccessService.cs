using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Ders erişim kuralı — sınav ve notla ilgili her işlemde aynı şekilde uygulanır:
///  - Öğretim Üyesi ve Admin + Öğretim Üyesi: yalnızca eğitmen olarak tanımlı olduğu derslere erişir
///    (Admin + Öğretim Üyesi'nin tüm derslere erişimi 22.10.2026'da kaldırıldı).
///  - Admin: ders işlemi yapmaz (yalnızca yönetim paneli).
/// </summary>
public class CourseAccessService
{
    private readonly AppDbContext _db;
    public CourseAccessService(AppDbContext db) => _db = db;

    public async Task<bool> CanAccessAsync(ClaimsPrincipal user, int courseId)
    {
        return user.Role() switch
        {
            UserRole.AdminInstructor or UserRole.Instructor =>
                await _db.CourseInstructors.AnyAsync(ci => ci.CourseId == courseId && ci.UserId == user.UserId()),
            _ => false
        };
    }

    public async Task<Course> GetCourseAsync(ClaimsPrincipal user, int courseId)
    {
        var course = await _db.Courses.FirstOrDefaultAsync(c => c.Id == courseId)
                     ?? throw ApiException.NotFound("Ders bulunamadı.");
        if (!await CanAccessAsync(user, courseId))
            throw ApiException.Forbidden("Bu derse erişim yetkiniz yok. Sadece eğitmeni olduğunuz derslere erişebilirsiniz.");
        return course;
    }

    /// <summary>Sınavı yükler ve kullanıcının o sınavın dersine erişimini doğrular.</summary>
    public async Task<Exam> GetExamAsync(ClaimsPrincipal user, int examId, Func<IQueryable<Exam>, IQueryable<Exam>>? include = null)
    {
        IQueryable<Exam> q = _db.Exams.Include(e => e.Course);
        if (include != null) q = include(q);
        var exam = await q.FirstOrDefaultAsync(e => e.Id == examId)
                   ?? throw ApiException.NotFound("Sınav bulunamadı.");
        if (!await CanAccessAsync(user, exam.CourseId))
            throw ApiException.Forbidden("Bu sınava erişim yetkiniz yok. Sadece eğitmeni olduğunuz derslere erişebilirsiniz.");
        return exam;
    }
}
