using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

// [RAPOR2] Dönem raporu, dönemler arası karşılaştırma ve bölüm/fakülte raporu için saf hesaplamalar (birim testli).

/// <summary>Dönem sonucu özeti. Average ve Min/Max: harf notu verilen (dönem puanı olan) öğrencilerin dönem puanı; ekrandaki (TermPage) özetle aynı.</summary>
public record TermSummaryResult(int Total, int Graded, double? Average, int? Min, int? Max, int Passed, int Failed,
    double? PassRate, double? FailRate);

/// <summary>Bir sınavın bir çıktı için sonucu (ReportService.OutcomeStats satırından). Status: Ok | NotMeasured | InsufficientData.</summary>
public record ExamOutcomeInput(string Code, string Description, int Version, bool IsActive, DateTime? ValidFrom, string Status,
    double Rate, double TotalPoints, int RelatedStudents, int MeasuringQuestions);

/// <summary>Dönem sonu birleşik çıktı başarısı. Rate: ölçülmediyse null.</summary>
public record CombinedOutcome(string Code, string Description, int Version, DateTime? ValidFrom, double? Rate, string Status,
    int ExamCount, double TotalPoints, int RelatedStudents, int MeasuringQuestions);

/// <summary>Çıktı tanımının iki dönem arasındaki değişimi (aynı kodlu çıktının açıklaması farklı).</summary>
public record OutcomeDefinitionChange(string Code, int FromVersion, int ToVersion, string FromTerm, string ToTerm, DateTime? ToValidFrom)
{
    /// <summary>"ÖÇ2 tanımı değişti (s1 → s2)"</summary>
    public string Note => $"{Code} tanımı değişti (s{FromVersion} → s{ToVersion})";
}

/// <summary>Bir ders-dönemin çıktı tanımı (karşılaştırma için): sıra anahtarı (kronolojik), dönem etiketi, sürüm, açıklama.</summary>
public record TermOutcomeDefinition(int Order, string TermLabel, string Code, int Version, string Description, DateTime? ValidFrom);

/// <summary>Bölüm/fakülte raporu ders satırı (saf toplamlar için).</summary>
public record OrgCourseFacts(bool AllExamsCompleted, int Graded, double? Average, int Passed, double? OutcomeAverage, int BelowThreshold, int Improvements);

/// <summary>Bölüm/fakülte geneli toplamlar. Ortalama: harf notu verilen öğrenci sayısıyla ağırlıklı; geçme oranı: Σgeçen / Σharf notu verilen.</summary>
public record OrgTotalsResult(int CourseCount, int CompletedCourseCount, int Students, double? Average, double? PassRate,
    double? OutcomeAverage, int BelowThreshold, int Improvements);

public static class Rapor2Logic
{
    // ------------------------------------------------------------------ dönem özeti

    /// <summary>Ekrandaki özet kutularıyla aynı kurallar: harf notu verilmiş satırlar sayılır; geçti = harfin katsayısı &gt; 0.</summary>
    public static TermSummaryResult Summarize(IReadOnlyList<TermRow> rows, IEnumerable<GradeRange> ranges)
    {
        var failing = ranges.Where(r => r.Coefficient <= 0).Select(r => r.Letter).ToHashSet();
        var graded = rows.Where(r => r.TermScore != null).ToList();
        int passed = graded.Count(r => r.Letter != null && !failing.Contains(r.Letter));
        int failed = graded.Count - passed;
        var scores = graded.Select(r => r.TermScore!.Value).ToList();
        double? avg = scores.Count == 0 ? null : scores.Average(s => (double)s);
        return new TermSummaryResult(rows.Count, graded.Count, avg,
            scores.Count == 0 ? null : scores.Min(), scores.Count == 0 ? null : scores.Max(), passed, failed,
            graded.Count == 0 ? null : Math.Round(100.0 * passed / graded.Count, 1, MidpointRounding.AwayFromZero),
            graded.Count == 0 ? null : Math.Round(100.0 * failed / graded.Count, 1, MidpointRounding.AwayFromZero));
    }

    /// <summary>Harf dağılımı: verilen harf sırasıyla (aralıklar) sayı ve yüzde (harf notu verilenler içinde).</summary>
    public static List<(string Letter, int Count, double Rate, bool Failing)> LetterDistribution(IReadOnlyList<TermRow> rows, IEnumerable<GradeRange> ranges)
    {
        var graded = rows.Count(r => r.TermScore != null);
        return ranges.OrderByDescending(r => r.Min).Select(r =>
        {
            int n = rows.Count(x => x.Letter == r.Letter);
            return (r.Letter, n, graded == 0 ? 0.0 : Math.Round(100.0 * n / graded, 1, MidpointRounding.AwayFromZero), r.Coefficient <= 0);
        }).ToList();
    }

    // ------------------------------------------------------------------ dönem sonu çıktı başarısı

    /// <summary>
    /// Dersin dönemdeki tamamlanmış sınavlarının çıktı başarılarını puan ağırlıklı birleştirir:
    ///   başarı(ÖÇ) = Σ(sınavda ölçülen toplam puan × sınav başarısı) / Σ(sınavda ölçülen toplam puan).
    /// Ölçülmeyen (Status = NotMeasured ya da puanı 0) sınavlar o çıktıya katılmaz. Hiçbir sınavda ölçülmeyen çıktı "NotMeasured" kalır;
    /// ilişkili öğrenci sayısı (en çok olan sınav) 5'ten azsa "InsufficientData". Tanım olarak ölçülen sürümlerin en yükseği kullanılır.
    /// </summary>
    public static List<CombinedOutcome> CombineOutcomes(IEnumerable<ExamOutcomeInput> inputs)
    {
        var list = new List<CombinedOutcome>();
        foreach (var g in inputs.GroupBy(i => i.Code).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var measured = g.Where(i => i.Status != nameof(OutcomeStatus.NotMeasured) && i.TotalPoints > 0).ToList();
            // Tanım: ölçülen sürümlerin en yükseği (sınavlar eski sürüme bağlıysa, daha yeni ama ölçülmemiş sürüm tanımı belirlemez)
            var def = (measured.Count > 0 ? measured : g.ToList()).OrderByDescending(i => i.Version).ThenByDescending(i => i.IsActive).First();
            if (measured.Count == 0)
            {
                list.Add(new CombinedOutcome(g.Key, def.Description, def.Version, def.ValidFrom, null, nameof(OutcomeStatus.NotMeasured), 0, 0, 0, 0));
                continue;
            }
            double points = measured.Sum(i => i.TotalPoints);
            double rate = measured.Sum(i => i.TotalPoints * i.Rate) / points;
            int students = measured.Max(i => i.RelatedStudents);
            var status = students < OutcomeCalculator.MinStudents ? OutcomeStatus.InsufficientData : OutcomeStatus.Ok;
            list.Add(new CombinedOutcome(g.Key, def.Description, def.Version, def.ValidFrom, Math.Round(rate, 1, MidpointRounding.AwayFromZero),
                status.ToString(), measured.Count, Math.Round(points, 2), students, measured.Max(i => i.MeasuringQuestions)));
        }
        return list;
    }

    /// <summary>Eşik altı çıktı sayısı: yalnızca yeterli veriyle ölçülmüş (Ok) çıktılar; başarı &lt; eşik.</summary>
    public static int BelowThreshold(IEnumerable<CombinedOutcome> outcomes, double threshold)
        => outcomes.Count(o => o.Status == nameof(OutcomeStatus.Ok) && o.Rate is { } r && r < threshold);

    /// <summary>Ölçülmüş çıktıların (Ok / InsufficientData) basit ortalaması; hiç yoksa null.</summary>
    public static double? OutcomeAverage(IEnumerable<CombinedOutcome> outcomes)
    {
        var rates = outcomes.Where(o => o.Status != nameof(OutcomeStatus.NotMeasured) && o.Rate != null).Select(o => o.Rate!.Value).ToList();
        return rates.Count == 0 ? null : Math.Round(rates.Average(), 1, MidpointRounding.AwayFromZero);
    }

    // ------------------------------------------------------------------ çıktı tanımı değişimi

    private static string Norm(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>
    /// Aynı kodlu çıktının, kronolojik olarak ardışık iki dönemdeki açıklaması farklıysa (boşluk/büyük-küçük harf farkı sayılmaz)
    /// bir değişim kaydı üretir: "ÖÇ2 tanımı değişti (s1 → s2)".
    /// </summary>
    public static List<OutcomeDefinitionChange> DetectChanges(IEnumerable<TermOutcomeDefinition> defs)
    {
        var changes = new List<OutcomeDefinitionChange>();
        foreach (var g in defs.GroupBy(d => d.Code).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var ordered = g.OrderBy(d => d.Order).ToList();
            for (int i = 1; i < ordered.Count; i++)
                if (Norm(ordered[i - 1].Description) != Norm(ordered[i].Description))
                    changes.Add(new OutcomeDefinitionChange(g.Key, ordered[i - 1].Version, ordered[i].Version,
                        ordered[i - 1].TermLabel, ordered[i].TermLabel, ordered[i].ValidFrom));
        }
        return changes;
    }

    // ------------------------------------------------------------------ bölüm / fakülte toplamları

    public static OrgTotalsResult Totals(IReadOnlyList<OrgCourseFacts> courses)
    {
        int graded = courses.Sum(c => c.Graded);
        var withAvg = courses.Where(c => c.Average != null && c.Graded > 0).ToList();
        int avgN = withAvg.Sum(c => c.Graded);
        double? avg = avgN == 0 ? null : Math.Round(withAvg.Sum(c => c.Average!.Value * c.Graded) / avgN, 2, MidpointRounding.AwayFromZero);
        double? pass = graded == 0 ? null : Math.Round(100.0 * courses.Sum(c => c.Passed) / graded, 1, MidpointRounding.AwayFromZero);
        var oc = courses.Where(c => c.OutcomeAverage != null).Select(c => c.OutcomeAverage!.Value).ToList();
        double? ocAvg = oc.Count == 0 ? null : Math.Round(oc.Average(), 1, MidpointRounding.AwayFromZero);
        return new OrgTotalsResult(courses.Count, courses.Count(c => c.AllExamsCompleted), graded, avg, pass, ocAvg,
            courses.Sum(c => c.BelowThreshold), courses.Sum(c => c.Improvements));
    }

    /// <summary>Akademik yıl + dönem kronolojik anahtarı ("2025-2026" Güz → 20250).</summary>
    public static int TermOrder(string academicYear, Semester s)
    {
        int y = int.TryParse((academicYear ?? "").Split('-')[0], out var v) ? v : 0;
        return y * 10 + (int)s;
    }
}
