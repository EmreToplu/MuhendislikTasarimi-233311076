using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>Raporu kimin gördüğü: dersi verenler (sorumlu/asistan), bölüm başkanı, dekanlık.</summary>
public enum ReportViewer { Writer, DepartmentHead, Dean }

/// <summary>Kritik anomali: Level "Kritik" ya da "Uyarı"; Code makinece okunur kısa ad.</summary>
public record ReportAnomalyDto(string Level, string Code, string Message);

/// <summary>
/// [RAPOR] Rol bazlı rapor erişimi (13.12.2026 tablosu). Saf kurallar, birim testli.
///
///   Rapor                                         Öğretim el.  Bölüm başk.             Dekan
///   Öğrenci bazlı ham puan ve hata listesi        Tam          yok                     yok
///   Madde analizi                                 Tam          Özet (sorunlu sorular)  yok
///   Ders içi başarı ve çan eğrisi                 Tam          Tam                     Özet (dağılım grafiği yok)
///   DÖÇ başarım raporu                            Tam          Tam                     yok
///   Bölüm geneli ders ve dönem karşılaştırması    yok          Tam                     Özet
///   PÇ / akreditasyon uyum raporu                 yok          Tam                     Özet
///   Fakülte geneli bölüm kıyaslamaları            yok          yok                     Tam
///   Kritik anomali uyarıları                      Uyarı        Tam                     Tam
/// </summary>
public static class ReportAccess
{
    public static ReportViewer ViewerOf(Subject s, CourseScope c)
        => AccessRules.CanWrite(s, c) ? ReportViewer.Writer : AccessRules.IsDean(s.Role) ? ReportViewer.Dean : ReportViewer.DepartmentHead;

    /// <summary>Öğrenci bazlı içerik (öğrenci listesi, örnek kâğıtlar, öğrenci performans raporu, dönem not listesi).</summary>
    public static bool StudentLevel(ReportViewer v) => v == ReportViewer.Writer;

    /// <summary>DÖÇ başarımı (sınav ve dönem çıktı tabloları, çıktı raporu).</summary>
    public static bool OutcomeLevel(ReportViewer v) => v != ReportViewer.Dean;

    /// <summary>Madde analizi: dersi verenler tam, başkan özet, dekan hiç.</summary>
    public static bool ItemLevel(ReportViewer v) => v != ReportViewer.Dean;

    public const string StudentLevelMessage = "Öğrenci bazlı puan ve hata listeleri yalnızca dersi veren öğretim elemanlarına açıktır.";
    public const string OutcomeLevelMessage = "Ders öğrenme çıktısı (DÖÇ) ayrıntısı dekanlık bakışında gösterilmez; özet bölüm ve fakülte raporlarındadır.";

    /// <summary>Sorunlu soru: ayırt edicilik zayıf ya da düzeltilmeli, çok zor, ya da madde-toplam korelasyonu negatif.</summary>
    public static bool IsProblematic(ItemStatDto i)
        => i.Status == "Tamam" && (i.DLabel is "Zayıf" or "Düzeltilmeli" || i.PLabel == "Çok zor" || i.RPbis is < 0);

    private static BookletStatsDto Summarize(BookletStatsDto b)
    {
        var bad = (b.Items ?? new()).Where(IsProblematic).Select(i => i.QuestionNo).ToHashSet();
        return b with
        {
            Items = (b.Items ?? new()).Where(i => bad.Contains(i.QuestionNo)).ToList(),
            Questions = b.Questions.Where(q => bad.Contains(q.QuestionNo)).ToList(),
            OpenDist = null,
        };
    }

    /// <summary>Rapor DTO'sunu görüntüleyene göre kırpar. Dersi verenler için olduğu gibi döner.</summary>
    public static ReportDto Redact(ReportDto r, ReportViewer v)
    {
        if (v == ReportViewer.Writer) return r;
        r = r with { Students = new(), Exemplars = null };
        if (v == ReportViewer.DepartmentHead)
            return r with
            {
                Booklets = r.Booklets.Select(Summarize).ToList(),
                AllBooklets = r.AllBooklets == null ? null : Summarize(r.AllBooklets),
                OpenQuestions = null,
            };
        return r with
        {
            Histogram = new(), Booklets = new(), AllBooklets = null, AllNotes = null, AllMissing = null, OpenQuestions = null,
            Outcomes = new(), OutcomeExtras = null, Unmeasured = null, PointWarnings = null, Suggestions = null,
            EvaluationFacts = r.EvaluationFacts == null ? null : r.EvaluationFacts with { Outcomes = new(), Unmapped = new() },
        };
    }

    // ------------------------------------------------------------------ kritik anomaliler

    public const double FailCritical = 60;          // başarısızlık oranı (%) bunun üstünde: kritik
    public const double ParticipationCritical = 50;  // katılım (%) bunun altında: kritik
    public const double LowMean = 30;                // ortalama bunun altında: uyarı
    public const int MinStudents = 5;                // daha az katılımda oran kuralları uygulanmaz

    /// <summary>
    /// Sınav raporundaki kritik durumlar. Öğretim elemanına uyarı olarak, başkan/dekana tam liste olarak gösterilir.
    /// </summary>
    public static List<ReportAnomalyDto> Anomalies(ReportDto r)
    {
        var list = new List<ReportAnomalyDto>();
        var c = r.Class;
        if (c != null && c.Present >= MinStudents)
        {
            double fail = Math.Round(100 - c.PassRate, 1);
            if (fail > FailCritical)
                list.Add(new("Kritik", "BasarisizlikYuksek", $"Başarısızlık oranı %{fail:0.#}; eşik %{FailCritical:0}."));
        }
        if (c != null && c.Total >= MinStudents && c.ParticipationRate < ParticipationCritical)
            list.Add(new("Kritik", "KatilimDusuk", $"Sınava katılım %{c.ParticipationRate:0.#} ({c.Present}/{c.Total})."));
        if (r.Summary.Count >= MinStudents && r.Summary.Mean < LowMean)
            list.Add(new("Uyarı", "OrtalamaDusuk", $"Sınav ortalaması {r.Summary.Mean:0.##}."));
        if (r.Summary.Count >= 10 && r.Summary.StdDev < 2)
            list.Add(new("Uyarı", "DagilimDar", $"Puanların standart sapması {r.Summary.StdDev:0.##}; okuma ya da puanlama hatası olabilir."));
        var below = r.Outcomes.Where(o => o.Status == "Ok" && o.SuccessRate < r.OutcomeThreshold).Select(o => o.Code).ToList();
        if (below.Count > 0)
            list.Add(new(below.Count == r.Outcomes.Count(o => o.Status == "Ok") ? "Kritik" : "Uyarı", "CiktiEsikAlti",
                $"Eşiğin (%{r.OutcomeThreshold:0}) altında kalan çıktılar: {string.Join(", ", below)}."));
        var items = (r.AllBooklets ?? r.Booklets.FirstOrDefault())?.Items ?? new();
        var negative = items.Where(i => i.Status == "Tamam" && i.RPbis is < 0).Select(i => i.QuestionNo).ToList();
        if (negative.Count > 0)
            list.Add(new("Uyarı", "NegatifAyirtEdicilik", $"Madde-toplam korelasyonu negatif sorular: {string.Join(", ", negative)} (anahtar hatası olabilir)."));
        var weak = items.Count(IsProblematic);
        if (weak >= 3 && weak > negative.Count)
            list.Add(new("Uyarı", "SorunluSoru", $"{weak} soru madde analizinde sorunlu görünüyor."));
        return list;
    }
}
