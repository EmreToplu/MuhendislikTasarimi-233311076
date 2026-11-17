using System.Text.RegularExpressions;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bologna kaynağındaki ders bilgisi (Seed/bologna_dersler.csv; ileride web servisi).</summary>
public record BolognaCourse(string CourseCode, string Name, int Semester, double Credit, double Ects);

/// <summary>Bologna kaynağındaki bir öğrenme çıktısı.</summary>
public record BolognaOutcomeRow(string CourseCode, string Code, string Description);

/// <summary>Sistemdeki ders (aynı kodlu derslerin en son akademik yılındaki kayıtlardan biri).</summary>
public record ExistingCourseInfo(string Code, string Name, string AcademicYear, double? Credit, double? Ects, int? Semester);

public enum DiffKind { New = 0, Changed = 1, Removed = 2 }

/// <summary>Alan bazında eski → yeni.</summary>
public record BolognaFieldChange(string Field, string? Old, string? New);

/// <summary>Ders bilgisi farkı. Applicable=false: yalnızca bilgi (ör. sistemde açılmamış ders), uygulanamaz.</summary>
public record CourseDiffItem(string Key, string CourseCode, DiffKind Kind, List<BolognaFieldChange> Fields, bool Applicable, string? Note);

/// <summary>Öğrenme çıktısı farkı. ExistingId/ExistingVersion: sistemdeki etkin kayıt. UsedInExams: etkin kayıt bir sınavda kullanılıyor.</summary>
public record OutcomeDiffItem(string Key, string CourseCode, string OutcomeCode, DiffKind Kind,
    string? OldDescription, string? NewDescription, int? ExistingId, int? ExistingVersion, bool UsedInExams);

public record BolognaDiffResult(List<CourseDiffItem> Courses, List<OutcomeDiffItem> Outcomes);

/// <summary>
/// [YZ] Bologna karşılaştırması ve uygulaması (saf mantık).
/// Kural: değişiklikler eski kayıtları bozmaz. Açıklaması değişen çıktı yerinde güncellenmez; eski kayıt pasif olur,
/// yeni sürüm eklenir (eski sınavların soru bağlantıları eski kayda bağlı kalır). Kaldırılan çıktı silinmez, pasifleştirilir.
/// Ders bilgisi (ad, kredi, AKTS, yarıyıl) yalnızca dersin en son akademik yılındaki kayıtlara uygulanır; arşivdeki dönemler etkilenmez.
/// </summary>
public static class BolognaDiff
{
    public static string CourseKey(string code) => $"c:{code}";
    public static string OutcomeKey(string course, string code) => $"o:{course}:{code}";

    private static string Norm(string? s) => Regex.Replace((s ?? "").Trim(), @"\s+", " ");
    private static string Num(double? v) => v == null ? "—" : v.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public static BolognaDiffResult Compute(
        IReadOnlyList<BolognaCourse> sourceCourses,
        IReadOnlyList<BolognaOutcomeRow> sourceOutcomes,
        IReadOnlyList<ExistingCourseInfo> existingCourses,
        IReadOnlyList<LearningOutcome> allOutcomes,
        IReadOnlySet<int>? usedOutcomeIds = null)
    {
        usedOutcomeIds ??= new HashSet<int>();
        var courses = new List<CourseDiffItem>();
        var existingByCode = existingCourses.GroupBy(c => c.Code.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First());

        foreach (var src in sourceCourses.OrderBy(c => c.CourseCode, StringComparer.Ordinal))
        {
            var code = src.CourseCode.ToUpperInvariant();
            if (!existingByCode.TryGetValue(code, out var ex))
            {
                courses.Add(new CourseDiffItem(CourseKey(code), code, DiffKind.New,
                    new() { new("Ders adı", null, src.Name), new("Yarıyıl", null, src.Semester.ToString()), new("Kredi", null, Num(src.Credit)), new("AKTS", null, Num(src.Ects)) },
                    false, "Bu ders sistemde açılmamış. Ders açıldıktan sonra bilgileri bu ekrandan getirilebilir; öğrenme çıktıları ders koduna göre aşağıda ayrıca listelenir."));
                continue;
            }
            var f = new List<BolognaFieldChange>();
            if (Norm(ex.Name) != Norm(src.Name)) f.Add(new("Ders adı", ex.Name, src.Name));
            if (ex.Semester != src.Semester) f.Add(new("Yarıyıl", ex.Semester?.ToString() ?? "—", src.Semester.ToString()));
            if (ex.Credit == null || Math.Abs(ex.Credit.Value - src.Credit) > 1e-9) f.Add(new("Kredi", Num(ex.Credit), Num(src.Credit)));
            if (ex.Ects == null || Math.Abs(ex.Ects.Value - src.Ects) > 1e-9) f.Add(new("AKTS", Num(ex.Ects), Num(src.Ects)));
            if (f.Count > 0)
                courses.Add(new CourseDiffItem(CourseKey(code), code, DiffKind.Changed, f, true,
                    $"Yalnızca en son akademik yıldaki ({ex.AcademicYear}) kayıtlara uygulanır; önceki dönemler değişmez."));
        }
        var srcCodes = sourceCourses.Select(c => c.CourseCode.ToUpperInvariant()).ToHashSet();
        foreach (var ex in existingByCode.Values.Where(e => !srcCodes.Contains(e.Code.ToUpperInvariant())).OrderBy(e => e.Code, StringComparer.Ordinal))
            courses.Add(new CourseDiffItem(CourseKey(ex.Code.ToUpperInvariant()), ex.Code.ToUpperInvariant(), DiffKind.Removed, new(), false,
                "Bologna kaynağında bu ders yok. Ders kaydı korunur (bilgi amaçlı)."));

        // Öğrenme çıktıları: yalnızca kaynağında çıktısı olan ders kodları karşılaştırılır
        var outcomes = new List<OutcomeDiffItem>();
        var active = allOutcomes.Where(o => o.IsActive).ToList();
        foreach (var grp in sourceOutcomes.GroupBy(o => o.CourseCode.ToUpperInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var courseCode = grp.Key;
            var activeOfCourse = active.Where(o => o.CourseCode.ToUpperInvariant() == courseCode).ToList();
            foreach (var src in grp.OrderBy(o => o.Code, StringComparer.Ordinal))
            {
                var cur = activeOfCourse.FirstOrDefault(o => o.Code == src.Code);
                if (cur == null)
                    outcomes.Add(new OutcomeDiffItem(OutcomeKey(courseCode, src.Code), courseCode, src.Code, DiffKind.New,
                        null, Norm(src.Description), null, null, false));
                else if (Norm(cur.Description) != Norm(src.Description))
                    outcomes.Add(new OutcomeDiffItem(OutcomeKey(courseCode, src.Code), courseCode, src.Code, DiffKind.Changed,
                        cur.Description, Norm(src.Description), cur.Id, cur.Version, usedOutcomeIds.Contains(cur.Id)));
            }
            var srcCodes2 = grp.Select(o => o.Code).ToHashSet();
            foreach (var cur in activeOfCourse.Where(o => !srcCodes2.Contains(o.Code)).OrderBy(o => o.Code, StringComparer.Ordinal))
                outcomes.Add(new OutcomeDiffItem(OutcomeKey(courseCode, cur.Code), courseCode, cur.Code, DiffKind.Removed,
                    cur.Description, null, cur.Id, cur.Version, usedOutcomeIds.Contains(cur.Id)));
        }
        return new BolognaDiffResult(courses, outcomes);
    }

    /// <summary>
    /// Seçilen çıktı değişikliklerini uygular. Mevcut kayıtlar yalnızca pasifleştirilir (açıklama/kod/sürüm değişmez);
    /// yeni sürümler eklenmesi için döndürülür. Durumu değişmiş (bayat) öğeler atlanır.
    /// </summary>
    public static List<LearningOutcome> ApplyOutcomes(IList<LearningOutcome> all, IEnumerable<OutcomeDiffItem> items, DateTime now)
    {
        var added = new List<LearningOutcome>();
        foreach (var it in items)
        {
            var chain = all.Concat(added).Where(o => o.CourseCode.Equals(it.CourseCode, StringComparison.OrdinalIgnoreCase) && o.Code == it.OutcomeCode).ToList();
            var cur = chain.FirstOrDefault(o => o.IsActive);
            switch (it.Kind)
            {
                case DiffKind.New:
                    if (cur != null) break;
                    added.Add(NewVersion(it.CourseCode, it.OutcomeCode, it.NewDescription ?? "", chain.Select(o => o.Version).DefaultIfEmpty(0).Max() + 1, now));
                    break;
                case DiffKind.Changed:
                    if (cur == null || Norm(cur.Description) == Norm(it.NewDescription)) break;
                    cur.IsActive = false;
                    added.Add(NewVersion(cur.CourseCode, cur.Code, it.NewDescription ?? "", chain.Max(o => o.Version) + 1, now));
                    break;
                case DiffKind.Removed:
                    if (cur != null) cur.IsActive = false;
                    break;
            }
        }
        return added;
    }

    private static LearningOutcome NewVersion(string course, string code, string desc, int version, DateTime now) => new()
    {
        CourseCode = course.ToUpperInvariant(), Code = code, Description = desc, Version = version, ValidFrom = now, IsActive = true,
    };

    /// <summary>Ders bilgisini Bologna değerleriyle günceller.</summary>
    public static void ApplyCourse(Course c, BolognaCourse src)
    {
        c.Name = src.Name;
        c.Credit = src.Credit;
        c.Ects = src.Ects;
        c.CurriculumSemester = src.Semester;
    }

    /// <summary>
    /// Elle düzenleme kuralı: çıktı daha önce bir tamamlanmış sınavda kullanıldıysa yeni sürüm açılır (eski pasif olur),
    /// kullanılmadıysa yerinde düzenlenir. Dönen kayıt güncel etkin kayıttır; yeni sürüm açıldıysa created=true.
    /// </summary>
    public static (LearningOutcome Current, bool Created) EditOutcome(LearningOutcome o, string code, string description,
        bool usedInCompletedExam, int maxVersionOfChain, DateTime now)
    {
        if (Norm(o.Code) == Norm(code) && Norm(o.Description) == Norm(description)) return (o, false);
        if (!usedInCompletedExam)
        {
            o.Code = code.Trim();
            o.Description = description.Trim();
            return (o, false);
        }
        o.IsActive = false;
        return (NewVersion(o.CourseCode, code.Trim(), description.Trim(), Math.Max(o.Version, maxVersionOfChain) + 1, now), true);
    }
}
