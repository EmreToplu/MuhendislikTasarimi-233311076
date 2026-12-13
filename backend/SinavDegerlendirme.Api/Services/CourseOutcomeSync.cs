using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Dersin öğrenme çıktıları için tek kaynak: ders koduna bağlı <see cref="LearningOutcome"/> kayıtları (sınav eşleştirmeleri
/// ve raporlar bunlara bağlıdır) ile bölümün Bologna kataloğundaki ders çıktıları (<see cref="DepartmentCatalogOutcome"/>)
/// birbirine eşitlenir:
///  - Ders çıktıları hiç yoksa ilk okumada katalogdan alınır (öğretim elemanı "Bologna'dan getir"e basmak zorunda kalmaz).
///  - Öğretim elemanı ders sayfasında çıktı ekler/düzenler/silerse katalogdaki ders güncellenir ("Düzenlendi" olur,
///    Bologna'dan yeniden aktarımda korunur).
///  - Bölüm başkanı katalogda düzenlerse ya da Bologna'dan aktarım yapılırsa, çıktıları açılmış derslerin kayıtları güncellenir.
/// Açıklaması değişen ya da kaldırılan çıktı tamamlanmış bir sınavda kullanıldıysa eski kayıt silinmez, pasifleşir
/// (eski raporlar bozulmaz); yeni sürüm eklenir.
/// </summary>
public static class CourseOutcomeSync
{
    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static Task<bool> UsedInCompletedExamAsync(AppDbContext db, int outcomeId) =>
        db.QuestionOutcomes.AnyAsync(q => q.LearningOutcomeId == outcomeId && db.Exams.Any(e => e.Id == q.ExamId && e.CompletedStep >= 5));

    /// <summary>Ders kodunda etkin çıktı yoksa katalogdakileri ekler. Kaydeder. Dönüş: eklenen sayısı.</summary>
    public static async Task<int> EnsureFromCatalogAsync(AppDbContext db, Course course)
    {
        if (await db.LearningOutcomes.AnyAsync(o => o.CourseCode == course.Code && o.IsActive)) return 0;
        var catalog = await BolognaCatalogService.OutcomesForCourseAsync(db, course.DepartmentId, course.Code);
        if (catalog.Count == 0) return 0;
        var existing = await db.LearningOutcomes.Where(o => o.CourseCode == course.Code).ToListAsync();
        foreach (var (code, desc) in catalog)
            db.LearningOutcomes.Add(new LearningOutcome
            {
                CourseCode = course.Code, Code = code, Description = desc, ValidFrom = DateTime.UtcNow, IsActive = true,
                Version = existing.Where(e => Same(e.Code, code)).Select(e => e.Version).DefaultIfEmpty(0).Max() + 1,
            });
        await db.SaveChangesAsync();
        return catalog.Count;
    }

    /// <summary>
    /// Dersin etkin çıktılarını bölüm kataloğundaki aynı kodlu derse yazar (katkı değerleri koda göre korunur) ve dersi
    /// "Düzenlendi" işaretler. Katalogda ders yoksa bir şey yapmaz. Kaydeder.
    /// </summary>
    public static async Task WriteBackToCatalogAsync(AppDbContext db, Course course)
    {
        if (course.DepartmentId == null) return;
        var code = course.Code.Trim().ToUpperInvariant();
        var cc = await db.DepartmentCatalogCourses.Include(c => c.Outcomes)
            .FirstOrDefaultAsync(c => c.DepartmentId == course.DepartmentId && c.Code.ToUpper() == code);
        if (cc == null) return;
        var active = await db.LearningOutcomes.Where(o => o.CourseCode == course.Code && o.IsActive).OrderBy(o => o.Code).ToListAsync();
        var contrib = cc.Outcomes.GroupBy(o => o.Code.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Contribution, StringComparer.OrdinalIgnoreCase);
        var pcs = cc.Outcomes.GroupBy(o => o.Code.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().ProgramOutcomes, StringComparer.OrdinalIgnoreCase);
        db.DepartmentCatalogOutcomes.RemoveRange(cc.Outcomes);
        cc.Outcomes = active.Select((o, i) => new DepartmentCatalogOutcome
        {
            Code = o.Code, Description = o.Description, Contribution = contrib.GetValueOrDefault(o.Code.Trim()) ?? "", SortOrder = i,
            ProgramOutcomes = pcs.GetValueOrDefault(o.Code.Trim()),
        }).ToList();
        cc.IsEdited = true;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Katalogdaki çıktıları, bu kodlarda çıktısı açılmış derslere uygular (hiç çıktısı olmayan kod atlanır; ilk okumada
    /// <see cref="EnsureFromCatalogAsync"/> ile gelir). Kaydeder. Dönüş: değişen ders kodu sayısı.
    /// </summary>
    public static async Task<int> ApplyCatalogAsync(AppDbContext db, int departmentId, IEnumerable<string>? onlyCodes = null)
    {
        var q = db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).Where(c => c.DepartmentId == departmentId);
        var catalog = await q.ToListAsync();
        if (onlyCodes != null)
        {
            var set = onlyCodes.Select(c => c.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            catalog = catalog.Where(c => set.Contains(c.Code.Trim())).ToList();
        }
        // Yalnızca bu bölümde açılmış dersler (aynı kod başka bölümde de olabilir; onların kaydı bu bölümün kataloğuyla değişmez)
        var deptCodes = (await db.Courses.Where(c => c.DepartmentId == departmentId).Select(c => c.Code).Distinct().ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int changedCodes = 0;
        foreach (var cc in catalog.Where(c => deptCodes.Contains(c.Code.Trim())))
        {
            var courseCode = deptCodes.First(x => Same(x, cc.Code));
            var all = await db.LearningOutcomes.Where(o => o.CourseCode == courseCode).ToListAsync();
            var active = all.Where(o => o.IsActive).ToList();
            if (active.Count == 0) continue;
            bool changed = false;
            var wanted = cc.Outcomes.OrderBy(o => o.SortOrder).ToList();
            foreach (var w in wanted)
            {
                var cur = active.FirstOrDefault(o => Same(o.Code, w.Code));
                if (cur == null)
                {
                    db.LearningOutcomes.Add(new LearningOutcome
                    {
                        CourseCode = courseCode, Code = w.Code.Trim(), Description = w.Description.Trim(), ValidFrom = DateTime.UtcNow, IsActive = true,
                        Version = all.Where(e => Same(e.Code, w.Code)).Select(e => e.Version).DefaultIfEmpty(0).Max() + 1,
                    });
                    changed = true;
                    continue;
                }
                if (Same(cur.Description, w.Description)) continue;
                var maxVersion = all.Where(e => Same(e.Code, w.Code)).Max(e => e.Version);
                var (next, created) = BolognaDiff.EditOutcome(cur, w.Code, w.Description, await UsedInCompletedExamAsync(db, cur.Id), maxVersion, DateTime.UtcNow);
                if (created)
                {
                    db.LearningOutcomes.Add(next);
                    await db.SaveChangesAsync();
                    // Yarım kalan sınavların bağlantıları yeni sürüme taşınır; tamamlanmış sınavlar eski sürümde kalır
                    await db.QuestionOutcomes.Where(x => x.LearningOutcomeId == cur.Id && db.Exams.Any(e => e.Id == x.ExamId && e.CompletedStep < 5))
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.LearningOutcomeId, next.Id));
                }
                changed = true;
            }
            foreach (var gone in active.Where(o => !wanted.Any(w => Same(w.Code, o.Code))))
            {
                if (await UsedInCompletedExamAsync(db, gone.Id)) gone.IsActive = false;
                else db.LearningOutcomes.Remove(gone);
                changed = true;
            }
            if (changed) { await db.SaveChangesAsync(); changedCodes++; }
        }
        return changedCodes;
    }
}
