using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>[ROLLER] Fakülte/bölüm yardımcıları: bölüm başkanı atama ve bölüm adı eşitleme.</summary>
public class OrganizationService
{
    private readonly AppDbContext _db;
    public OrganizationService(AppDbContext db) => _db = db;

    /// <summary>
    /// Kullanıcıyı bölümün başkanı yapar: rolü DepartmentHead olur, bölümü o bölüm olur. Önceki başkan (başka bölümde
    /// başkan değilse) öğretim elemanı rolüne döner. Kaydetmez.
    /// </summary>
    public async Task AssignHeadAsync(Department dept, User user)
    {
        if (dept.HeadUserId != null && dept.HeadUserId != user.Id)
        {
            var prev = await _db.Users.FirstOrDefaultAsync(u => u.Id == dept.HeadUserId);
            if (prev != null && prev.Role == UserRole.DepartmentHead
                && !await _db.Departments.AnyAsync(d => d.Id != dept.Id && d.HeadUserId == prev.Id))
                prev.Role = UserRole.Instructor;
        }
        foreach (var other in await _db.Departments.Where(d => d.HeadUserId == user.Id && d.Id != dept.Id).ToListAsync())
            other.HeadUserId = null;
        dept.HeadUserId = user.Id;
        user.Role = UserRole.DepartmentHead;
        user.DepartmentId = dept.Id;
        user.FacultyId = dept.FacultyId;
    }

    /// <summary>Kullanıcının başkanlığını kaldırır (bölümlerdeki HeadUserId boşaltılır). Rolü çağıran ayarlar. Kaydetmez.</summary>
    public async Task ClearHeadAsync(int userId)
    {
        foreach (var d in await _db.Departments.Where(d => d.HeadUserId == userId).ToListAsync())
            d.HeadUserId = null;
    }

    /// <summary>Bölüm adı değişince o bölümdeki derslerin metin alanı da güncellenir (geriye uyum).</summary>
    public async Task SyncCourseDepartmentNamesAsync(Department dept)
    {
        foreach (var c in await _db.Courses.Where(c => c.DepartmentId == dept.Id && c.Department != dept.Name).ToListAsync())
            c.Department = dept.Name;
    }
}
