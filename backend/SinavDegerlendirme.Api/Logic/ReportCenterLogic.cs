using System.Text.RegularExpressions;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Bir dersin bir çıktısının başarısı ve ilişkili program çıktıları (PÇ numaraları).</summary>
public record OutcomeAttainment(string CourseCode, string OutcomeCode, double Rate, IReadOnlyList<int> ProgramOutcomes);

/// <summary>Bir PÇ'nin başarımı: ilişkili DÖÇ başarılarının eşit ağırlıklı ortalaması.</summary>
public record ProgramAttainment(int No, double? Rate, int OutcomeCount, int CourseCount);

/// <summary>Bir dersin bir dönemdeki çıktı başarısı (müfredat önerisi için).</summary>
public record TermOutcomeRate(int TermOrder, string TermLabel, string OutcomeCode, string Description, double? Rate);

/// <summary>Art arda iki dönem eşiğin altında kalan çıktı.</summary>
public record CurriculumFlag(string OutcomeCode, string Description, string FirstTerm, double FirstRate, string SecondTerm, double SecondRate);

/// <summary>Harf notlarından GNO katkısı: ortalama katsayı (4'lük) ve FF (kalma) oranı.</summary>
public record GnoResult(int Graded, double? Gno, double? FailRate, int Failed);

/// <summary>
/// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezinin saf hesapları (birim testli).
/// </summary>
public static class ReportCenterLogic
{
    public const double CurriculumThreshold = 50;   // müfredat önerisi: art arda iki dönem %50 altı
    public const double SectionAverageSpread = 15;  // şubeler arası ortalama farkı (puan)
    public const double SectionPassSpread = 20;     // şubeler arası geçme oranı farkı (yüzde puanı)
    public const double TrendChange = 15;           // önceki döneme göre ortalama değişimi (puan)

    private static readonly Regex TrailingNumber = new(@"(\d+)\s*$", RegexOptions.Compiled);

    /// <summary>Çıktı kodunun karşılaştırma anahtarı: sondaki numara ("D.Ö.Ç.3", "ÖÇ3", "DÖÇ 3" → "3"); numara yoksa kodun kendisi.</summary>
    public static string OutcomeKey(string code)
    {
        var m = TrailingNumber.Match(code ?? "");
        return m.Success ? int.Parse(m.Groups[1].Value).ToString() : (code ?? "").Trim().ToUpperInvariant();
    }

    /// <summary>"1,2,10" → [1, 2, 10]. Boş ya da bozuk değerler atlanır.</summary>
    public static List<int> ParsePc(string? s)
        => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().OrderBy(n => n).ToList();

    /// <summary>
    /// PÇ başarımı: her PÇ için ilişkili bütün (ders, çıktı) başarılarının eşit ağırlıklı ortalaması. İlişkili ölçülmüş çıktı yoksa
    /// Rate null. Sonuç verilen PÇ numaralarının sırasıyla döner.
    /// </summary>
    public static List<ProgramAttainment> ProgramOutcomes(IEnumerable<int> programNos, IReadOnlyCollection<OutcomeAttainment> outcomes)
    {
        return programNos.Distinct().OrderBy(n => n).Select(no =>
        {
            var rel = outcomes.Where(o => o.ProgramOutcomes.Contains(no)).ToList();
            double? rate = rel.Count == 0 ? null : Math.Round(rel.Average(o => o.Rate), 1, MidpointRounding.AwayFromZero);
            return new ProgramAttainment(no, rate, rel.Count, rel.Select(o => o.CourseCode).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }).ToList();
    }

    /// <summary>
    /// Müfredat önerisi: aynı çıktının, dersin art arda gelen iki ölçülmüş döneminde başarısı eşiğin altındaysa işaretlenir
    /// (aynı çıktı için yalnızca en son çift bildirilir). Çıktılar <see cref="OutcomeKey"/> ile eşleştirilir.
    /// </summary>
    public static List<CurriculumFlag> ConsecutiveBelow(IEnumerable<TermOutcomeRate> rates, double threshold = CurriculumThreshold)
    {
        var flags = new List<CurriculumFlag>();
        foreach (var g in rates.Where(r => r.Rate != null).GroupBy(r => OutcomeKey(r.OutcomeCode)))
        {
            var seq = g.OrderBy(r => r.TermOrder).ToList();
            CurriculumFlag? last = null;
            for (int i = 1; i < seq.Count; i++)
                if (seq[i - 1].Rate < threshold && seq[i].Rate < threshold)
                    last = new CurriculumFlag(seq[i].OutcomeCode, seq[i].Description, seq[i - 1].TermLabel, seq[i - 1].Rate!.Value, seq[i].TermLabel, seq[i].Rate!.Value);
            if (last != null) flags.Add(last);
        }
        return flags.OrderBy(f => f.OutcomeCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>GNO katkısı: harf notu verilmiş öğrencilerin harf katsayısı ortalaması ve kalma (katsayı 0) oranı.</summary>
    public static GnoResult Gno(IEnumerable<string?> letters, IReadOnlyCollection<GradeRange> ranges)
    {
        var coef = ranges.GroupBy(r => r.Letter).ToDictionary(g => g.Key, g => g.First().Coefficient);
        var graded = letters.Where(l => l != null && coef.ContainsKey(l)).Select(l => coef[l!]).ToList();
        if (graded.Count == 0) return new GnoResult(0, null, null, 0);
        int failed = graded.Count(c => c <= 0);
        return new GnoResult(graded.Count, Math.Round(graded.Average(), 2, MidpointRounding.AwayFromZero),
            Math.Round(100.0 * failed / graded.Count, 1, MidpointRounding.AwayFromZero), failed);
    }

    /// <summary>Birden çok dersin GNO'su: öğrenci sayısıyla ağırlıklı (her öğrencinin her dersteki notu bir kez sayılır).</summary>
    public static GnoResult Combine(IEnumerable<GnoResult> parts)
    {
        var list = parts.Where(p => p.Graded > 0 && p.Gno != null).ToList();
        int n = list.Sum(p => p.Graded);
        if (n == 0) return new GnoResult(0, null, null, 0);
        int failed = list.Sum(p => p.Failed);
        return new GnoResult(n, Math.Round(list.Sum(p => p.Gno!.Value * p.Graded) / n, 2, MidpointRounding.AwayFromZero),
            Math.Round(100.0 * failed / n, 1, MidpointRounding.AwayFromZero), failed);
    }

    /// <summary>Şubeler arası tutarsızlık: ortalama ya da geçme oranı farkı eşiği aşıyor mu?</summary>
    public static bool SectionsInconsistent(IReadOnlyCollection<(double? Average, double? PassRate)> sections)
    {
        var avgs = sections.Where(s => s.Average != null).Select(s => s.Average!.Value).ToList();
        var pass = sections.Where(s => s.PassRate != null).Select(s => s.PassRate!.Value).ToList();
        return (avgs.Count > 1 && avgs.Max() - avgs.Min() >= SectionAverageSpread)
               || (pass.Count > 1 && pass.Max() - pass.Min() >= SectionPassSpread);
    }

    /// <summary>
    /// Dönem raporunun zamanında gönderilip gönderilmediği. closedAt: dönemin kapanış zamanı (yoksa dönem açık).
    /// "Zamanında" | "Geç" | "Gönderilmedi" (dönem kapandı, rapor yok) | "Bekliyor" (dönem açık, rapor yok).
    /// </summary>
    public static string Timeliness(DateTime? submittedAt, DateTime? closedAt)
    {
        if (submittedAt != null) return closedAt == null || submittedAt <= closedAt ? "Zamanında" : "Geç";
        return closedAt != null ? "Gönderilmedi" : "Bekliyor";
    }
}
