using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YONETIM] Optik form düzenleri fakülte bazındadır: her fakültenin kendi düzenleri ve bir aktif düzeni vardır.
/// Dekan yalnızca kendi fakültesinin düzenlerini, sistem yöneticisi bütün fakültelerinkini düzenler.
/// Sınav girişinde dersin fakültesinin aktif düzeni kullanılır.
/// </summary>
public class OpticalLayoutService
{
    private readonly AppDbContext _db;
    public OpticalLayoutService(AppDbContext db) => _db = db;

    public Task<List<OpticalLayout>> ListAsync(int? facultyId) =>
        _db.OpticalLayouts.Where(l => facultyId == null || l.FacultyId == facultyId).OrderBy(l => l.FacultyId).ThenBy(l => l.Id).ToListAsync();

    public async Task<OpticalLayout> GetAsync(int id, int? facultyId)
    {
        var l = await _db.OpticalLayouts.FindAsync(id);
        if (l == null || (facultyId != null && l.FacultyId != facultyId)) throw ApiException.NotFound("Ayar bulunamadı.");
        return l;
    }

    public async Task<OpticalLayout> CreateAsync(int facultyId, OpticalLayout req)
    {
        if (!await _db.Faculties.AnyAsync(f => f.Id == facultyId)) throw ApiException.NotFound("Fakülte bulunamadı.");
        Validate(req);
        var l = new OpticalLayout { FacultyId = facultyId };
        Copy(req, l);
        l.IsActive = !await _db.OpticalLayouts.AnyAsync(x => x.FacultyId == facultyId);
        _db.OpticalLayouts.Add(l);
        await _db.SaveChangesAsync();
        return l;
    }

    public async Task<OpticalLayout> UpdateAsync(int id, OpticalLayout req, int? facultyId)
    {
        Validate(req);
        var l = await GetAsync(id, facultyId);
        Copy(req, l);
        await _db.SaveChangesAsync();
        return l;
    }

    public async Task ActivateAsync(int id, int? facultyId)
    {
        var target = await GetAsync(id, facultyId);
        var same = await _db.OpticalLayouts.Where(l => l.FacultyId == target.FacultyId).ToListAsync();
        foreach (var l in same) l.IsActive = l.Id == id;
        await _db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int id, int? facultyId)
    {
        var l = await GetAsync(id, facultyId);
        if (l.IsActive) throw ApiException.BadRequest("Aktif ayar silinemez.");
        _db.OpticalLayouts.Remove(l);
        await _db.SaveChangesAsync();
    }

    /// <summary>Dersin fakültesinin aktif düzeni; fakülte bilinmiyorsa ya da düzeni yoksa ilk fakültenin aktif düzeni.</summary>
    public async Task<OpticalLayout?> ActiveForCourseAsync(int courseId)
    {
        var facultyId = await _db.Courses.AsNoTracking().Where(c => c.Id == courseId)
            .Select(c => c.DepartmentId == null ? (int?)null : _db.Departments.Where(d => d.Id == c.DepartmentId).Select(d => (int?)d.FacultyId).FirstOrDefault())
            .FirstOrDefaultAsync();
        if (facultyId != null)
        {
            var own = await _db.OpticalLayouts.FirstOrDefaultAsync(l => l.IsActive && l.FacultyId == facultyId);
            if (own != null) return own;
        }
        return await _db.OpticalLayouts.Where(l => l.IsActive).OrderBy(l => l.FacultyId).ThenBy(l => l.Id).FirstOrDefaultAsync();
    }

    public static void Validate(OpticalLayout l)
    {
        if (string.IsNullOrWhiteSpace(l.Name)) throw ApiException.BadRequest("Ayar adı zorunludur.");
        var ranges = new (string name, int s, int e)[]
        {
            ("Öğrenci No", l.StudentNoStart, l.StudentNoEnd),
            ("Sınav Türü", l.ExamTypePos, l.ExamTypePos),
            ("Ad Soyad", l.NameStart, l.NameEnd),
            ("Kitapçık", l.BookletPos, l.BookletPos),
        };
        foreach (var (name, s, e) in ranges)
            if (s < 1 || e < s) throw ApiException.BadRequest($"{name} alanının başlangıç/bitiş sütunu geçersiz.");
        if (l.AnswersStart < 1) throw ApiException.BadRequest("Cevaplar başlangıç sütunu geçersiz.");
        for (int i = 0; i < ranges.Length; i++)
            for (int j = i + 1; j < ranges.Length; j++)
                if (ranges[i].s <= ranges[j].e && ranges[j].s <= ranges[i].e)
                    throw ApiException.BadRequest($"{ranges[i].name} ve {ranges[j].name} alanları çakışıyor.");
        if (ranges.Any(r => r.e >= l.AnswersStart))
            throw ApiException.BadRequest("Cevaplar, diğer tüm alanlardan sonra başlamalıdır.");
    }

    public static void Copy(OpticalLayout from, OpticalLayout to)
    {
        to.Name = from.Name.Trim();
        to.StudentNoStart = from.StudentNoStart; to.StudentNoEnd = from.StudentNoEnd;
        to.ExamTypePos = from.ExamTypePos;
        to.NameStart = from.NameStart; to.NameEnd = from.NameEnd;
        to.BookletPos = from.BookletPos;
        to.AnswersStart = from.AnswersStart;
        to.AnswerKeyMarker = (from.AnswerKeyMarker ?? "").Trim().ToUpperInvariant();
        to.MidtermCode = (from.MidtermCode ?? "").Trim().ToUpperInvariant();
        to.FinalCode = (from.FinalCode ?? "").Trim().ToUpperInvariant();
        to.MakeupCode = (from.MakeupCode ?? "").Trim().ToUpperInvariant();
        var sample = from.SampleLine?.TrimEnd('\r', '\n');
        to.SampleLine = string.IsNullOrWhiteSpace(sample) ? null : sample.Length > 2000 ? sample[..2000] : sample;
    }

    /// <summary>Düzeni olmayan her fakülteye varsayılan (ya da ilk fakültenin aktif) düzeninin kopyasını ekler.</summary>
    public static async Task EnsurePerFacultyAsync(AppDbContext db)
    {
        var faculties = await db.Faculties.Select(f => f.Id).ToListAsync();
        if (faculties.Count == 0) return;
        await db.Database.ExecuteSqlRawAsync("""UPDATE "OpticalLayouts" SET "FacultyId" = {0} WHERE "FacultyId" IS NULL""", faculties.Min());
        var withLayout = (await db.OpticalLayouts.Select(l => l.FacultyId).Distinct().ToListAsync()).ToHashSet();
        var template = await db.OpticalLayouts.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.FacultyId).FirstOrDefaultAsync();
        foreach (var fid in faculties.Where(f => !withLayout.Contains(f)))
        {
            var l = new OpticalLayout { FacultyId = fid, IsActive = true };
            if (template != null) Copy(template, l); else l.Name = "Selçuk Standart Optik Form";
            l.IsActive = true;
            db.OpticalLayouts.Add(l);
        }
        await db.SaveChangesAsync();
    }
}
