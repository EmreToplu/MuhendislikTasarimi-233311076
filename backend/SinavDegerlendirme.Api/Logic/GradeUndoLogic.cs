using System.Globalization;
using System.Text.RegularExpressions;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[KABUL] Geçmişteki bir GradeChange satırının mantıksal görünümü (veritabanından bağımsız).</summary>
public record ChangeRow(int Id, Guid? BatchId, int? ExamResultId, string StudentNo, string Field, string? OldValue, string? NewValue);

/// <summary>Geri alınacak tek bir alan işlemi: <see cref="Field"/> alanı, öğrencinin <see cref="Restore"/> değerine döner.</summary>
public record UndoOp(int? ExamResultId, string StudentNo, string Field, string? Current, string? Restore);

/// <summary>Geri alma planı. <see cref="Error"/> doluysa işlem yapılamaz (<see cref="Status"/>: 400 desteklenmiyor, 409 çakışma).</summary>
public record UndoPlan(List<UndoOp> Ops, int Status, string? Error)
{
    public bool Ok => Error == null;
}

/// <summary>
/// [KABUL] Not değişikliğinin (toplu kaydetme) geri alınması için saf mantık. Bir toplu değişiklik, aynı BatchId'li satırlardır.
/// Geri alma yalnızca ilgili alanlar o tarihten sonra yeniden değişmediyse (ve şu anki değer toplu değişikliğin yeni değeriyle
/// aynıysa) uygulanır; aksi hâlde çakışma bildirilir. Proje değişiklikleri geri alınamaz.
/// </summary>
public static class GradeUndoLogic
{
    private static readonly Regex QuestionField = new(@"^QuestionScore\[(\d+)\]$", RegexOptions.Compiled);

    /// <summary>"QuestionScore[3]" → 3 (soru numarası, 1 tabanlı); başka alan için null.</summary>
    public static int? QuestionNo(string field)
    {
        var m = QuestionField.Match(field);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Geri alma kaydının ya da toplu değişikliğin gerekçesi öneki.</summary>
    public const string ReasonPrefix = "Geri alma: ";

    public static string UndoReason(string reason) => ReasonPrefix + reason.Trim();

    public static bool IsSupportedField(string field)
        => field is "Bonus" or "Absent" or "ManualScore" or "CommonBonus" || QuestionNo(field) != null;

    /// <summary>
    /// <paramref name="batch"/>: geri alınacak toplu değişiklik; <paramref name="all"/>: sınavın tüm geçmişi;
    /// <paramref name="current"/>: bir satırın hedef alanındaki şu anki değer (okunamıyorsa null döner → çakışma).
    /// </summary>
    public static UndoPlan Plan(IReadOnlyList<ChangeRow> batch, IReadOnlyList<ChangeRow> all, Func<ChangeRow, string?> current)
    {
        if (batch.Count == 0) return new(new(), 404, "Toplu değişiklik bulunamadı.");

        var unsupported = batch.Where(c => !IsSupportedField(c.Field)).Select(c => c.Field).Distinct().ToList();
        if (unsupported.Count > 0)
            return new(new(), 400, "Bu toplu değişiklik proje notlarını içerdiği için geri alınamaz (" + string.Join(", ", unsupported.Select(Describe)) +
                "). Proje notlarını Not düzenleme adımındaki proje bölümünden elle düzeltin.");

        var batchId = batch[0].BatchId;
        int maxId = batch.Max(c => c.Id);
        var conflicts = new List<string>();
        var ops = new List<UndoOp>();
        foreach (var c in batch.OrderBy(x => x.Id))
        {
            // Aynı alanda sonradan yapılmış başka bir değişiklik var mı? (kimlikler artan sırada üretilir)
            bool changedLater = all.Any(o => o.Id > maxId && o.BatchId != batchId && o.ExamResultId == c.ExamResultId && o.Field == c.Field && o.StudentNo == c.StudentNo);
            if (changedLater)
            {
                conflicts.Add($"{Who(c)} · {Describe(c.Field)} sonradan yeniden değiştirilmiş (ya da bu değişiklik zaten geri alınmış).");
                continue;
            }
            var now = current(c);
            if (!SameValue(now, c.NewValue))
            {
                conflicts.Add($"{Who(c)} · {Describe(c.Field)} şu an {Show(now)}; değişiklikten sonraki değer {Show(c.NewValue)} olmalıydı.");
                continue;
            }
            ops.Add(new UndoOp(c.ExamResultId, c.StudentNo, c.Field, now, c.OldValue));
        }
        if (conflicts.Count > 0)
            return new(new(), 409, "Geri alınamıyor, çakışma var: " + string.Join(" ", conflicts.Take(5)) +
                (conflicts.Count > 5 ? $" (ve {conflicts.Count - 5} çakışma daha)" : ""));
        return new(ops, 200, null);
    }

    public static bool SameValue(string? a, string? b)
    {
        if (a == b) return true;
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
            double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return Math.Abs(x - y) < 1e-9;
        return string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b);
    }

    private static string Who(ChangeRow c) => c.StudentNo.Length > 0 ? c.StudentNo : "Tüm sınıf";
    private static string Show(string? v) => string.IsNullOrEmpty(v) ? "boş" : v;

    public static string Describe(string field)
    {
        var q = QuestionNo(field);
        if (q != null) return $"{q}. soru puanı";
        if (field.StartsWith("Project:", StringComparison.Ordinal)) return "Proje: " + field[8..];
        return field switch
        {
            "Bonus" => "öğrenciye özel bonus", "CommonBonus" => "ortak bonus", "Absent" => "sınava girmedi durumu",
            "ManualScore" => "elle düzeltilen puan", _ => field,
        };
    }

    /// <summary>Hedef sayısal alanı ayrıştırır; boş/null → null.</summary>
    public static double? ParseNumber(string? v)
        => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
