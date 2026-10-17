using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir öğrencinin bir sınavdaki sonucu (dönem hesabı için).</summary>
public record TermExamScore(string StudentNo, string FullName, double Score, bool Absent);

public record TermRow(
    string StudentNo,
    string FullName,
    double? Midterm, bool MidtermAbsent,
    double? Final, bool FinalAbsent,
    double? Makeup, bool MakeupAbsent,
    bool UsedMakeup,
    int? TermScore,
    string? Letter);

/// <summary>
/// Dönem sonu notu: Vize × w_vize + FinalYerine × w_final
///  - Bütünlemeye giren öğrencide kural "Bütünleme esas" ise bütünleme notu finalin yerine geçer,
///    "Yüksek olan" ise max(final, bütünleme) alınır. Bütünleme finalle aynı ağırlığı taşır.
///  - Sınava girmeyen (G) öğrencinin o sınav puanı 0 kabul edilir.
///  - Final ve bütünleme puanı hiç yoksa harf notu hesaplanmaz.
/// </summary>
public static class TermCalculator
{
    public static List<TermRow> Calculate(
        IReadOnlyList<TermExamScore>? midterm,
        IReadOnlyList<TermExamScore>? final,
        IReadOnlyList<TermExamScore>? makeup,
        double midtermWeight,
        double finalWeight,
        MakeupRule rule,
        IReadOnlyList<GradeRange> ranges)
    {
        var mid = ToDict(midterm);
        var fin = ToDict(final);
        var mak = ToDict(makeup);

        var names = new Dictionary<string, string>();
        foreach (var list in new[] { midterm, final, makeup })
            if (list != null)
                foreach (var s in list)
                    names.TryAdd(s.StudentNo, s.FullName);

        var rows = new List<TermRow>();
        foreach (var (no, name) in names.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            mid.TryGetValue(no, out var m);
            fin.TryGetValue(no, out var f);
            mak.TryGetValue(no, out var k);

            double? midScore = m == null ? null : (m.Absent ? null : m.Score);
            double? finScore = f == null ? null : (f.Absent ? null : f.Score);
            double? makScore = k == null ? null : (k.Absent ? null : k.Score);

            // Finalin yerine geçecek puan
            double? effectiveFinal;
            bool usedMakeup = false;
            if (makScore != null)
            {
                if (rule == MakeupRule.MakeupReplacesFinal || makScore >= (finScore ?? 0))
                {
                    effectiveFinal = makScore;
                    usedMakeup = true;
                }
                else effectiveFinal = finScore ?? 0;
            }
            else if (f != null || k != null)
                effectiveFinal = finScore ?? 0;      // listede var ama girmedi → 0
            else
                effectiveFinal = null;               // final/bütünleme sonucu yok → harf hesaplanmaz

            int? term = null;
            string? letter = null;
            if (effectiveFinal != null)
            {
                var raw = (midScore ?? 0) * midtermWeight / 100.0 + effectiveFinal.Value * finalWeight / 100.0;
                term = GradeCalculator.RoundScore(raw);
                letter = GradeCalculator.Letter(term.Value, ranges);
            }

            rows.Add(new TermRow(no, name,
                midScore, m?.Absent ?? false,
                finScore, f?.Absent ?? false,
                makScore, k?.Absent ?? false,
                usedMakeup, term, letter));
        }
        return rows;
    }

    private static Dictionary<string, TermExamScore> ToDict(IReadOnlyList<TermExamScore>? list)
    {
        var d = new Dictionary<string, TermExamScore>();
        if (list == null) return d;
        foreach (var s in list) d.TryAdd(s.StudentNo, s);
        return d;
    }
}
