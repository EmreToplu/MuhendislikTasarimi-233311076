using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [SINAV] Bir ana sınava (Vize / Final / Bütünleme) bağlı bileşenler: proje, ödev, uygulama, kısa sınav.
/// Her bileşen ana sınav notunun belli bir yüzdesini oluşturur; kalan yüzde sınavın kendisinden gelir:
///   birleşik not = sınav × (100 − Σ yüzde) / 100 + Σ (bileşen notu × yüzde / 100)
/// Bir ana sınava birden fazla bileşen (ör. 3 proje, 2 ödev, 1 kısa sınav) bağlanabilir.
/// </summary>
public static class ComponentMix
{
    public static bool IsComponent(ExamType t) => t is ExamType.Proje or ExamType.Odev or ExamType.Uygulama or ExamType.KisaSinav;
    public static bool IsMain(ExamType t) => t is ExamType.Vize or ExamType.Final or ExamType.Butunleme;

    /// <summary>Ana sınava bağlı bileşenler (sıra: tür, sıra no).</summary>
    public static List<Exam> ComponentsOf(Exam main, IEnumerable<Exam> all) =>
        all.Where(e => e.CourseId == main.CourseId && e.ParentType == main.Type && e.Id != main.Id)
            .OrderBy(e => e.Type).ThenBy(e => e.Sequence).ThenBy(e => e.Id).ToList();

    /// <summary>Ana sınav ve bağlı tüm bileşenleri tamamlandıysa dönem hesabına girebilir.</summary>
    public static bool IsReady(Exam main, IEnumerable<Exam> all) =>
        main.CompletedStep >= 5 && ComponentsOf(main, all).All(c => c.CompletedStep >= 5);

    /// <summary>Bir ana sınavdaki bileşen yüzdelerinin toplamı en fazla bu kadar olabilir (sınavın kendisine en az %1 kalır).</summary>
    public const double MaxTotalWeight = 99;

    /// <summary>
    /// Birleşik not. Ana sınavın öğrenci listesi esas alınır. Bileşende "girmedi" ya da kaydı olmayan öğrencinin o bileşeni 0 sayılır.
    /// Öğrenci yalnızca ana sınava ve tüm bileşenlere girmediyse "girmedi" (G) kalır.
    /// </summary>
    public static List<TermExamScore> Combine(IReadOnlyList<TermExamScore> main, IReadOnlyList<(double Weight, IReadOnlyList<TermExamScore> Scores)> components)
    {
        if (components.Count == 0) return main.ToList();
        double total = Math.Min(100, components.Sum(c => Math.Max(0, c.Weight)));
        var maps = components.Select(c => (W: Math.Max(0, c.Weight), Map: c.Scores.GroupBy(s => s.StudentNo).ToDictionary(g => g.Key, g => g.First()))).ToList();
        var result = new List<TermExamScore>(main.Count);
        foreach (var m in main)
        {
            double score = (m.Absent ? 0 : m.Score) * (100 - total) / 100.0;
            bool anyPresent = !m.Absent;
            foreach (var (w, map) in maps)
            {
                if (map.TryGetValue(m.StudentNo, out var c) && !c.Absent)
                {
                    score += c.Score * w / 100.0;
                    anyPresent = true;
                }
            }
            result.Add(new TermExamScore(m.StudentNo, m.FullName, Math.Round(score, 2), !anyPresent));
        }
        return result;
    }
}
