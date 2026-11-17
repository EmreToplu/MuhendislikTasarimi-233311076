using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir öğrencinin bir sınavdaki sonucu (dönem hesabı için).</summary>
public record TermExamScore(string StudentNo, string FullName, double Score, bool Absent);

/// <summary>[SINAV] Bir bileşen grubundaki (ör. "Proje", "KisaSinav") öğrenci sonucu: aynı türden birden fazla bileşen ortalanır.</summary>
public record TermCell(double? Score, bool Absent, bool Registered);

public record TermRow(
    string StudentNo,
    string FullName,
    double? Midterm, bool MidtermAbsent,
    double? Final, bool FinalAbsent,
    double? Makeup, bool MakeupAbsent,
    bool UsedMakeup,
    int? TermScore,
    string? Letter,
    // [SINAV] Plan bileşenlerine göre hücreler (anahtar: "Vize", "Final", "Proje", "Odev", "Uygulama", "KisaSinav")
    Dictionary<string, TermCell>? Components = null);

/// <summary>[SINAV] Bir bileşen grubu: aynı türden sınavların (bileşenlerin) öğrenci puanları. Birden fazla sınav varsa grup ağırlığında ortalanır.</summary>
public record TermGroupInput(string Key, IReadOnlyList<IReadOnlyList<TermExamScore>> Exams);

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
        var groups = new List<TermGroupInput>
        {
            new("Vize", midterm == null ? new List<IReadOnlyList<TermExamScore>>() : new List<IReadOnlyList<TermExamScore>> { midterm }),
            new("Final", final == null ? new List<IReadOnlyList<TermExamScore>>() : new List<IReadOnlyList<TermExamScore>> { final }),
        };
        var weights = new Dictionary<string, double> { ["Vize"] = midtermWeight, ["Final"] = finalWeight };
        return CalculatePlan(groups, weights, makeup, rule, ranges);
    }

    /// <summary>
    /// [SINAV] Dersin değerlendirme planına göre dönem puanı: Σ (bileşen grubu puanı × ağırlık / 100).
    ///  - "Final" grubu: bütünleme kuralına göre finalin yerine geçebilir (esas / yüksek olan).
    ///  - Aynı türden birden fazla bileşen (Kısa Sınav 1-2-3) grup ağırlığında ortalanır; girmediği bileşen 0 sayılır.
    ///  - Planda "Final" varsa harf notu final ya da bütünleme sonucu olan öğrenciye verilir; yoksa her ağırlıklı grupta kaydı olan öğrenciye.
    ///  - Grup sonucu hiç olmayan öğrencinin o grubu 0 kabul edilir.
    /// </summary>
    public static List<TermRow> CalculatePlan(
        IReadOnlyList<TermGroupInput> groups,
        IReadOnlyDictionary<string, double> weights,
        IReadOnlyList<TermExamScore>? makeup,
        MakeupRule rule,
        IReadOnlyList<GradeRange> ranges)
    {
        var mak = ToDict(makeup);
        var byKey = groups.ToDictionary(g => g.Key, g => g.Exams.Select(ToDict).ToList());

        var names = new Dictionary<string, string>();
        foreach (var g in groups)
            foreach (var exam in g.Exams)
                foreach (var st in exam) names.TryAdd(st.StudentNo, st.FullName);
        if (makeup != null) foreach (var st in makeup) names.TryAdd(st.StudentNo, st.FullName);

        bool hasFinalWeight = weights.ContainsKey("Final");
        var rows = new List<TermRow>();
        foreach (var (no, name) in names.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            // Grup hücreleri
            var cells = new Dictionary<string, TermCell>();
            foreach (var g in groups)
            {
                var entries = byKey[g.Key].Select(d => d.TryGetValue(no, out var e) ? e : null).Where(e => e != null).Select(e => e!).ToList();
                if (entries.Count == 0) { cells[g.Key] = new TermCell(null, false, false); continue; }
                bool allAbsent = entries.All(e => e.Absent);
                double avg = entries.Average(e => e.Absent ? 0 : e.Score);
                cells[g.Key] = new TermCell(allAbsent ? null : avg, allAbsent, true);
            }
            mak.TryGetValue(no, out var k);
            double? makScore = k == null ? null : (k.Absent ? null : k.Score);

            // Finalin yerine geçecek puan
            cells.TryGetValue("Final", out var fc);
            double? finScore = fc?.Score;
            bool finRegistered = fc?.Registered ?? false;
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
            else if (finRegistered || k != null)
                effectiveFinal = finScore ?? 0;      // listede var ama girmedi → 0
            else
                effectiveFinal = null;               // final/bütünleme sonucu yok

            double raw = 0;
            foreach (var (key, w) in weights)
            {
                double score = key == "Final"
                    ? effectiveFinal ?? 0
                    : (cells.TryGetValue(key, out var c) ? c.Score ?? 0 : 0);
                raw += score * w / 100.0;
            }

            bool gate = hasFinalWeight
                ? effectiveFinal != null
                : weights.Keys.All(key => cells.TryGetValue(key, out var c) && c.Registered);

            int? term = null;
            string? letter = null;
            if (gate)
            {
                term = GradeCalculator.RoundScore(raw);
                letter = GradeCalculator.Letter(term.Value, ranges);
            }

            cells.TryGetValue("Vize", out var mc);
            rows.Add(new TermRow(no, name,
                mc?.Score, mc?.Absent ?? false,
                finScore, fc?.Absent ?? false,
                makScore, k?.Absent ?? false,
                usedMakeup, term, letter, cells));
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
