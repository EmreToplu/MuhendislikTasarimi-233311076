using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Data;

/// <summary>
/// [ROLLER] Tek seferlik veri taşımaları (SchemaUpgrade.OneTimeFixes ile aynı "__SchemaMarkers" tablosunu kullanır):
///  1) Teknoloji Fakültesi + mevcut Course.Department metinlerinden bölümler; Course.DepartmentId ve kullanıcıların fakülte/bölümü.
///  2) Mevcut derslerin yıl/dönemlerinden AcademicTerm kayıtları (Açık).
/// </summary>
public static class RolesMigration
{
    public const string DefaultFacultyName = "Teknoloji Fakültesi";

    public static async Task RunAsync(AppDbContext db, ILogger logger)
    {
        await Once(db, logger, "2026-11-roller-organization", Organization);
        await Once(db, logger, "2026-11-roller-terms", Terms);
    }

    private static async Task Once(AppDbContext db, ILogger logger, string name, Func<AppDbContext, Task<int>> fix)
    {
        var done = await db.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM "__SchemaMarkers" WHERE "Name" = {0}""", name).SingleAsync();
        if (done > 0) return;
        var n = await fix(db);
        await db.Database.ExecuteSqlRawAsync("""INSERT INTO "__SchemaMarkers" ("Name") VALUES ({0})""", name);
        logger.LogInformation("Tek seferlik düzeltme uygulandı: {Name} ({Count} kayıt)", name, n);
    }

    public static async Task<Faculty> EnsureFacultyAsync(AppDbContext db)
    {
        var f = await db.Faculties.OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (f != null) return f;
        f = new Faculty { Name = DefaultFacultyName, Code = "TEK" };
        db.Faculties.Add(f);
        await db.SaveChangesAsync();
        return f;
    }

    private static async Task<int> Organization(AppDbContext db)
    {
        var faculty = await EnsureFacultyAsync(db);
        var changed = 0;

        // Bölümler: mevcut ders metinlerinden (boşluk/büyük-küçük harf duyarsız tekilleştirilir)
        var departments = await db.Departments.Where(d => d.FacultyId == faculty.Id).ToListAsync();
        var courses = await db.Courses.Where(c => c.Department != "" && c.DepartmentId == null).ToListAsync();
        foreach (var group in courses.GroupBy(c => OrgRules.NameKey(c.Department)).Where(g => g.Key.Length > 0))
        {
            var dept = departments.FirstOrDefault(d => OrgRules.NameKey(d.Name) == group.Key);
            if (dept == null)
            {
                var name = string.Join(' ', group.First().Department.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                dept = new Department { FacultyId = faculty.Id, Name = name, Code = OrgRules.MakeCode(name, departments.Select(d => d.Code)) };
                db.Departments.Add(dept);
                await db.SaveChangesAsync();
                departments.Add(dept);
            }
            foreach (var c in group) { c.DepartmentId = dept.Id; c.Department = dept.Name; changed++; }
        }
        await db.SaveChangesAsync();

        // Kullanıcılar: fakülte; öğretim elemanlarının bölümü = derslerinin en sık bölümü
        foreach (var u in await db.Users.Where(u => u.FacultyId == null).ToListAsync()) { u.FacultyId = faculty.Id; changed++; }
        await db.SaveChangesAsync();

        var userDepts = await db.CourseInstructors.Where(ci => ci.Course.DepartmentId != null && ci.User.DepartmentId == null && ci.User.Role != UserRole.Admin)
            .Select(ci => new { ci.UserId, DeptId = ci.Course.DepartmentId!.Value }).ToListAsync();
        foreach (var g in userDepts.GroupBy(x => x.UserId))
        {
            var best = g.GroupBy(x => x.DeptId).OrderByDescending(x => x.Count()).First().Key;
            var user = await db.Users.FindAsync(g.Key);
            if (user != null) { user.DepartmentId = best; changed++; }
        }
        await db.SaveChangesAsync();
        return changed;
    }

    private static async Task<int> Terms(AppDbContext db)
    {
        var pairs = await db.Courses.Select(c => new { c.AcademicYear, c.Semester }).Distinct().ToListAsync();
        var have = (await db.AcademicTerms.Select(t => new { t.Year, t.Semester }).ToListAsync()).Select(t => (t.Year, t.Semester)).ToHashSet();
        var n = 0;
        foreach (var p in pairs.Where(p => !string.IsNullOrWhiteSpace(p.AcademicYear) && !have.Contains((p.AcademicYear, p.Semester))))
        {
            db.AcademicTerms.Add(new AcademicTerm { Year = p.AcademicYear, Semester = p.Semester, Status = TermStatus.Open, OpenedAt = DateTime.UtcNow });
            n++;
        }
        await db.SaveChangesAsync();
        return n;
    }
}
