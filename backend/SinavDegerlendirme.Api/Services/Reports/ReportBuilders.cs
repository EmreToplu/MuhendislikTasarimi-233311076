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

    /// <summary>İmza alanındaki adlar: başlıktaki öğretim elemanları (virgülle ayrılmış) ayrı ayrı.</summary>
    private static List<string> Preparers(ReportHeader h)
        => h.Instructor == F.Missing ? new() { "Öğretim elemanı" } : h.Instructor.Split(", ", StringSplitOptions.RemoveEmptyEntries).ToList();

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
    // [RAPOR] 13.12.2026 düzeni: kimlik → yönetici özeti (ilk sayfa) → dağılım → uyarılar → madde analizi → çeldiriciler
    // → çıktı özeti → öğretim elemanının değerlendirmesi ve imza; ekler: bütün soruların şık dağılımı, yöntem notları.
    // Öğrenci adı ya da numarası bu raporda geçmez.

    private const string ItemMethodNote = "p: güçlük indeksi (doğru oranı; açık uçluda ortalama/maksimum). D: ayırt edicilik (üst %27 − alt %27). " +
        "r_pbis: madde-toplam korelasyonu. Katılan öğrenci sayısı 20'nin altındaysa \"Yetersiz veri\"; iptal sorular analiz dışıdır. " +
        "p: ≥0,80 çok kolay, 0,60–0,79 kolay, 0,40–0,59 orta, 0,20–0,39 zor, <0,20 çok zor. D: ≥0,40 çok iyi, 0,30–0,39 iyi, 0,20–0,29 düzeltilmeli, <0,20 zayıf. " +
        "Sorunlu soru: ayırt edicilik zayıf ya da düzeltilmeli, çok zor ya da madde-toplam korelasyonu negatif.";

    private const string OutcomeMethodNote = "Çıktı başarısı = Σ(soru puanı × ağırlık × soru başarı oranı) / Σ(soru puanı × ağırlık). Ağırlık sorudaki öncelikten gelir: " +
        "yalnız 1. öncelik 1,0; 1+2: 0,6/0,4; 1+3: 0,7/0,3; 1+2+3: 0,5/0,3/0,2. Çok kitapçıkta her kitapçık kendi eşleştirmesiyle hesaplanır, " +
        "kitapçıklar öğrenci sayısıyla ağırlıklandırılır. \"Sorular\" sütununda parantez içindeki sayı sorunun o çıktı için önceliğidir.";

    private static KeyValueBlock ExamIdentity(ReportDto r)
    {
        var e = r.Exam;
        var method = e.Method switch { ExamMethod.MultipleChoice => "Çoktan seçmeli", ExamMethod.OpenEnded => "Açık uçlu", _ => "Karma" };
        var items = new List<(string, string)>
        {
            ("Sınav yöntemi", method), ("Soru sayısı", e.QuestionCount.ToString()), ("Toplam puan", F.Num(e.TotalPoints)),
            ("Kitapçık", e.BookletCount <= 1 ? "Tek kitapçık" : $"{e.BookletCount} kitapçık"),
            ("Sınava giren / kayıtlı", $"{r.Summary.Count} / {r.Summary.Count + r.AbsentCount}"),
        };
        return new KeyValueBlock(null, items);
    }

    /// <summary>Yönetici özeti göstergeleri (ilk sayfa): katılım, ortalama, medyan, std. sapma, geçme oranı, hedefe ulaşan çıktı.</summary>
    private static KeyValueBlock Indicators(ReportDto r)
    {
        var s = r.Summary;
        var f = r.EvaluationFacts;
        var items = new List<(string, string)>
        {
            ("Katılım", r.Class != null ? F.Percent(r.Class.ParticipationRate) : $"{s.Count} / {s.Count + r.AbsentCount}"),
            ("Ortalama", F.Num(s.Mean)), ("Medyan", F.Num(s.Median)), ("Std. sapma", F.Num(s.StdDev)),
            ("Geçme oranı", r.Class != null ? F.Percent(r.Class.PassRate) : F.Missing),
            ("Hedefe ulaşan çıktı", f is { OutcomesMeasured: > 0 } ? $"{f.OutcomesReached} / {f.OutcomesMeasured} (hedef %{F.Num(f.Threshold, 0)})" : F.Missing),
        };
        return new KeyValueBlock(null, items);
    }

    private static TableBlock ItemTable(string title, ReportDto r, BookletStatsDto st)
    {
        bool mc = r.Exam.Method != ExamMethod.OpenEnded;
        var items = (st.Items ?? new()).ToDictionary(i => i.QuestionNo);
        var rows = new List<Cell[]>();
        foreach (var q in st.Questions)
        {
            items.TryGetValue(q.QuestionNo, out var it);
            bool voided = mc && EvaluationFacts.IsVoided(q);
            bool bad = it != null && ReportAccess.IsProblematic(it);
            rows.Add(new Cell[]
            {
                $"S{q.QuestionNo}", mc ? (voided ? "İptal" : q.CorrectAnswer) : F.Num(q.MaxPoints),
                new(F.Num(q.CorrectRate, 1), q.CorrectRate),
                ItemText(it, i => F.Fixed2(i.P)), ItemText(it, i => F.Fixed2(i.D)), ItemText(it, i => F.Fixed2(i.RPbis)),
                ItemText(it, i => i.PLabel), ItemText(it, i => i.DLabel),
                voided ? new Cell("Analiz dışı") : bad ? new Cell("Sorunlu", Tone: CellTone.Low) : it?.Status == "Tamam" ? new Cell("Uygun", Tone: CellTone.Ok) : new Cell(it?.Status ?? F.Missing),
            });
        }
        return new TableBlock(title, new[] { "Soru", mc ? "Doğru cevap" : "Soru puanı", mc ? "Doğru %" : "Başarı %", "p", "D", "r_pbis", "Güçlük", "Ayırt edicilik", "Durum" },
            rows, new[] { false, false, true, true, true, true, false, false, false }, new[] { 2, 3, 3, 2, 2, 2, 3, 3, 3 });
    }

    /// <summary>Çeldirici analizi: yalnızca yanlış bir şıkkın doğru şıktan çok seçildiği sorular.</summary>
    private static IEnumerable<ReportBlock> DistractorBlocks(ReportDto r)
    {
        var st = r.AllBooklets ?? r.Booklets.FirstOrDefault();
        var nos = (r.EvaluationFacts?.Distractors ?? new()).ToHashSet();
        if (st == null || r.Exam.Method == ExamMethod.OpenEnded) yield break;
        var rows = new List<Cell[]>();
        foreach (var q in st.Questions.Where(q => nos.Contains(q.QuestionNo)))
        {
            int n = q.Choices.Values.Sum();
            var wrong = q.Choices.Where(c => c.Key.Length == 1 && c.Key != q.CorrectAnswer).OrderByDescending(c => c.Value).FirstOrDefault();
            string Pct(int v) => n == 0 ? F.Missing : F.Percent(100.0 * v / n);
            rows.Add(new Cell[]
            {
                $"S{q.QuestionNo}", q.CorrectAnswer, Pct(q.Choices.GetValueOrDefault(q.CorrectAnswer)),
                wrong.Key ?? F.Missing, new(wrong.Key == null ? F.Missing : Pct(wrong.Value), Tone: CellTone.Low), Pct(q.Choices.GetValueOrDefault("Boş")),
            });
        }
        if (rows.Count == 0)
        {
            yield return new ParagraphBlock("Hiçbir soruda yanlış bir şık doğru şıktan daha çok seçilmemiştir.", Muted: true);
            yield break;
        }
        yield return new TableBlock(null, new[] { "Soru", "Doğru şık", "Doğru şıkkı seçen", "En çok seçilen yanlış şık", "Seçen", "Boş" },
            rows, new[] { false, false, true, false, true, true });
        yield return new ParagraphBlock("Bu sorularda öğrenciler belirgin biçimde bir çeldiriciye yönelmiştir; soru ifadesi ve çeldiricinin konusu gözden geçirilmelidir. " +
            "Bütün soruların şık dağılımı ekte verilmiştir.", Muted: true);
    }

    private static Cell OutcomeStatusCell(OutcomeStatDto o, double threshold) => o.Status switch
    {
        "NotMeasured" => new Cell("Ölçülmedi"),
        "InsufficientData" => new Cell("Yetersiz veri", Tone: CellTone.Warn),
        _ => o.SuccessRate < threshold ? new Cell("Hedefin altında", Tone: CellTone.Low) : new Cell("Hedefe ulaştı", Tone: CellTone.Ok),
    };

    public static ReportDocument Exam(ReportDto r, ReportHeader header, IReadOnlyList<string>? preparers = null)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Sinav_Raporu" };

        doc.Add("Sınav bilgileri", ExamIdentity(r));

        var summary = new List<ReportBlock> { Indicators(r) };
        if (r.Analysis is { } a)
        {
            var sec = a.Sections ?? new EvaluationSections(a.Summary, IyilestirmeOnerileri: a.Action);
            foreach (var (title, text) in sec.NonEmpty())
            {
                summary.Add(new ParagraphBlock(title, Bold: true));
                summary.Add(new ParagraphBlock(text));
            }
            summary.Add(new ParagraphBlock(SourceNote(a), Muted: true));
        }
        else summary.Add(new ParagraphBlock("Genel değerlendirme (yorum ve iyileştirme) henüz yazılmamıştır.", Muted: true));
        if (r.EvaluationFacts is { } ef)
        {
            if (ef.Hardest.Count > 0) summary.Add(new ParagraphBlock("En zor sorular: " + string.Join(", ", ef.Hardest.Select(q => $"S{q.No} ({F.Percent(q.Rate)})"))));
            if (ef.Unmapped.Count > 0) summary.Add(new ParagraphBlock($"Uyarı: {EvaluationFacts.Questions(ef.Unmapped)} hiçbir öğrenme çıktısıyla eşleştirilmemiştir.", Muted: true));
        }
        doc.Add("Yönetici özeti", summary.ToArray());

        var dist = new List<ReportBlock>();
        dist.Add(new ParagraphBlock($"En düşük {F.Num(r.Summary.Min)} · en yüksek {F.Num(r.Summary.Max)} · ortalama {F.Num(r.Summary.Mean)} · medyan {F.Num(r.Summary.Median)}" +
            (r.Class?.PassThreshold is { } pt ? $" · geçme eşiği ≥ {pt}" : "")));
        if (r.Histogram.Count > 0)
            dist.Add(new BarChartBlock("Puan dağılımı", r.Histogram.Select(h => new BarItem(h.Label, h.Count, h.Count.ToString())).ToList(),
                Math.Max(1, r.Histogram.Max(h => h.Count))));
        if (r.Class is { Letters.Count: > 0 } c)
            dist.Add(new TableBlock("Harf dağılımı (sınav puanına göre)", new[] { "Harf", "Puan aralığı", "Durum", "Öğrenci", "Oran" },
                c.Letters.Select(l => new Cell[] { l.Letter, $"{l.Min}–{l.Max}", l.Passing ? "Geçer" : "Kalır", new(l.Count.ToString(), l.Count), F.Percent(l.Rate) }).ToList(),
                new[] { false, false, false, true, true }));
        if (dist.Count > 0) doc.Add("Puan ve harf dağılımı", dist.ToArray());

        if (r.Anomalies is { Count: > 0 } an)
            doc.Add("Kritik uyarılar", new TableBlock(null, new[] { "Düzey", "Uyarı" },
                an.Select(x => new Cell[] { new(x.Level, Tone: x.Level == "Kritik" ? CellTone.Low : CellTone.Warn), x.Message }).ToList(), new[] { false, false }, new[] { 1, 8 }));

        if (r.Booklets.Count > 0)
        {
            var items = new List<ReportBlock>();
            if (r.Viewer == "DepartmentHead")
                items.Add(new ParagraphBlock("Bölüm başkanlığı özeti: yalnızca madde analizinde sorunlu görünen sorular listelenir.", Muted: true));
            var main = Sets(r).First();
            items.Add(ItemTable(r.Booklets.Count > 1 ? main.Title : "", r, main.Stats) with { Title = r.Booklets.Count > 1 ? main.Title : null });
            items.Add(new ParagraphBlock("Göstergelerin anlamı ve sınıflandırma eşikleri ekte (Yöntem) verilmiştir.", Muted: true));
            doc.Add("Madde analizi", items.ToArray());
            var dis = DistractorBlocks(r).ToArray();
            if (dis.Length > 0) doc.Add("Çeldirici analizi", dis);
        }

        if (r.Outcomes.Count > 0)
            doc.Add("Öğrenme çıktısı özeti",
                new TableBlock(null, new[] { "Çıktı", "Açıklama", "Başarı", "Durum" },
                    r.Outcomes.Select(o => new Cell[] { o.Code, o.Description, o.Status == "NotMeasured" ? F.Missing : F.Percent(o.SuccessRate), OutcomeStatusCell(o, r.OutcomeThreshold) }).ToList(),
                    new[] { false, false, true, false }, new[] { 2, 10, 2, 3 }),
                new ParagraphBlock($"Başarı hedefi %{F.Num(r.OutcomeThreshold, 0)}. Çıktıları ölçen sorular ve hesap ayrıntısı Ders Öğrenme Çıktısı Raporundadır.", Muted: true));

        if (!string.IsNullOrWhiteSpace(r.InstructorEvaluation))
            doc.Add("Öğretim elemanının değerlendirmesi", new ParagraphBlock(r.InstructorEvaluation!.Trim()));

        doc.Signature = new SignatureBlock(preparers?.ToList() ?? Preparers(header), header.ReportDate);

        // Ekler: bütün soruların ayrıntılı tablosu (her kitapçık), yöntem notları
        if (r.Booklets.Count > 0)
        {
            var all = Sets(r).Select(x => (ReportBlock)QuestionTable(x.Title, r, x.Stats)).ToList();
            doc.AddAppendix(r.Exam.Method == ExamMethod.OpenEnded ? "Soru bazlı puan dağılımı" : "Bütün soruların şık dağılımı", all.ToArray());
        }
        var method = new List<ReportBlock> { new ParagraphBlock(ItemMethodNote) };
        if (r.Outcomes.Count > 0) method.Add(new ParagraphBlock(OutcomeMethodNote));
        if (r.Class != null)
            method.Add(new ParagraphBlock(r.Class.PassThreshold is { } t
                ? $"Geçme eşiği: aktif harf aralıklarında katsayısı 0'dan büyük en düşük harfin alt sınırı ({t}). Puan tam sayıya yuvarlanarak harf aralığıyla eşleştirilir."
                : "Aktif harf aralıklarında katsayısı 0'dan büyük harf bulunmadığı için geçme eşiği tanımlı değil."));
        doc.AddAppendix("Yöntem", method.ToArray());
        return doc;
    }

    private static string SourceNote(ExamAnalysisDto a) => a.Source switch
    {
        "manual" => "Öğretim elemanının değerlendirmesidir.",
        "ai_edited" => "Yapay zekâ ile oluşturulmuş, öğretim elemanı tarafından düzenlenmiştir.",
        _ => a.Model != null ? $"{a.Model} ile oluşturulmuştur; öneri niteliğindedir." : "Yapay zekâ ile oluşturulmuştur; öneri niteliğindedir.",
    };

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

    // ------------------------------------------------------------------ 2) Öğrenci performans raporu
    // [RAPOR] İki biçim: kimlikli (yalnızca dersi verenler; danışmanlık ve telafi için) ve paylaşım (numara/ad maskeli).
    // İçerik: tek satır sınıf özeti, öğrenci listesi (puan, harf, durum, D/Y/B, yüzdelik dilim), çıktı ısı haritası,
    // risk grubu, örnek kâğıtlar; soru soru hata listesi yalnızca Excel'de.

    private static LetterBandCount? LetterOf(ReportDto r, double score)
    {
        if (r.Class == null) return null;
        int rounded = (int)Math.Round(score, MidpointRounding.AwayFromZero);
        return r.Class.Letters.FirstOrDefault(l => rounded >= l.Min && rounded <= l.Max);
    }

    /// <summary>Yüzdelik dilim: puanı bu öğrenciden düşük olanların oranı (eşitler yarım sayılır), 0-100.</summary>
    public static double Percentile(IReadOnlyList<double> scores, double score)
    {
        if (scores.Count == 0) return 0;
        double below = scores.Count(x => x < score), equal = scores.Count(x => Math.Abs(x - score) < 1e-9);
        return Math.Round(100 * (below + 0.5 * equal) / scores.Count, 0);
    }

    public static ReportDocument Students(ReportDto r, ReportHeader header, bool identified = false)
    {
        var doc = new ReportDocument
        {
            Header = header, Landscape = true, FileName = identified ? "Ogrenci_Performans_Raporu" : "Ogrenci_Performans_Raporu_Paylasim",
            Footnote = identified
                ? "Bu rapor öğrenci kimliklerini içerir; yalnızca dersin öğretim elemanları içindir. Paylaşmak için \"paylaşım\" biçimini kullanın."
                : "Paylaşım biçimi: numaranın yalnızca ilk iki ve son iki hanesi, adın yalnızca baş harfleri gösterilir.",
        };
        var s = r.Summary;
        doc.Add("Sınıf özeti", new ParagraphBlock(
            $"Sınava giren {s.Count} / {s.Count + r.AbsentCount} · ortalama {F.Num(s.Mean)} · medyan {F.Num(s.Median)} · std. sapma {F.Num(s.StdDev)}" +
            (r.Class != null ? $" · geçme oranı {F.Percent(r.Class.PassRate)}" : "") + $" · çıktı başarı hedefi %{F.Num(r.OutcomeThreshold, 0)}"));

        string No(ReportStudentDto st) => identified ? st.StudentNo : Masking.StudentNo(st.StudentNo);
        string Name(ReportStudentDto st) => identified ? st.FullName : Masking.Name(st.FullName);
        var present = r.Students.Where(x => !x.Absent).Select(x => x.FinalScore).ToList();
        var codes = r.Outcomes.Where(o => o.Status != "NotMeasured").Select(o => o.Code).ToList();
        double th = r.OutcomeThreshold;
        double? Rate(ReportStudentDto st, string code) => st.OutcomeScores?.FirstOrDefault(o => o.Code == code)?.Rate;

        var list = r.Students.Select(st =>
        {
            if (st.Absent)
                return new Cell[] { No(st), Name(st), st.Booklet ?? "", "G", "—", "Girmedi", "—", "—", "—", "—" };
            var letter = LetterOf(r, st.FinalScore);
            return new Cell[]
            {
                No(st), Name(st), st.Booklet ?? "", new(F.Num(st.FinalScore), st.FinalScore), letter?.Letter ?? F.Missing,
                letter == null ? new Cell(F.Missing) : letter.Passing ? new Cell("Geçer") : new Cell("Kalır", Tone: CellTone.Low),
                st.Correct.ToString(), st.Wrong.ToString(), st.Blank.ToString(), $"%{F.Num(Percentile(present, st.FinalScore), 0)}",
            };
        }).ToList();
        doc.Add("Öğrenci listesi", new TableBlock(null,
            new[] { "Öğrenci no", "Ad soyad", "Kitapçık", "Puan", "Harf", "Durum", "Doğru", "Yanlış", "Boş", "Yüzdelik dilim" }, list,
            new[] { false, false, false, true, false, false, true, true, true, true }),
            new ParagraphBlock("Harf, sınav puanının aktif harf aralığındaki karşılığıdır (dönem notu değildir). Yüzdelik dilim: puanı öğrenciden düşük olanların oranı.", Muted: true));

        if (codes.Count > 0)
        {
            var heat = r.Students.Where(st => !st.Absent).Select(st =>
            {
                var row = new List<Cell> { No(st), Name(st) };
                foreach (var c in codes)
                {
                    var v = Rate(st, c);
                    row.Add(v == null ? new Cell(F.Missing) : new Cell(F.Num(v, 0), v, v < th ? CellTone.Low : CellTone.None));
                }
                return row.ToArray();
            }).ToList();
            doc.Add("Öğrenme çıktısı ısı haritası", new TableBlock(null, new[] { "Öğrenci no", "Ad soyad" }.Concat(codes.Select(c => c + " %")).ToArray(), heat,
                new[] { false, false }.Concat(codes.Select(_ => true)).ToArray()),
                new ParagraphBlock($"Kırmızı hücreler öğrencinin o çıktıda hedefin (%{F.Num(th, 0)}) altında kaldığını gösterir. Değer: çıktıyla eşleşen sorulardan alınan puanın en yüksek puana oranı.", Muted: true));

            var risk = r.Students.Where(st => !st.Absent)
                .Select(st => (st, below: codes.Where(c => Rate(st, c) is { } v && v < th).ToList()))
                .Where(x => x.below.Count >= 2).OrderBy(x => x.st.FinalScore).ToList();
            doc.Add("Risk grubu", risk.Count == 0
                ? new ReportBlock[] { new ParagraphBlock("Birden fazla öğrenme çıktısında hedefin altında kalan öğrenci yoktur.", Muted: true) }
                : new ReportBlock[]
                {
                    new TableBlock(null, new[] { "Öğrenci no", "Ad soyad", "Puan", "Hedefin altındaki çıktılar" },
                        risk.Select(x => new Cell[] { No(x.st), Name(x.st), F.Num(x.st.FinalScore), string.Join(", ", x.below.Select(c => $"{c} (%{F.Num(Rate(x.st, c), 0)})")) }).ToList(),
                        new[] { false, false, true, false }, new[] { 3, 5, 2, 12 }),
                    new ParagraphBlock("Risk grubu: en az iki öğrenme çıktısında hedefin altında kalan öğrenciler; telafi çalışması ve danışmanlık için önceliklidir.", Muted: true),
                });
        }

        var byNo = r.Students.ToDictionary(x => x.StudentNo);
        if (r.Exemplars is { } ex && (ex.High != null || ex.Mid != null || ex.Low != null))
        {
            var rows = new List<Cell[]>();
            var groups = new (string Label, List<string> Nos)[]
            {
                ("Yüksek başarı", ex.HighList ?? (ex.High != null ? new() { ex.High } : new())),
                ("Orta başarı", ex.MidList ?? (ex.Mid != null ? new() { ex.Mid } : new())),
                ("Düşük başarı", ex.LowList ?? (ex.Low != null ? new() { ex.Low } : new())),
            };
            foreach (var (label, no) in groups.SelectMany(g => g.Nos.Select(n => (g.Label, n))))
            {
                if (!byNo.TryGetValue(no, out var st)) continue;
                var row = new List<Cell> { label, $"{No(st)}  {Name(st)}", F.Num(st.FinalScore), $"{st.Correct} / {st.Wrong} / {st.Blank}" };
                row.AddRange(codes.Select(c => (Cell)(Rate(st, c) is { } v ? F.Num(v, 0) : F.Missing)));
                rows.Add(row.ToArray());
            }
            if (rows.Count > 0)
                doc.Add("Örnek kâğıtlar", new TableBlock(null, new[] { "Grup", "Öğrenci", "Puan", "D / Y / B" }.Concat(codes.Select(c => c + " %")).ToArray(), rows,
                    new[] { false, false, true, true }.Concat(codes.Select(_ => true)).ToArray()),
                    new ParagraphBlock("Gruplar: yüksek başarı üst %27'nin, orta başarı sınıfın, düşük başarı alt %27'nin medyanına en yakın öğrencilerdir.", Muted: true));
        }

        // Yalnızca Excel: öğrenci bazlı hata listesi (soru numaraları öğrencinin kendi kitapçığına göredir)
        doc.Add("Hata listesi", new TableBlock(null, new[] { "Öğrenci no", "Ad soyad", "Kitapçık", "Yanlış sorular", "Boş sorular", "Kısmi / sıfır puan alınan" },
            r.Students.Where(st => !st.Absent).Select(st => new Cell[]
            {
                No(st), Name(st), st.Booklet ?? "",
                string.Join(", ", st.Answers.Where(a => a.Status == "Yanlış").Select(a => a.QuestionNo)),
                string.Join(", ", st.Answers.Where(a => a.Status == "Boş").Select(a => a.QuestionNo)),
                string.Join(", ", st.Answers.Where(a => a.Status is "Kısmi" or "Sıfır").Select(a => a.QuestionNo)),
            }).ToList(), ExcelOnly: true));

        doc.Signature = new SignatureBlock(Preparers(header), header.ReportDate);
        return doc;
    }

    // ------------------------------------------------------------------ 3) Ders öğrenme çıktısı raporu
    // [RAPOR] MÜDEK kanıt belgesi: çıktı tablosu (ölçen sorular ve öncelikleri, başarı, hedef, durum, ilişkili PÇ), ölçülmeyen
    // çıktılar, karşılaştırma (dersin diğer sınavları ve önceki dönem aynı sınav), soru-çıktı matrisi; ek: yöntem.

    /// <summary>Ek bağlam: OutcomeKey → ilişkili PÇ numaraları (Bologna); karşılaştırma sütunları (etiket → OutcomeKey → başarı).</summary>
    public record OutcomeContext(Dictionary<string, List<int>>? ProgramOutcomes, List<(string Label, Dictionary<string, double> Rates)> Comparisons);

    private static int[]? MainPriorities(OutcomeStatDto o) =>
        o.BookletPriorities == null || o.BookletQuestions == null ? null
        : o.BookletQuestions.Where(kv => kv.Value.SequenceEqual(o.Questions)).Select(kv => o.BookletPriorities.TryGetValue(kv.Key, out var p) ? p : null).FirstOrDefault();

    public static ReportDocument Outcomes(ReportDto r, ReportHeader header, OutcomeContext? ctx = null)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Ogrenme_Ciktisi_Raporu" };
        double th = r.OutcomeThreshold;
        var measured = r.Outcomes.Where(o => o.Status != "NotMeasured").ToList();
        if (r.Outcomes.Count == 0)
            doc.Add("Öğrenme çıktısı başarısı", new ParagraphBlock("Bu sınavda sorular henüz hiçbir öğrenme çıktısıyla eşleştirilmemiştir."));
        else
        {
            bool pc = ctx?.ProgramOutcomes is { Count: > 0 };
            var extras = (r.OutcomeExtras ?? new()).GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.First());
            var cols = new List<string> { "Çıktı", "Açıklama", "Ölçen sorular (öncelik)", "Ölçen soru", "Toplam puan", "Öğrenci", "Başarı %", "Durum" };
            if (pc) cols.Add("İlişkili PÇ");
            var rows = r.Outcomes.Select(o =>
            {
                extras.TryGetValue(o.Code, out var x);
                var row = new List<Cell>
                {
                    o.Code, o.Description, OutcomeQuestions(r, o), x == null ? F.Missing : x.QuestionCount.ToString(),
                    x == null ? F.Missing : new Cell(F.Num(x.TotalPoints), x.TotalPoints), x == null ? F.Missing : x.StudentCount.ToString(),
                    o.Status == "NotMeasured" ? F.Missing : new Cell(F.Num(o.SuccessRate, 1), o.SuccessRate), OutcomeStatusCell(o, th),
                };
                if (pc) row.Add(ctx!.ProgramOutcomes!.TryGetValue(ReportCenterLogic.OutcomeKey(o.Code), out var p) && p.Count > 0
                    ? string.Join(", ", p.Select(n => $"PÇ {n}")) : F.Missing);
                return row.ToArray();
            }).ToList();
            doc.Add("Öğrenme çıktısı başarısı",
                new TableBlock(null, cols.ToArray(), rows, cols.Select(c => c is "Ölçen soru" or "Toplam puan" or "Öğrenci" or "Başarı %").ToArray(),
                    pc ? new[] { 2, 8, 5, 2, 2, 2, 2, 3, 3 } : new[] { 2, 9, 6, 2, 2, 2, 2, 3 }),
                new BarChartBlock($"Çıktı başarısı (hedef %{F.Num(th, 0)})",
                    measured.Select(o => new BarItem(o.Code, o.SuccessRate, F.Percent(o.SuccessRate), o.SuccessRate < th)).ToList(), 100),
                new ParagraphBlock(pc ? "İlişkili PÇ: dersin Bologna ayrıntısındaki öğrenme çıktısı ve program çıktısı ilişki tablosundan." : "Program çıktısı ilişkisi Bologna'dan aktarılmamış.", Muted: true));
        }

        if (r.Unmeasured is { Count: > 0 } un)
            doc.Add("Ölçülmeyen çıktılar", new TableBlock(null, new[] { "Çıktı", "Açıklama" },
                un.Select(u => new Cell[] { u.Code, u.Description }).ToList(), null, new[] { 2, 12 }),
                new ParagraphBlock("Bu çıktılar bu sınavda hiçbir soruyla ölçülmemiştir; dersin diğer ölçme araçlarıyla ölçüldüğü belgelenmelidir.", Muted: true));

        if (ctx is { Comparisons.Count: > 0 } && measured.Count > 0)
        {
            var cols = new[] { "Çıktı", "Bu sınav" }.Concat(ctx.Comparisons.Select(c => c.Label)).ToArray();
            var rows = measured.Select(o =>
            {
                var key = ReportCenterLogic.OutcomeKey(o.Code);
                var row = new List<Cell> { o.Code, new(F.Percent(o.SuccessRate), o.SuccessRate, o.SuccessRate < th ? CellTone.Low : CellTone.None) };
                foreach (var (_, rates) in ctx.Comparisons)
                    row.Add(rates.TryGetValue(key, out var v) ? new Cell(F.Percent(v), v, v < th ? CellTone.Low : CellTone.None) : new Cell(F.Missing));
                return row.ToArray();
            }).ToList();
            doc.Add("Karşılaştırma", new TableBlock(null, cols, rows, cols.Select((_, i) => i > 0).ToArray()),
                new ParagraphBlock("Aynı çıktının dersin diğer sınavlarındaki ve önceki dönemdeki aynı sınavdaki başarısı (yalnızca raporu gönderilmiş sınavlar). Çıktılar kod numarasıyla eşleştirilir.", Muted: true));
        }

        if (measured.Count > 0)
        {
            var mainQs = measured.SelectMany(o => o.Questions).Distinct().OrderBy(q => q).ToList();
            var pri = measured.ToDictionary(o => o.Code, o =>
            {
                var p = MainPriorities(o);
                return o.Questions.Select((q, i) => (q, p: p != null && i < p.Length ? p[i] : 1)).GroupBy(x => x.q).ToDictionary(g => g.Key, g => g.Min(x => x.p));
            });
            var rows = mainQs.Select(q =>
            {
                var row = new List<Cell> { $"S{q}" };
                foreach (var o in measured)
                    row.Add(pri[o.Code].TryGetValue(q, out var p)
                        ? new Cell(p.ToString(), p, p == 1 ? CellTone.Strong : CellTone.None) : new Cell(""));
                return row.ToArray();
            }).ToList();
            var title = r.Booklets.Count > 1 ? $"{r.Booklets[0].Booklet} kitapçığı soru numaralarıyla" : null;
            doc.Add("Soru-çıktı matrisi", new TableBlock(title, new[] { "Soru" }.Concat(measured.Select(o => o.Code)).ToArray(), rows,
                new[] { false }.Concat(measured.Select(_ => true)).ToArray()),
                new ParagraphBlock("Hücredeki sayı sorunun o çıktı için önceliğidir (1 = en çok eşleşen, turuncu; 2 = ikinci; 3 = diğer uyuşan).", Muted: true));
        }

        doc.Signature = new SignatureBlock(Preparers(header), header.ReportDate);
        doc.AddAppendix("Yöntem", new ParagraphBlock(OutcomeMethodNote),
            new ParagraphBlock($"Başarı hedefi %{F.Num(th, 0)}: hedefin altında kalan çıktı \"Hedefin altında\" olarak işaretlenir. Ölçen soru sayısı ya da öğrenci sayısı azsa \"Yetersiz veri\" yazılır."));
        return doc;
    }

    // ------------------------------------------------------------------ 4) İyileştirme raporu (ders düzeyi)
    // [RAPOR] Planla-uygula-kontrol et-önlem al: tespitler (sınavlardan, sayılarla) → planlanan önlemler (öğretim elemanının
    // kabul ettiği/düzenlediği öneriler ve bu dönemin kayıtları) → önceki dönemlerin önlemleri ve etkisi.
    // Reddedilen ve karar bekleyen yapay zekâ önerileri belgeye girmez.

    public record ImprovementExam(string Label, ReportDto? Report);

    public static ReportDocument Improvement(IReadOnlyList<ImprovementExam> exams, IReadOnlyList<ImprovementActionDto> actions, ReportHeader header,
        string currentYear, Semester currentSemester)
    {
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Iyilestirme_Raporu" };

        if (exams.Count == 0) doc.Add("Tespitler", new ParagraphBlock("Tamamlanmış sınav bulunmamaktadır.", Muted: true));
        else
        {
            var rows = exams.Select(e =>
            {
                var r = e.Report;
                var f = r?.EvaluationFacts;
                if (r == null) return new Cell[] { e.Label, F.Missing, F.Missing, F.Missing, F.Missing, F.Missing };
                var below = f?.Outcomes.Where(o => o.Below).Select(o => $"{o.Code} ({F.Percent(o.Rate)})").ToList() ?? new();
                var an = ReportAccess.Anomalies(r);
                return new Cell[]
                {
                    e.Label, F.Num(r.Summary.Mean), r.Class != null ? F.Percent(r.Class.PassRate) : F.Missing,
                    below.Count == 0 ? new Cell("Yok", Tone: CellTone.Ok) : new Cell(string.Join(", ", below), Tone: CellTone.Low),
                    f is { Hardest.Count: > 0 } ? string.Join(", ", f.Hardest.Select(q => $"S{q.No} ({F.Percent(q.Rate)})")) : F.Missing,
                    an.Count == 0 ? "Yok" : string.Join(" ", an.Select(x => x.Message)),
                };
            }).ToList();
            var blocks = new List<ReportBlock>
            {
                new TableBlock(null, new[] { "Sınav", "Ortalama", "Geçme", "Hedefin altındaki çıktılar", "En zor sorular", "Kritik uyarılar" }, rows,
                    new[] { false, true, true, false, false, false }, new[] { 2, 2, 2, 5, 4, 7 }),
            };
            foreach (var e in exams.Where(e => e.Report?.Analysis != null))
            {
                var a = e.Report!.Analysis!;
                var sec = a.Sections ?? new EvaluationSections(a.Summary, IyilestirmeOnerileri: a.Action);
                if (string.IsNullOrWhiteSpace(sec.GenelBasari)) continue;
                blocks.Add(new ParagraphBlock($"{e.Label}: {sec.GenelBasari}"));
            }
            doc.Add("Tespitler", blocks.ToArray());
        }

        var planned = new List<Cell[]>();
        foreach (var e in exams)
        {
            foreach (var sg in (e.Report?.Suggestions ?? new()).Where(x => x.Status is 1 or 2))
                planned.Add(new Cell[]
                {
                    e.Label, SuggestionKind(sg.Kind), sg.Status == 2 && !string.IsNullOrWhiteSpace(sg.InstructorText) ? sg.InstructorText! : sg.Text,
                    sg.Evidence.Length > 0 ? sg.Evidence : F.Missing, sg.Status == 2 ? "Düzenlenerek kabul edildi" : "Kabul edildi",
                });
            if (e.Report?.Analysis is { } a && (a.Sections ?? new EvaluationSections(a.Summary, IyilestirmeOnerileri: a.Action)).IyilestirmeOnerileri is { Length: > 0 } iy)
                planned.Add(new Cell[] { e.Label, "Genel değerlendirme", iy, F.Missing, SourceNote(a).TrimEnd('.') });
        }
        var current = actions.Where(x => x.AcademicYear == currentYear && x.Semester == currentSemester).ToList();
        foreach (var x in current)
            planned.Add(new Cell[] { x.ExamLabel ?? "Ders geneli", x.OutcomeCode is { } oc ? $"Çıktı {oc}" : "Önlem", $"{x.Problem} → {x.Action}",
                x.BaselineRate is { } b ? $"Başlangıç %{F.Num(b, 1)}" : F.Missing, $"{StatusName(x.Status)} · {x.DecidedBy}, {F.Date(x.DecidedAt)}" });
        doc.Add("Planlanan önlemler", planned.Count == 0
            ? new ReportBlock[] { new ParagraphBlock("Bu dönem için kabul edilmiş öneri ya da kayıtlı önlem yoktur.", Muted: true) }
            : new ReportBlock[]
            {
                new TableBlock(null, new[] { "Sınav", "Tür", "Önlem", "Dayanak", "Karar / durum" }, planned, null, new[] { 2, 2, 9, 4, 4 }),
                new ParagraphBlock("Yalnızca öğretim elemanının kabul ettiği ya da düzenlediği öneriler ve kayda geçirdiği önlemler listelenir.", Muted: true),
            });

        var previous = actions.Where(x => !(x.AcademicYear == currentYear && x.Semester == currentSemester))
            .OrderByDescending(x => x.AcademicYear).ThenByDescending(x => x.Semester).ToList();
        doc.Add("Önceki dönemlerin önlemleri ve etkisi", previous.Count == 0
            ? new ReportBlock[] { new ParagraphBlock("Önceki dönemlerde bu ders için kayıtlı önlem yoktur.", Muted: true) }
            : new ReportBlock[]
            {
                new TableBlock(null, new[] { "Dönem", "Çıktı", "Önlem", "Durum", "Önce", "Sonra", "Fark", "Etki" },
                    previous.Select(x =>
                    {
                        double? diff = x.BaselineRate is { } b && x.FollowUpRate is { } fu ? Math.Round(fu - b, 1) : null;
                        return new Cell[]
                        {
                            $"{x.AcademicYear} {SemesterName(x.Semester)}", x.OutcomeCode ?? "—", $"{x.Problem} → {x.Action}", StatusName(x.Status),
                            x.BaselineRate is { } bb ? F.Percent(bb) : "—", x.FollowUpRate is { } ff ? F.Percent(ff) : "—",
                            diff == null ? new Cell("—") : new Cell((diff > 0 ? "+" : "") + F.Num(diff, 1), diff, diff > 0 ? CellTone.Ok : diff < 0 ? CellTone.Low : CellTone.None),
                            string.IsNullOrWhiteSpace(x.EffectNote) ? "—" : x.EffectNote,
                        };
                    }).ToList(), new[] { false, false, false, false, true, true, true, false }, new[] { 3, 2, 8, 2, 2, 2, 2, 5 }),
                new ParagraphBlock("Önce: önlem alınırken çıktının başarısı; Sonra: önlemden sonraki dönemde aynı çıktının başarısı.", Muted: true),
            });

        doc.Signature = new SignatureBlock(Preparers(header), header.ReportDate);
        return doc;
    }

    private static string StatusName(ImprovementStatus s) => s switch { ImprovementStatus.Planned => "Planlandı", ImprovementStatus.Applied => "Uygulandı", _ => "Değerlendirildi" };

    private static string SuggestionKind(string k) => k switch
    {
        "konu_tekrari" => "Konu tekrarı", "ornek_soru" => "Örnek soru", "soru_ifadesi" => "Soru ifadesi", _ => "Diğer",
    };
}
