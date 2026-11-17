using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

// [SINAV] Sürümlü merkezi kurallar (ağırlık, harf aralığı, bütünleme kuralı) ve ders değerlendirme planı.

/// <summary>Bir derse (yıl/dönem) uygulanacak sistem kuralları.</summary>
public record ResolvedRules(Dictionary<string, double> Weights, MakeupRule Makeup, List<GradeRange> Ranges,
    int? WeightsVersionId, int? MakeupVersionId, int? GradeScaleVersionId);

public static class RuleService
{
    /// <summary>Şu anki akademik yıl ve dönem (Eylül–Ocak Güz, Şubat–Haziran Bahar, Temmuz–Ağustos Yaz).</summary>
    public static (string Year, Semester Semester) CurrentPeriod()
    {
        var now = DateTime.Now;
        int start = now.Month >= 9 ? now.Year : now.Year - 1;
        var sem = now.Month is >= 9 or 1 ? Semester.Guz : now.Month <= 6 ? Semester.Bahar : Semester.Yaz;
        return ($"{start}-{start + 1}", sem);
    }

    public static async Task<List<RuleVersionInfo>> AllVersionsAsync(AppDbContext db)
        => (await db.RuleVersions.AsNoTracking().ToListAsync())
            .Select(v => new RuleVersionInfo(v.Id, v.Kind, v.JsonValue, v.EffectiveYear, v.EffectiveSemester, v.EffectiveFrom, v.CreatedAt)).ToList();

    /// <summary>Bir yıl/dönem için yürürlükteki kurallar; sürüm yoksa güncel sistem ayarlarına (eski davranış) düşer.</summary>
    public static async Task<ResolvedRules> ResolveAsync(AppDbContext db, string academicYear, Semester sem, List<RuleVersionInfo>? versions = null)
    {
        versions ??= await AllVersionsAsync(db);
        var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();

        var w = RuleVersioning.Resolve(versions, RuleVersioning.KindWeights, academicYear, sem);
        var weights = w != null ? EvaluationPlans.ParseWeights(w.JsonValue) : new();
        if (weights.Count == 0)
            weights = settings != null
                ? new Dictionary<string, double> { ["Vize"] = settings.MidtermWeight, ["Final"] = settings.FinalWeight }
                : new Dictionary<string, double>(EvaluationPlans.DefaultWeights);

        var m = RuleVersioning.Resolve(versions, RuleVersioning.KindMakeup, academicYear, sem);
        var makeup = RuleVersioning.ParseMakeup(m?.JsonValue) ?? settings?.MakeupRule ?? MakeupRule.MakeupReplacesFinal;

        var g = RuleVersioning.Resolve(versions, RuleVersioning.KindGradeScale, academicYear, sem);
        var ranges = RuleVersioning.ParseRanges(g?.JsonValue);
        if (ranges.Count == 0)
        {
            var scheme = await db.GradingSchemes.AsNoTracking().Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive)
                         ?? await db.GradingSchemes.AsNoTracking().Include(s => s.Ranges).FirstAsync();
            ranges = scheme.Ranges.OrderByDescending(r => r.Min).ToList();
        }
        return new ResolvedRules(weights, makeup, ranges, w?.Id, m?.Id, g?.Id);
    }

    /// <summary>Yönetim panelinden kaydedilen kuralı yeni sürüm olarak ekler (eski sürümler silinmez). Aynı değer zaten yürürlükteyse eklemez.</summary>
    public static async Task<bool> AddVersionAsync(AppDbContext db, string kind, string json, string? year, Semester? semester, string createdBy)
    {
        var (cy, cs) = CurrentPeriod();
        var y = string.IsNullOrWhiteSpace(year) ? cy : Controllers.CoursesController.NormalizeYear(year);
        var s = semester ?? cs;

        var versions = await AllVersionsAsync(db);
        var current = RuleVersioning.Resolve(versions, kind, y, s);
        if (current != null && current.JsonValue == json
            && RuleVersioning.PeriodOrder(current.EffectiveYear, current.EffectiveSemester) == RuleVersioning.PeriodOrder(y, s))
            return false;

        db.RuleVersions.Add(new RuleVersion
        {
            Kind = kind, JsonValue = json, EffectiveYear = y, EffectiveSemester = s,
            EffectiveFrom = DateTime.UtcNow.Date, CreatedBy = createdBy, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Yeni kurulumda (OneTimeFixes tabloyu henüz boş görmüşken) ilk sürümleri güncel ayarlardan oluşturur.</summary>
    public static async Task EnsureInitialAsync(AppDbContext db)
    {
        var existing = await db.RuleVersions.Select(v => v.Kind).Distinct().ToListAsync();
        DateTime from = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        void Add(string kind, string json) => db.RuleVersions.Add(new RuleVersion
        {
            Kind = kind, JsonValue = json, EffectiveYear = "2000-2001", EffectiveSemester = Semester.Guz,
            EffectiveFrom = from, CreatedBy = "Sistem (ilk sürüm)", CreatedAt = DateTime.UtcNow,
        });

        var settings = await db.SystemSettings.FirstOrDefaultAsync();
        if (settings != null && !existing.Contains(RuleVersioning.KindWeights))
            Add(RuleVersioning.KindWeights, EvaluationPlans.SerializeWeights(new Dictionary<string, double> { ["Vize"] = settings.MidtermWeight, ["Final"] = settings.FinalWeight }));
        if (settings != null && !existing.Contains(RuleVersioning.KindMakeup))
            Add(RuleVersioning.KindMakeup, RuleVersioning.SerializeMakeup(settings.MakeupRule));
        if (!existing.Contains(RuleVersioning.KindGradeScale))
        {
            var scheme = await db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive);
            if (scheme != null) Add(RuleVersioning.KindGradeScale, RuleVersioning.SerializeRanges(scheme.Ranges));
        }
        await db.SaveChangesAsync();
    }

    public static async Task<string> UserLabelAsync(AppDbContext db, int userId)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        return u?.DisplayName ?? $"Kullanıcı {userId}";
    }
}
