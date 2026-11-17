using System.Globalization;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[SINAV] Not değişikliği geçmişi için fark hesabı (saf mantık).</summary>
public record FieldChange(string Field, string? OldValue, string? NewValue);

public static class GradeChangeLogic
{
    public static string Num(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
    private static string? Num(double? v) => v == null ? null : Num(v.Value);

    /// <summary>
    /// Bir öğrenci için eski ve yeni değerleri karşılaştırır; yalnızca değişen alanları döner.
    /// <paramref name="questionOffset"/>: karma sınavda açık uçlu soruların ilk numarası - 1 (soru numarası = offset + indeks + 1).
    /// </summary>
    public static List<FieldChange> Diff(
        double oldBonus, double newBonus,
        bool oldAbsent, bool newAbsent,
        IReadOnlyList<double> oldScores, IReadOnlyList<double>? newScores,
        int questionOffset = 0,
        double? oldManual = null, double? newManual = null)
    {
        var list = new List<FieldChange>();
        if (Math.Abs(oldBonus - newBonus) > 1e-9) list.Add(new("Bonus", Num(oldBonus), Num(newBonus)));
        if (oldAbsent != newAbsent) list.Add(new("Absent", oldAbsent ? "true" : "false", newAbsent ? "true" : "false"));
        if (oldManual != newManual && (oldManual == null || newManual == null || Math.Abs(oldManual.Value - newManual.Value) > 1e-9))
            list.Add(new("ManualScore", Num(oldManual), Num(newManual)));
        if (newScores != null)
        {
            for (int i = 0; i < newScores.Count; i++)
            {
                double o = i < oldScores.Count ? oldScores[i] : 0;
                if (Math.Abs(o - newScores[i]) > 1e-9)
                    list.Add(new($"QuestionScore[{questionOffset + i + 1}]", Num(o), Num(newScores[i])));
            }
        }
        return list;
    }

    /// <summary>
    /// Geçmiş tutulur mu? Sınav 4. adımı bir kez geçtikten sonra (CompletedStep ≥ 4) her değişiklik kaydedilir;
    /// ilk girişte (CompletedStep &lt; 4) geçmiş tutulmaz.
    /// </summary>
    public static bool ShouldRecord(int completedStep) => completedStep >= 4;

    /// <summary>Gerekçe zorunlu mu? Sınav tamamlandıktan (CompletedStep = 5) sonra yapılan her not değişikliğinde.</summary>
    public static bool ReasonRequired(int completedStep) => completedStep >= 5;
}
