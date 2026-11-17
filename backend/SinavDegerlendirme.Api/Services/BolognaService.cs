using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YZ] "Bologna'dan Dersleri Getir": kaynaktaki dersleri/çıktıları mevcut kayıtlarla karşılaştırır (yeni / değişen / kaldırılan,
/// alan bazında eski → yeni) ve kullanıcının seçtiği değişiklikleri uygular. Eski kayıtlar bozulmaz (bkz. <see cref="BolognaDiff"/>).
/// </summary>
public class BolognaService
{
    private readonly AppDbContext _db;
    private readonly IBolognaSource _source;

    private readonly AuditService? _audit;
    public BolognaService(AppDbContext db, IBolognaSource source, AuditService? audit = null)
    {
        _audit = audit;
        _db = db;
        _source = source;
    }

    private async Task<(BolognaData Src, BolognaDiffResult Diff, List<LearningOutcome> Outcomes)> BuildAsync(IReadOnlySet<string>? allowed = null)
    {
        var src = await _source.LoadAsync();
        var courses = await _db.Courses.AsNoTracking().ToListAsync();
        var existing = courses.GroupBy(c => c.Code.ToUpperInvariant())
            .Select(g => g.OrderByDescending(c => c.AcademicYear, StringComparer.Ordinal).First())
            .Select(c => new ExistingCourseInfo(c.Code, c.Name, c.AcademicYear, c.Credit, c.Ects, c.CurriculumSemester))
            .ToList();
        var outcomes = await _db.LearningOutcomes.ToListAsync();
        var used = (await _db.QuestionOutcomes
                .Where(q => _db.Exams.Any(e => e.Id == q.ExamId && e.CompletedStep >= 5))
                .Select(q => q.LearningOutcomeId).Distinct().ToListAsync()).ToHashSet();
        var diff = BolognaDiff.Compute(src.Courses, src.Outcomes, existing, outcomes, used);
        if (allowed != null)   // bölüm başkanı: yalnızca kendi bölümündeki ders kodları
            diff = new BolognaDiffResult(diff.Courses.Where(c => allowed.Contains(c.CourseCode.ToUpperInvariant())).ToList(),
                diff.Outcomes.Where(o => allowed.Contains(o.CourseCode.ToUpperInvariant())).ToList());
        return (src, diff, outcomes);
    }

    public async Task<BolognaCompareDto> CompareAsync(IReadOnlySet<string>? allowed = null)
    {
        var (src, diff, _) = await BuildAsync(allowed);
        return new BolognaCompareDto(src.SourceName, src.Courses.Count, src.Outcomes.Count, diff.Courses, diff.Outcomes);
    }

    public async Task<BolognaApplyResultDto> ApplyAsync(IReadOnlyCollection<string> keys, IReadOnlySet<string>? allowed = null)
    {
        var (src, diff, outcomes) = await BuildAsync(allowed);   // bayat seçimleri elemek için fark yeniden hesaplanır
        var wanted = keys.ToHashSet();
        var messages = new List<string>();
        var now = DateTime.UtcNow;

        int appliedCourses = 0;
        foreach (var item in diff.Courses.Where(c => wanted.Contains(c.Key) && c.Applicable))
        {
            var bc = src.Courses.First(c => c.CourseCode.Equals(item.CourseCode, StringComparison.OrdinalIgnoreCase));
            var rows = await _db.Courses.Where(c => c.Code == item.CourseCode).ToListAsync();
            var latest = rows.Max(c => c.AcademicYear);   // arşivdeki dönemler etkilenmez
            foreach (var c in rows.Where(c => c.AcademicYear == latest)) BolognaDiff.ApplyCourse(c, bc);
            appliedCourses++;
        }

        var selected = diff.Outcomes.Where(o => wanted.Contains(o.Key)).ToList();
        var added = BolognaDiff.ApplyOutcomes(outcomes, selected, now);
        _db.LearningOutcomes.AddRange(added);
        if (_audit != null)
            await _audit.LogAsync("BolognaApplied", "Bologna", null, null,
                new { Courses = diff.Courses.Where(c => wanted.Contains(c.Key)).Select(c => c.CourseCode), Outcomes = selected.Select(o => o.CourseCode + "/" + o.OutcomeCode) }, null);

        int appliedOutcomes = selected.Count;
        int skipped = wanted.Count - appliedCourses - appliedOutcomes;
        if (skipped > 0) messages.Add($"{skipped} seçim artık geçerli olmadığı (değişmiş ya da uygulanamaz) için atlandı.");
        await _db.SaveChangesAsync();
        return new BolognaApplyResultDto(appliedCourses, appliedOutcomes, Math.Max(0, skipped), messages);
    }
}
