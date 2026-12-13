using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using F = SinavDegerlendirme.Api.Logic.ReportFormat;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>
/// [RAPOR] Rapor DTO'larını ReportDocument'a çevirir. Sayılar ReportService'in ekrana verdiği aynı ReportDto'dan
/// okunur (yeniden hesaplama yok); yalnızca ReportFormat ile biçimlendirilir (ekrandaki fmt ile aynı yuvarlama).
/// </summary>
public static class ReportBuilders
{
    public static string SemesterName(Semester s) => s switch { Semester.Guz => "Güz", Semester.Bahar => "Bahar", _ => "Yaz" };

    public static ReportHeader HeaderFor(string title, Course course, string instructors, string examType, DateTime date) => new(
        title, course.AcademicYear, SemesterName(course.Semester),
        string.IsNullOrWhiteSpace(course.Department) ? F.Missing : course.Department,
        $"{course.Code} — {course.Name}", string.IsNullOrWhiteSpace(instructors) ? F.Missing : instructors, examType, F.Date(date));

    private static string Q(string? s) => s ?? F.Missing;

    /// <summary>Ekrandaki sekmelerle aynı sıra: çok kitapçıkta önce "Tümü", sonra kitapçıklar.</summary>
    public static List<(string Title, BookletStatsDto Stats)> Sets(ReportDto r)
    {
        var list = new List<(string, BookletStatsDto)>();
        bool multi = r.Booklets.Count > 1;
        if (r.AllBooklets != null) list.Add(($"Tümü ({r.Booklets[0].Booklet} kitapçığı soru sırasıyla, tüm öğrenciler)", r.AllBooklets));
        foreach (var b in r.Booklets) list.Add((multi || b.Booklet.Length > 0 ? $"{b.Booklet} kitapçığı" : "Tüm öğrenciler", b));
        return list;
    }

    // ------------------------------------------------------------------ ortak bölümler

    private static KeyValueBlock Summary(ReportDto r)
    {
        var s = r.Summary;
        var c = r.Class;
        var items = new List<(string, string)>
        {
            ("Sınava katılan", $"{s.Count} / {s.Count + r.AbsentCount}"),
            ("Ortalama", F.Num(s.Mean)),
            ("Medyan", F.Num(s.Median)),
            ("Std. sapma", F.Num(s.StdDev)),
            ("Min / Max", $"{F.Num(s.Min)} / {F.Num(s.Max)}"),
        };
        if (c != null)
        {
            items.Insert(1, ("Katılım oranı", F.Percent(c.ParticipationRate)));
            items.Add(("Geçme eşiği", c.PassThreshold is { } t ? $"≥ {t}" : F.Missing));
            items.Add(("Geçen / Kalan", $"{c.PassCount} / {c.FailCount}"));
            items.Add(("Geçme oranı", F.Percent(c.PassRate)));
        }
        return new KeyValueBlock("Sınıf geneli özet", items);
    }

    private static IEnumerable<ReportBlock> LetterBlocks(ReportDto r)
    {
        var c = r.Class;
        if (c == null || c.Letters.Count == 0) yield break;
        yield return new TableBlock("Harf notu dağılımı (sınav puanına göre)", new[] { "Harf", "Puan aralığı", "Durum", "Öğrenci", "Oran" },
            c.Letters.Select(l => new Cell[] { l.Letter, $"{l.Min}–{l.Max}", l.Passing ? "Geçer" : "Kalır", new(l.Count.ToString(), l.Count), F.Percent(l.Rate) }).ToList(),
            new[] { false, false, false, true, true });
        yield return new BarChartBlock("Harf notu dağılımı grafiği",
            c.Letters.Select(l => new BarItem(l.Letter, l.Count, $"{l.Count} ({F.Percent(l.Rate)})", !l.Passing)).ToList(), c.Letters.Max(l => l.Count));
        yield return new ParagraphBlock(
            c.PassThreshold is { } t
                ? $"Geçme eşiği: aktif harf aralıklarında katsayısı 0'dan büyük en düşük harfin alt sınırı ({t}). Puan tam sayıya yuvarlanarak harf aralığıyla eşleştirilir."
                : "Aktif harf aralıklarında katsayısı 0'dan büyük harf bulunmadığı için geçme eşiği tanımlı değil.", Muted: true);
    }

    private static string ItemText(ItemStatDto? it, Func<ItemStatDto, string?> f) =>
        it == null ? F.Missing : it.Status == "Tamam" ? f(it) ?? F.Missing : it.Status;

    private static TableBlock QuestionTable(string title, ReportDto r, BookletStatsDto st)
    {
        bool mc = r.Exam.Method == ExamMethod.MultipleChoice;
        var items = (st.Items ?? new()).ToDictionary(i => i.QuestionNo);
        var rows = new List<Cell[]>();
        string[] cols;
        bool[] right;
        if (mc)
        {
            var letters = (r.ChoiceLetters.Length > 0 ? r.ChoiceLetters : "ABCDE").Select(ch => ch.ToString()).ToArray();
            cols = new[] { "Soru", "Doğru" }.Concat(letters).Concat(new[] { "Boş", "Doğru %", "Yanlış %", "p", "D", "r_pbis", "Güçlük", "Ayırt edicilik" }).ToArray();
            right = cols.Select((_, i) => i >= 2 && i < cols.Length - 2).ToArray();
            foreach (var q in st.Questions)
            {
                items.TryGetValue(q.QuestionNo, out var it);
                int n = q.Choices.Values.Sum();
                string Pct(string key) => n == 0 ? F.Missing : F.Num(100.0 * q.Choices.GetValueOrDefault(key) / n, 0);
                var row = new List<Cell> { q.QuestionNo.ToString(), q.CorrectAnswer }; // CorrectAnswer "Tümü" = iptal
                row.AddRange(letters.Select(l => (Cell)Pct(l)));
                row.Add(Pct("Boş"));
                row.Add(F.Num(q.CorrectRate, 1));
                row.Add(it?.WrongRate is { } w ? F.Num(w, 1) : F.Missing);
                row.Add(ItemText(it, i => F.Fixed2(i.P)));
                row.Add(ItemText(it, i => F.Fixed2(i.D)));
                row.Add(ItemText(it, i => F.Fixed2(i.RPbis)));
                row.Add(ItemText(it, i => i.PLabel));
                row.Add(ItemText(it, i => i.DLabel));
                rows.Add(row.ToArray());
            }
        }
        else
        {
            var dist = (st.OpenDist ?? new()).ToDictionary(d => d.QuestionNo);
            cols = new[] { "Soru", "Soru puanı", "Ortalama", "Std.", "0", "Kısmi", "Tam", "Başarı %", "p", "D", "r_pbis", "Güçlük", "Ayırt edicilik" };
            right = cols.Select((_, i) => i >= 1 && i < cols.Length - 2).ToArray();
            foreach (var q in st.Questions)
            {
                items.TryGetValue(q.QuestionNo, out var it);
                dist.TryGetValue(q.QuestionNo, out var d);
                rows.Add(new Cell[]
                {
                    q.QuestionNo.ToString(), F.Num(q.MaxPoints), F.Num(q.AverageScore), d == null ? F.Missing : F.Num(d.StdDev),
                    d == null ? F.Missing : d.Zero.ToString(), d == null ? F.Missing : d.Partial.ToString(), d == null ? F.Missing : d.Full.ToString(),
                    F.Num(q.CorrectRate, 1),
                    ItemText(it, i => F.Fixed2(i.P)), ItemText(it, i => F.Fixed2(i.D)), ItemText(it, i => F.Fixed2(i.RPbis)),
                    ItemText(it, i => i.PLabel), ItemText(it, i => i.DLabel),
                });
            }
        }
        return new TableBlock(title, cols, rows, right);
    }

    private static IEnumerable<ReportBlock> OutcomeBlocks(ReportDto r)
    {
        if (r.Outcomes.Count == 0) yield break;
        var extras = (r.OutcomeExtras ?? new()).GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.First()); // aynı kod iki sürümde olabilir
        yield return new TableBlock(null, new[] { "Çıktı", "Açıklama", "Sorular", "Ölçen soru", "Toplam puan", "Öğrenci", "Başarı %", "Durum" },
            r.Outcomes.Select(o =>
            {
                extras.TryGetValue(o.Code, out var x);
                return new Cell[]
                {
                    o.Code, o.Description, OutcomeQuestions(r, o),
                    x == null ? F.Missing : x.QuestionCount.ToString(), x == null ? F.Missing : F.Num(x.TotalPoints),
                    x == null ? F.Missing : x.StudentCount.ToString(), F.Num(o.SuccessRate, 1), x?.Status ?? F.Missing,
                };
            }).ToList(), new[] { false, false, false, true, true, true, true, false });
        yield return new ParagraphBlock("Sorular sütununda parantez içindeki sayı sorunun o çıktı için önceliğidir: 1 = en çok eşleşen çıktı, " +
            "2 = en çok uyuşan ikinci çıktı, 3 = diğer uyuşan çıktılar. Ağırlıklar öncelikten hesaplanır.", Muted: true);
        yield return new BarChartBlock("Öğrenme çıktısı başarısı (%)",
            r.Outcomes.Select(o => new BarItem(o.Code, o.SuccessRate, F.Percent(o.SuccessRate), o.SuccessRate < 40)).ToList(), 100);
    }

    /// <summary>[YZ] Soru listesi, parantez içinde öncelik: "1(1), 5(2), 9(3)"; çok kitapçıkta "A: 1(1), 5(2) · B: 3(1)".</summary>
    internal static string OutcomeQuestions(ReportDto r, OutcomeStatDto o) => OutcomeQuestions(r.Booklets.Count, o);

    internal static string OutcomeQuestions(int bookletCount, OutcomeStatDto o)
    {
        int[]? Pri(string b) => o.BookletPriorities != null && o.BookletPriorities.TryGetValue(b, out var p) ? p : null;
        if (bookletCount > 1 && o.BookletQuestions is { Count: > 0 })
            return string.Join("  ·  ", o.BookletQuestions.OrderBy(k => k.Key).Select(kv => $"{kv.Key}: {OutcomePriorities.QuestionList(kv.Value, Pri(kv.Key))}"));
        var first = o.BookletQuestions?.FirstOrDefault(kv => kv.Value.SequenceEqual(o.Questions)).Key;
        return OutcomePriorities.QuestionList(o.Questions, first == null ? null : Pri(first));
    }

    // ------------------------------------------------------------------ 1) Sınav raporu

    public static ReportDocument Exam(ReportDto r, ReportHeader header)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Sinav_Raporu" };
        var overview = new List<ReportBlock> { Summary(r) };
        doc.Add("Sınıf geneli analiz", overview.Concat(LetterBlocks(r)).ToArray());
        if (r.Histogram.Count > 0)
            doc.Add("Puan dağılımı", new BarChartBlock("Öğrencilerin puan aralıklarına dağılımı",
                r.Histogram.Select(h => new BarItem(h.Label, h.Count, h.Count.ToString())).ToList(), Math.Max(1, r.Histogram.Max(h => h.Count))));
        if (r.Anomalies is { Count: > 0 } an)
            doc.Add("Kritik anomali uyarıları", new TableBlock(null, new[] { "Düzey", "Uyarı" },
                an.Select(a => new Cell[] { a.Level, a.Message }).ToList(), new[] { false, false }));

        var qs = new List<ReportBlock>();
        foreach (var (title, st) in Sets(r))
            qs.Add(QuestionTable(title, r, st));
        qs.Add(new ParagraphBlock("p: güçlük indeksi (doğru oranı; açık uçluda ortalama/maksimum). D: ayırt edicilik (üst %27 − alt %27). " +
            "r_pbis: madde-toplam korelasyonu. Katılan öğrenci sayısı 20'nin altındaysa \"Yetersiz veri\"; iptal sorular analiz dışıdır. " +
            "p: ≥0,80 çok kolay, 0,60–0,79 kolay, 0,40–0,59 orta, 0,20–0,39 zor, <0,20 çok zor. D: ≥0,40 çok iyi, 0,30–0,39 iyi, 0,20–0,29 düzeltilmeli, <0,20 zayıf.", Muted: true));
        if (r.Viewer == "DepartmentHead")
            qs.Insert(0, new ParagraphBlock("Bölüm başkanlığı özeti: yalnızca madde analizinde sorunlu görünen sorular listelenir.", Muted: true));
        if (r.Booklets.Count > 0) doc.Add("Soru bazlı analiz", qs.ToArray());

        var oc = OutcomeBlocks(r).ToArray();
        if (oc.Length > 0) doc.Add("Öğrenme çıktısı başarısı", oc);

        if (r.Analysis is { } a)
            doc.Add("Genel değerlendirme", EvaluationBlocks(a, r.EvaluationFacts).ToArray());
        return doc;
    }

    /// <summary>
    /// [YZ] Genel değerlendirme (tasarım A): sistemin hesapladığı özet, hedefin altındaki çıktılar, en zor sorular ve uyarılar;
    /// ardından yapay zekânın (ya da öğretim elemanının) yorum ve iyileştirme metni + kaynak notu. PDF/Word'de çıktı tablosu
    /// üstteki bölümde olduğu için burada yalnızca hedefin altındaki çıktılar sayılır.
    /// </summary>
    public static List<ReportBlock> EvaluationBlocks(ExamAnalysisDto a, EvaluationFactsDto? f = null)
    {
        var blocks = new List<ReportBlock>();
        if (f != null)
        {
            var parts = new List<string> { $"Ortalama {F.Num(f.Mean, 2)}", $"Medyan {F.Num(f.Median, 2)}" };
            if (f.PassRate != null) parts.Add($"Geçme oranı {F.Percent(f.PassRate)}");
            if (f.OutcomesMeasured > 0) parts.Add($"Hedefe (%{F.Num(f.Threshold, 0)}) ulaşan çıktı {f.OutcomesReached}/{f.OutcomesMeasured}");
            blocks.Add(new ParagraphBlock(string.Join(" · ", parts)));
            // Çıktı satırları belgede hemen üstteki "Öğrenme çıktısı başarısı" bölümünde; burada tekrar edilmez
            var below = f.Outcomes.Where(o => o.Below).Select(o => $"{o.Code} ({F.Percent(o.Rate)})").ToList();
            if (below.Count > 0) blocks.Add(new ParagraphBlock("Hedefin altındaki çıktılar: " + string.Join(", ", below)));
            if (f.Hardest.Count > 0)
                blocks.Add(new ParagraphBlock("En zor sorular: " + string.Join(", ", f.Hardest.Select(q => $"S{q.No} ({F.Percent(q.Rate)})"))));
            if (f.Distractors.Count > 0)
                blocks.Add(new ParagraphBlock($"Yanlış şıkkın doğru şıktan çok seçildiği sorular: {EvaluationFacts.Questions(f.Distractors)}."));
            if (f.Unmapped.Count > 0)
                blocks.Add(new ParagraphBlock($"Uyarı: {EvaluationFacts.Questions(f.Unmapped)} hiçbir öğrenme çıktısıyla eşleştirilmemiş.", Muted: true));
        }
        var sec = a.Sections ?? new EvaluationSections(a.Summary, IyilestirmeOnerileri: a.Action);
        foreach (var (title, text) in sec.NonEmpty())
        {
            blocks.Add(new ParagraphBlock(title, Bold: true));
            blocks.Add(new ParagraphBlock(text));
        }
        blocks.Add(new ParagraphBlock(a.Source switch
        {
            "manual" => "Öğretim elemanının değerlendirmesidir.",
            "ai_edited" => "Yapay zekâ ile oluşturulmuş, öğretim elemanı tarafından düzenlenmiştir.",
            _ => a.Model != null ? $"{a.Model} ile oluşturulmuştur; öneri niteliğindedir." : "Yapay zekâ ile oluşturulmuştur; öneri niteliğindedir.",
        }, Muted: true));
        return blocks;
    }

    // ------------------------------------------------------------------ 2) Öğrenci performans raporu (toplu, kimlik gizli)

    public static ReportDocument Students(ReportDto r, ReportHeader header)
    {
        var doc = new ReportDocument
        {
            Header = header, Landscape = true, FileName = "Ogrenci_Performans_Raporu",
            Footnote = "Toplu raporda öğrenci kimlikleri gizlenmiştir: numaranın yalnızca ilk iki ve son iki hanesi, adın yalnızca baş harfleri gösterilir.",
        };
        doc.Add("Sınıf özeti", Summary(r));

        var codes = r.Outcomes.Select(o => o.Code).ToList();
        var byNo = r.Students.ToDictionary(s => s.StudentNo);
        string Who(string? no) => no != null && byNo.TryGetValue(no, out var s) ? $"{Masking.StudentNo(s.StudentNo)}  {Masking.Name(s.FullName)}" : F.Missing;

        if (r.Exemplars is { } ex && (ex.High != null || ex.Mid != null || ex.Low != null))
        {
            var rows = new List<Cell[]>();
            var groups = new (string Label, List<string> Nos)[]
            {
                ("Yüksek başarı (üst %27 medyanına en yakın)", ex.HighList ?? (ex.High != null ? new() { ex.High } : new())),
                ("Orta başarı (sınıf medyanına en yakın)", ex.MidList ?? (ex.Mid != null ? new() { ex.Mid } : new())),
                ("Düşük başarı (alt %27 medyanına en yakın)", ex.LowList ?? (ex.Low != null ? new() { ex.Low } : new())),
            };
            foreach (var (label, no) in groups.SelectMany(g => g.Nos.Select(n => (g.Label, (string?)n))))
            {
                if (no == null || !byNo.TryGetValue(no, out var s)) continue;
                var row = new List<Cell> { label, Who(no), F.Num(s.FinalScore), $"{s.Correct} / {s.Wrong} / {s.Blank}" };
                row.AddRange(codes.Select(c => (Cell)OutcomeRate(s, c)));
                rows.Add(row.ToArray());
            }
            doc.Add("Örnek kâğıtlar", new TableBlock(null, new[] { "Düzey", "Öğrenci", "Puan", "D / Y / B" }.Concat(codes).ToArray(), rows,
                new[] { false, false, true, true }.Concat(codes.Select(_ => true)).ToArray()));
        }

        var list = r.Students.Select(s =>
        {
            var row = new List<Cell>
            {
                Masking.StudentNo(s.StudentNo), Masking.Name(s.FullName), s.Booklet ?? "",
                s.Absent ? "—" : s.Correct.ToString(), s.Absent ? "—" : s.Wrong.ToString(), s.Absent ? "—" : s.Blank.ToString(),
                s.Absent ? "G" : F.Num(s.FinalScore),
            };
            row.AddRange(codes.Select(c => (Cell)(s.Absent ? "—" : OutcomeRate(s, c))));
            return row.ToArray();
        }).ToList();
        var cols = new[] { "Öğrenci no", "Ad", "Kitapçık", "Doğru", "Yanlış", "Boş", "Puan" }.Concat(codes.Select(c => $"{c} %")).ToArray();
        doc.Add("Öğrenci listesi", new TableBlock("Öğrenci başarısı ve öğrenme çıktısı başarıları (ilgili sorulardan alınan puan / maksimum)", cols, list,
            cols.Select((_, i) => i >= 3).ToArray()));
        return doc;
    }

    private static string OutcomeRate(ReportStudentDto s, string code) =>
        s.OutcomeScores?.FirstOrDefault(o => o.Code == code) is { } o ? F.Num(o.Rate, 1) : F.Missing;

    // ------------------------------------------------------------------ 3) Ders öğrenme çıktısı raporu

    public static ReportDocument Outcomes(ReportDto r, ReportHeader header)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Ogrenme_Ciktisi_Raporu" };
        var blocks = OutcomeBlocks(r).ToList();
        if (blocks.Count == 0) blocks.Add(new ParagraphBlock("Bu sınavda sorular henüz hiçbir öğrenme çıktısıyla eşleştirilmemiştir."));
        doc.Add("Öğrenme çıktısı başarısı", blocks.ToArray());

        if (r.Unmeasured is { Count: > 0 } un)
            doc.Add("Ölçülmeyen çıktılar", new TableBlock("Bu sınavda hiçbir soru ile ölçülmeyen ders çıktıları", new[] { "Çıktı", "Açıklama", "Durum" },
                un.Select(u => new Cell[] { u.Code, u.Description, "Ölçülmedi" }).ToList()));

        doc.Add("Başarının hesaplanması",
            new ParagraphBlock("Her çıktının başarısı, çıktıyı ölçen soruların doğru cevaplanma oranlarının ortalamasıdır; çok kitapçıkta her kitapçık kendi " +
                               "soru–çıktı eşleştirmesiyle değerlendirilir ve kitapçıklar öğrenci sayısıyla ağırlıklandırılır. Bir soru birden fazla çıktıyla ilişkilendirilmişse her çıktıda ayrı sayılır. " +
                               "\"Sorular\" sütunu başarının hangi sorulardan hesaplandığını gösterir.", Muted: true));
        return doc;
    }

    // ------------------------------------------------------------------ 4) İyileştirme raporu (ders düzeyi)

    public record ExamAiText(string ExamLabel, ExamAnalysisDto? Analysis);

    public static ReportDocument Improvement(IReadOnlyList<ExamAiText> exams, IReadOnlyList<ImprovementActionDto> actions, ReportHeader header)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Iyilestirme_Raporu" };

        var ai = new List<ReportBlock>();
        foreach (var e in exams)
        {
            ai.Add(new ParagraphBlock(e.ExamLabel, Bold: true));
            if (e.Analysis is { } a)
            {
                ai.AddRange(EvaluationBlocks(a));
            }
            else ai.Add(new ParagraphBlock("Bu sınav için henüz yapay zekâ değerlendirmesi oluşturulmamıştır.", Muted: true));
        }
        if (ai.Count == 0) ai.Add(new ParagraphBlock("Tamamlanmış sınav bulunmamaktadır.", Muted: true));
        doc.Add("Sınav değerlendirmeleri", ai.ToArray());

        string StatusName(ImprovementStatus s) => s switch { ImprovementStatus.Planned => "Planlandı", ImprovementStatus.Applied => "Uygulandı", _ => "Değerlendirildi" };
        doc.Add("Sürekli iyileştirme kayıtları",
            actions.Count == 0
                ? new ReportBlock[] { new ParagraphBlock("Bu ders kodu için kayıtlı iyileştirme önlemi bulunmamaktadır.", Muted: true) }
                : new ReportBlock[]
                {
                    new TableBlock(null, new[] { "Dönem", "Çıktı", "Sorun", "Alınan önlem", "Karar", "Durum", "Başlangıç %", "Takip %", "Etki" },
                        actions.Select(a => new Cell[]
                        {
                            $"{a.AcademicYear} {SemesterName(a.Semester)}", a.OutcomeCode ?? "—", a.Problem, a.Action,
                            $"{a.DecidedBy} · {F.Date(a.DecidedAt)}", StatusName(a.Status),
                            a.BaselineRate is { } b ? F.Num(b, 1) : "—", a.FollowUpRate is { } f ? F.Num(f, 1) : "—",
                            string.IsNullOrWhiteSpace(a.EffectNote) ? "—" : a.EffectNote,
                        }).ToList(), new[] { false, false, false, false, false, false, true, true, false }),
                });
        return doc;
    }
}
