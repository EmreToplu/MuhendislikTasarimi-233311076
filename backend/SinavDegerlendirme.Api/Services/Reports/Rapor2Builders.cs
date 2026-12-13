using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using F = SinavDegerlendirme.Api.Logic.ReportFormat;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>
/// [RAPOR2] Dönem değerlendirme, önceki dönemlerle karşılaştırma, bölüm ve fakülte raporlarını ReportDocument'a çevirir.
/// Tüm değerler ekrana giden DTO'dan okunur; yalnızca ReportFormat ile biçimlendirilir (ekrandaki fmt ile aynı yuvarlama).
/// </summary>
public static class Rapor2Builders
{
    private static string Sem(Semester? s) => s == null ? "Tüm dönemler" : ReportBuilders.SemesterName(s.Value);
    private static string YearText(string year) => year == "all" ? "Tüm yıllar" : year;

    // ------------------------------------------------------------------ dönem değerlendirme raporu

    public static ReportHeader TermHeader(TermReportDto r) => new("Dönem Değerlendirme Raporu", r.AcademicYear, ReportBuilders.SemesterName(r.Semester),
        string.IsNullOrWhiteSpace(r.Department) ? F.Missing : r.Department, $"{r.CourseCode} — {r.CourseName}",
        string.IsNullOrWhiteSpace(r.Instructors) ? F.Missing : r.Instructors, "Dönem sonu (birleşik)", F.Date(r.ReportDate));

    private static string StatusText(string status) => status switch
    {
        nameof(OutcomeStatus.NotMeasured) => "Ölçülmedi",
        nameof(OutcomeStatus.InsufficientData) => "Yetersiz veri",
        "Ok" => "Ölçüldü",
        _ => status,
    };

    private static string ScoreText(double? v, bool absent, bool registered = true)
        => !registered ? F.Missing : absent ? "G" : F.Num(v);

    public static ReportDocument Term(TermReportDto r, ReportHeader header)
    {
        var t = r.Term;
        var s = r.Summary;
        var doc = new ReportDocument
        {
            Header = header, Landscape = true, FileName = "Donem_Degerlendirme_Raporu",
            Footnote = "Toplu raporda öğrenci kimlikleri gizlenmiştir: numaranın yalnızca ilk iki ve son iki hanesi, adın yalnızca baş harfleri gösterilir.",
        };
        var comps = t.Components is { Count: > 0 } ? t.Components
            : new List<TermComponentDto> { new("Vize", "Vize", t.MidtermWeight), new("Final", "Final", t.FinalWeight) };
        var failing = t.Ranges.Where(x => x.Coefficient <= 0).Select(x => x.Letter).ToHashSet();
        string Pct(int n) => s.Graded == 0 ? F.Missing : "%" + F.Num(100.0 * n / s.Graded, 0);

        // 1) özet
        var status = t.Finalized
            ? $"Kesinleşti ({(t.FinalizedAt is { } at ? at.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "")}{(string.IsNullOrWhiteSpace(t.FinalizedBy) ? "" : " · " + t.FinalizedBy)}) — sonuçlar kayıtlı değerlerden okunur"
            : "Kesinleşmedi (canlı hesap)";
        var summary = new List<(string, string)>
        {
            ("Durum", status),
            ("Toplam öğrenci", s.Total.ToString()),
            ("Harf notu verilen", s.Graded.ToString()),
            ("Sınıf ortalaması (dönem puanı)", F.Num(s.Average)),
            ("En düşük / en yüksek", $"{(s.Min is { } mn ? mn.ToString() : F.Missing)} / {(s.Max is { } mx ? mx.ToString() : F.Missing)}"),
            ("Dersi geçen", $"{s.Passed} ({Pct(s.Passed)})"),
            ("Dersten kalan", $"{s.Failed} ({Pct(s.Failed)})"),
            ("Geçme oranı", F.Percent(s.PassRate)),
            ("Tamamlanan sınav", $"{r.CompletedExamCount} / {r.ExamCount}"),
        };
        var summaryBlocks = new List<ReportBlock> { new KeyValueBlock("Dönem sonucu", summary) };
        if (t.Finalized && t.Stale)
            summaryBlocks.Add(new ParagraphBlock($"Kesinleştirmeden sonra {t.StaleCount} öğrencinin notu değişti; bu rapor kesinleşmiş (kayıtlı) sonuçları gösterir.", Muted: true));
        doc.Add("Dönem sonucu özeti", summaryBlocks.ToArray());

        // 2) plan
        var planBlocks = new List<ReportBlock>
        {
            new TableBlock(null, new[] { "Bileşen", "Ağırlık (%)" }, comps.Select(c => new Cell[] { c.Label, new(F.Num(c.Weight), c.Weight) }).ToList(), new[] { false, true }),
        };
        if (comps.Any(c => c.Key == "Final"))
            planBlocks.Add(new ParagraphBlock(t.MakeupRule == MakeupRule.MakeupReplacesFinal
                ? "Bütünleme kuralı: bütünlemeye giren öğrencide bütünleme notu esas alınır."
                : "Bütünleme kuralı: final ve bütünlemeden yüksek olan not alınır.", Muted: true));
        planBlocks.Add(new ParagraphBlock(t.CustomPlan ? "Derse özel değerlendirme planı uygulanmıştır." : "Dönemin geçerli kural sürümündeki varsayılan plan uygulanmıştır.", Muted: true));
        doc.Add("Değerlendirme planı", planBlocks.ToArray());

        // 3) harf dağılımı
        // [RAPOR] Başkan/dekan bakışında öğrenci satırları gelmez; dağılım harf sayılarından kurulur
        var dist = t.Rows.Count > 0 || t.LetterCounts.Count == 0
            ? Rapor2Logic.LetterDistribution(t.Rows, TermReportService.ToRanges(t.Ranges))
            : t.Ranges.OrderByDescending(x => x.Min).Select(x =>
            {
                int n = t.LetterCounts.FirstOrDefault(l => l.Letter == x.Letter)?.Count ?? 0;
                return (Letter: x.Letter, Count: n, Rate: s.Graded == 0 ? 0.0 : Math.Round(100.0 * n / s.Graded, 1, MidpointRounding.AwayFromZero), Failing: x.Coefficient <= 0);
            }).ToList();
        var rangeByLetter = t.Ranges.ToDictionary(x => x.Letter);
        doc.Add("Harf notu dağılımı",
            new TableBlock(null, new[] { "Harf", "Puan aralığı", "Durum", "Öğrenci", "Oran" },
                dist.Select(l => new Cell[] { l.Letter, $"{rangeByLetter[l.Letter].Min}–{rangeByLetter[l.Letter].Max}", l.Failing ? "Kalır" : "Geçer", new(l.Count.ToString(), l.Count), F.Percent(l.Rate) }).ToList(),
                new[] { false, false, false, true, true }),
            new BarChartBlock("Harf notu dağılımı grafiği", dist.Select(l => new BarItem(l.Letter, l.Count, $"{l.Count} ({F.Percent(l.Rate)})", l.Failing)).ToList(),
                Math.Max(1, dist.Count == 0 ? 1 : dist.Max(l => l.Count))),
            new ParagraphBlock("Geçme/kalma, harf aralıklarında katsayısı 0 olan harfin kalma sayılmasına göre belirlenir.", Muted: true));

        // 4) birleşik sonuçlar (maskeli)
        bool makeupCol = t.HasMakeup && comps.Any(c => c.Key == "Final");
        var cols = new List<string> { "Öğrenci no", "Ad" };
        cols.AddRange(comps.Select(c => $"{c.Label} (%{F.Num(c.Weight)})"));
        if (makeupCol) cols.Add("Bütünleme");
        cols.AddRange(new[] { "Dönem puanı", "Harf", "Durum" });
        var rows = t.Rows.Select(x =>
        {
            var row = new List<Cell> { Masking.StudentNo(x.StudentNo), Masking.Name(x.FullName) };
            foreach (var c in comps)
            {
                if (x.Components != null && x.Components.TryGetValue(c.Key, out var tc)) row.Add(ScoreText(tc.Score, tc.Absent, tc.Registered));
                else row.Add(c.Key == "Vize" ? ScoreText(x.Midterm, x.MidtermAbsent) : c.Key == "Final" ? ScoreText(x.Final, x.FinalAbsent) : F.Missing);
            }
            if (makeupCol) row.Add(ScoreText(x.Makeup, x.MakeupAbsent, x.Makeup != null || x.MakeupAbsent) + (x.UsedMakeup ? " (esas)" : ""));
            row.Add(x.TermScore is { } ts ? new Cell(F.Num(ts, 0), ts) : F.Missing);
            row.Add(x.Letter ?? F.Missing);
            row.Add(x.TermScore == null || x.Letter == null ? F.Missing : failing.Contains(x.Letter) ? "Kaldı" : "Geçti");
            return row.ToArray();
        }).ToList();
        int firstNum = 2;
        if (r.Viewer == "Writer") doc.Add("Birleşik sonuçlar", new TableBlock("Dersin değerlendirme planına göre birleşik sonuçlar (G: sınava girmedi)", cols.ToArray(), rows,
            cols.Select((_, i) => i >= firstNum && i < cols.Count - 2).ToArray()));

        // 5) dönem sonu çıktı başarısı
        var ocBlocks = new List<ReportBlock>();
        if (r.Viewer == "Dean")
            ocBlocks.Add(new ParagraphBlock("Ders öğrenme çıktısı ayrıntısı dekanlık bakışında gösterilmez; özet fakülte raporundadır.", Muted: true));
        else if (r.Outcomes.Count == 0)
            ocBlocks.Add(new ParagraphBlock("Bu ders için tanımlı öğrenme çıktısı ya da çıktı eşleştirmesi bulunmamaktadır.", Muted: true));
        else
        {
            ocBlocks.Add(new TableBlock(null, new[] { "Çıktı", "Açıklama", "Sürüm", "Ölçen sınav", "Ölçen soru", "Toplam puan", "Öğrenci", "Başarı %", "Durum" },
                r.Outcomes.Select(o =>
                {
                    bool m = o.Status != nameof(OutcomeStatus.NotMeasured);
                    return new Cell[]
                    {
                        o.Code, o.Description, $"s{o.Version}", m ? o.ExamCount.ToString() : F.Missing, m ? o.MeasuringQuestions.ToString() : F.Missing,
                        m ? F.Num(o.TotalPoints) : F.Missing, m ? o.RelatedStudents.ToString() : F.Missing, F.Num(o.Rate, 1),
                        StatusText(o.Status) + (o.BelowThreshold ? " (hedefin altında)" : ""),
                    };
                }).ToList(), new[] { false, false, false, true, true, true, true, true, false }, new[] { 7, 40, 7, 9, 9, 10, 9, 9, 16 }));
            var bars = r.Outcomes.Where(o => o.Status != nameof(OutcomeStatus.NotMeasured) && o.Rate != null)
                .Select(o => new BarItem(o.Code, o.Rate!.Value, F.Percent(o.Rate), o.Rate < r.OutcomeThreshold)).ToList();
            if (bars.Count > 0) ocBlocks.Add(new BarChartBlock("Dönem sonu öğrenme çıktısı başarısı (%)", bars, 100));
            ocBlocks.Add(new ParagraphBlock(
                $"Dönem sonu çıktı başarısı, dersin tamamlanmış sınavlarındaki çıktı başarılarının çıktıyı ölçen toplam puanla ağırlıklı birleşimidir: Σ(puan × başarı) / Σ puan. " +
                $"Başarı hedefi %{F.Num(r.OutcomeThreshold, 1)}; ilişkili öğrenci sayısı 5'ten azsa \"Yetersiz veri\" (hedefin altındakiler sayımına katılmaz), hiç ölçülmeyen çıktı \"Ölçülmedi\" olarak işaretlenir." +
                (r.OutcomesFromSnapshot ? " Değerler dönem notları kesinleştirildiği andaki kayıttan okunmuştur." : ""), Muted: true));
        }
        doc.Add("Dönem sonu öğrenme çıktısı başarısı", ocBlocks.ToArray());

        // 6) karşılaştırma
        doc.Add("Önceki dönemlerle karşılaştırma", ComparisonBlocks(r.Comparison).ToArray());
        return doc;
    }

    // ------------------------------------------------------------------ karşılaştırma

    public static IEnumerable<ReportBlock> ComparisonBlocks(ComparisonDto c)
    {
        if (c.Terms.Count < 2)
        {
            yield return new ParagraphBlock("Aynı ders kodunun, görüntüleme yetkinizin bulunduğu ve değerlendirmesi olan önceki dönemi yoktur.", Muted: true);
            yield break;
        }
        string Label(ComparisonTermDto t) => t.IsCurrent ? $"{t.Label} (bu dönem)" : t.Label;
        var cols = new[] { "Gösterge" }.Concat(c.Terms.Select(Label)).ToArray();
        var right = cols.Select((_, i) => i > 0).ToArray();

        yield return new TableBlock("Dönem özeti", cols, new List<Cell[]>
        {
            new[] { (Cell)"Harf notu verilen öğrenci" }.Concat(c.Terms.Select(t => (Cell)(t.Average == null && t.Students == 0 ? F.Missing : t.Students.ToString()))).ToArray(),
            new[] { (Cell)"Ortalama (dönem puanı)" }.Concat(c.Terms.Select(t => (Cell)F.Num(t.Average))).ToArray(),
            new[] { (Cell)"Geçme oranı" }.Concat(c.Terms.Select(t => (Cell)F.Percent(t.PassRate))).ToArray(),
        }, right);

        if (c.LetterOrder.Count > 0)
            yield return new TableBlock("Harf notu dağılımı (öğrenci sayısı ve oran)", new[] { "Harf" }.Concat(c.Terms.Select(Label)).ToArray(),
                c.LetterOrder.Select(l => new[] { (Cell)l }.Concat(c.Terms.Select(t =>
                {
                    var x = t.Letters.FirstOrDefault(y => y.Letter == l);
                    return (Cell)(x == null ? F.Missing : $"{x.Count} ({F.Percent(x.Rate)})");
                })).ToArray()).ToList(), right);

        if (c.Outcomes.Count > 0)
        {
            yield return new TableBlock("Öğrenme çıktısı başarıları (%)", new[] { "Çıktı", "Açıklama" }.Concat(c.Terms.Select(Label)).Concat(new[] { "Not" }).ToArray(),
                c.Outcomes.Select(o => new[] { (Cell)o.Code, (Cell)o.Description }
                    .Concat(o.Cells.Select(x => (Cell)CellText(x)))
                    .Concat(new[] { (Cell)(o.Changed ? string.Join("; ", o.ChangeNotes) : "") }).ToArray()).ToList(),
                new[] { false, false }.Concat(c.Terms.Select(_ => true)).Concat(new[] { false }).ToArray());
            foreach (var ch in c.Changes)
                yield return new ParagraphBlock($"{ch.Note}: {ch.FromTerm} → {ch.ToTerm}" +
                    (ch.ToValidFrom is { } vf ? $"; yeni sürümün yürürlük tarihi {F.Date(vf.ToLocalTime())}" : "") +
                    ". Bu çıktının dönemler arası kıyaslaması dikkatle yorumlanmalıdır.", Bold: true);
        }

        var avgBars = c.Terms.Where(t => t.Average != null).Select(t => new BarItem(Label(t), t.Average!.Value, F.Num(t.Average))).ToList();
        if (avgBars.Count > 0) yield return new BarChartBlock("Dönem puanı ortalaması", avgBars, 100);
        var passBars = c.Terms.Where(t => t.PassRate != null).Select(t => new BarItem(Label(t), t.PassRate!.Value, F.Percent(t.PassRate))).ToList();
        if (passBars.Count > 0) yield return new BarChartBlock("Geçme oranı (%)", passBars, 100);
    }

    private static string CellText(ComparisonCellDto x) => x.Status switch
    {
        "Yok" => F.Missing,
        nameof(OutcomeStatus.NotMeasured) => "Ölçülmedi",
        nameof(OutcomeStatus.InsufficientData) => $"{F.Num(x.Rate, 1)} (yetersiz veri)",
        _ => F.Num(x.Rate, 1),
    };

    // ------------------------------------------------------------------ bölüm / fakülte raporu

    private static string[] OrgColumns(bool withDept) => new[] { "Ders", "Dönem", "Öğretim elemanı", "Sınav (tamam / toplam)", "Öğrenci", "Ortalama", "Geçme oranı",
        "Çıktılara ulaşma ort.", "Hedefe ulaşmayan çıktı", "İyileştirme önlemi" };

    private static readonly bool[] OrgRight = { false, false, false, true, true, true, true, true, true, true };
    private static readonly int[] OrgWeights = { 30, 11, 28, 11, 10, 10, 10, 12, 10, 12 };

    private static Cell[] OrgRow(OrgCourseRowDto c) => new Cell[]
    {
        $"{c.Code} — {c.Name}", $"{c.AcademicYear} {ReportBuilders.SemesterName(c.Semester)}", string.IsNullOrWhiteSpace(c.Instructors) ? F.Missing : c.Instructors,
        $"{c.CompletedExamCount} / {c.ExamCount}", c.TermAvailable ? c.Students.ToString() : F.Missing, F.Num(c.Average), F.Percent(c.PassRate),
        c.MeasuredOutcomes == 0 ? F.Missing : F.Percent(c.OutcomeAverage), c.MeasuredOutcomes == 0 ? F.Missing : c.BelowThreshold.ToString(), c.Improvements.ToString(),
    };

    private static Cell[] OrgTotalRow(string label, OrgTotalsDto t) => new Cell[]
    {
        label, "", "", $"{t.CompletedCourseCount} / {t.CourseCount} ders tamam", t.Students.ToString(), F.Num(t.Average), F.Percent(t.PassRate),
        F.Percent(t.OutcomeAverage), t.BelowThreshold.ToString(), t.Improvements.ToString(),
    };

    private static KeyValueBlock TotalsBlock(string title, OrgTotalsDto t) => new(title, new List<(string, string)>
    {
        ("Ders sayısı", t.CourseCount.ToString()),
        ("Tüm sınavları tamamlanan ders", $"{t.CompletedCourseCount} / {t.CourseCount}"),
        ("Harf notu verilen öğrenci", t.Students.ToString()),
        ("Ortalama (öğrenci sayısıyla ağırlıklı)", F.Num(t.Average)),
        ("Geçme oranı", F.Percent(t.PassRate)),
        ("Öğrenme çıktılarına ulaşma oranı (ortalama)", F.Percent(t.OutcomeAverage)),
        ("Hedefe ulaşmayan öğrenme çıktısı sayısı", t.BelowThreshold.ToString()),
        ("İyileştirme önlemi sayısı", t.Improvements.ToString()),
    });

    private const string OrgNote = "Ortalama ve geçme oranı, dönem değerlendirmesi açılmış (planın bileşenleri tamamlanmış) derslerin harf notu verilen öğrencilerinden hesaplanır; " +
        "kesinleşmiş derslerde kayıtlı değerler kullanılır. Öğrenme çıktılarına ulaşma oranı: öğrencilerin, bir öğrenme çıktısıyla eşleştirilen sorulardan aldığı puanın bu soruların toplam puanına oranı (çıktıların ortalaması). " +
        "Hedefe ulaşmayan çıktı: bu oranı dersin başarı hedefinin altında kalan öğrenme çıktısı sayısı (kalan öğrenci sayısı değildir).";

    public static ReportHeader DepartmentHeader(DepartmentReportDto r) => new("Bölüm Raporu", YearText(r.Year), Sem(r.Semester), r.DepartmentName, r.DepartmentName,
        F.Missing, "Tüm dersler", F.Date(r.ReportDate), new List<(string, string)>
        {
            ("Akademik yıl", YearText(r.Year)), ("Dönem", Sem(r.Semester)), ("Fakülte", string.IsNullOrWhiteSpace(r.FacultyName) ? F.Missing : r.FacultyName),
            ("Bölüm", r.DepartmentName), ("Rapor tarihi", F.Date(r.ReportDate)),
        });

    public static ReportDocument Department(DepartmentReportDto r, ReportHeader header)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Bolum_Raporu" };
        doc.Add("Bölüm geneli", TotalsBlock("Toplamlar", r.Totals));
        doc.Add("Ders özetleri",
            r.Courses.Count == 0
                ? new ReportBlock[] { new ParagraphBlock("Seçilen yıl ve dönemde bölümde ders bulunmamaktadır.", Muted: true) }
                : new ReportBlock[] { new TableBlock(null, OrgColumns(false), r.Courses.Select(OrgRow).Append(OrgTotalRow("Bölüm toplamı", r.Totals)).ToList(), OrgRight, OrgWeights) });
        doc.Add("Açıklama", new ParagraphBlock(OrgNote, Muted: true));
        return doc;
    }

    public static ReportHeader FacultyHeader(FacultyReportDto r) => new("Fakülte Raporu", YearText(r.Year), Sem(r.Semester), F.Missing, r.FacultyName,
        F.Missing, "Tüm dersler", F.Date(r.ReportDate), new List<(string, string)>
        {
            ("Akademik yıl", YearText(r.Year)), ("Dönem", Sem(r.Semester)), ("Fakülte", r.FacultyName), ("Rapor tarihi", F.Date(r.ReportDate)),
        });

    public static ReportDocument Faculty(FacultyReportDto r, ReportHeader header)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Fakulte_Raporu" };
        doc.Add("Fakülte geneli", TotalsBlock("Toplamlar", r.Totals));
        doc.Add("Bölümlere göre özet", new TableBlock(null,
            new[] { "Bölüm", "Bölüm başkanı", "Ders", "Tüm sınavı tamam ders", "Öğrenci", "Ortalama", "Geçme oranı", "Çıktılara ulaşma ort.", "Hedefe ulaşmayan çıktı", "İyileştirme önlemi" },
            r.Departments.Select(d => new Cell[]
            {
                d.DepartmentName, d.HeadName ?? F.Missing, d.Totals.CourseCount.ToString(), d.Totals.CompletedCourseCount.ToString(), d.Totals.Students.ToString(),
                F.Num(d.Totals.Average), F.Percent(d.Totals.PassRate), F.Percent(d.Totals.OutcomeAverage), d.Totals.BelowThreshold.ToString(), d.Totals.Improvements.ToString(),
            }).ToList(), new[] { false, false, true, true, true, true, true, true, true, true }, new[] { 26, 22, 7, 12, 10, 10, 10, 12, 10, 12 }));
        foreach (var d in r.Departments.Where(d => d.Courses.Count > 0))
            doc.Add($"{d.DepartmentName} — ders özetleri",
                new TableBlock(null, OrgColumns(false), d.Courses.Select(OrgRow).Append(OrgTotalRow("Bölüm toplamı", d.Totals)).ToList(), OrgRight, OrgWeights));
        doc.Add("Açıklama", new ParagraphBlock(OrgNote, Muted: true));
        return doc;
    }
}
