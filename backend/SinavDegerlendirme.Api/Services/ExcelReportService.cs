using System.Drawing;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;
using OfficeOpenXml.Drawing.Chart;
using OfficeOpenXml.Style;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// "Sınav Başarısı Analiz ve Değerlendirme Formu" Excel çıktısı (EPPlus).
/// Üç sayfa: Analiz, Liste, İOK Kağıt. Hepsi yatay A4'e (genişlik) sığacak şekilde ayarlanır;
/// üst bilgi bloğu her basılı sayfada tekrarlanır.
/// </summary>
public class ExcelReportService
{
    static ExcelReportService()
    {
        // EPPlus ticari olmayan kullanımda ücretsizdir (bitirme projesi).
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
    }

    private readonly AppDbContext _db;
    private readonly ReportService _reports;

    public ExcelReportService(AppDbContext db, ReportService reports)
    {
        _db = db;
        _reports = reports;
    }

    // ---------------------------------------------------------------- renkler ve sabitler
    private static readonly Color Accent = ColorTranslator.FromHtml("#F97316");
    private static readonly Color AccentSoft = ColorTranslator.FromHtml("#FFF7ED");
    private static readonly Color Ink = ColorTranslator.FromHtml("#1C1917");
    private static readonly Color Muted = ColorTranslator.FromHtml("#78716C");
    private static readonly Color Line = ColorTranslator.FromHtml("#D6D3D1");
    private static readonly Color Zebra = ColorTranslator.FromHtml("#F5F5F4");
    private static readonly Color Red = ColorTranslator.FromHtml("#DC2626");
    private static readonly Color ChartBar = ColorTranslator.FromHtml("#60A5FA"); // grafik çubukları (gök mavisi)
    private const string Font = "Calibri";
    private const int HeaderRows = 6;

    /// <summary>Formdaki sabit not aralıkları (yüksekten düşüğe).</summary>
    private static readonly (int Min, int Max)[] Ranges =
    {
        (88, 100), (80, 87), (73, 79), (66, 72), (60, 65), (55, 59), (50, 54), (16, 49), (0, 15),
    };

    private record Context(Exam Exam, Course Course, ReportDto Report, string Instructor, List<LearningOutcome> Outcomes,
        Dictionary<int, Dictionary<int, int>> OutcomeQuestions, string Date); // [YZ] çıktı → (soru no → öncelik)

    public async Task<(byte[] Bytes, string FileName)> BuildAsync(Exam exam, int requestingUserId)
    {
        var report = await _reports.BuildAsync(exam);
        var course = await _db.Courses.Include(c => c.Instructors).ThenInclude(i => i.User).FirstAsync(c => c.Id == exam.CourseId);

        var instructorUser = course.Instructors.Select(i => i.User).FirstOrDefault(u => u.Id == requestingUserId)
                             ?? course.Instructors.Select(i => i.User).FirstOrDefault();
        var instructor = instructorUser?.DisplayName ?? "";

        // [YZ] Etkin çıktılar + bu sınavda onaylı bağlantısı olan eski sürümler (sınavın bağlı olduğu sürüm gösterilir)
        var linkedIds = exam.QuestionOutcomes.Where(q => q.ApprovedAt != null).Select(q => q.LearningOutcomeId).ToHashSet();
        var outcomes = (await _db.LearningOutcomes.Where(o => o.CourseCode == course.Code).ToListAsync())
            .Where(o => o.IsActive || linkedIds.Contains(o.Id)).OrderBy(o => o.Code, StringComparer.Ordinal).ThenBy(o => o.Version).ToList();
        // Soru–çıktı matrisi ilk kitapçığın (A) numaralamasına göre (soru istatistikleri de A'ya göre)
        var firstBooklet = ExamService.BookletsOf(exam)[0];
        var map = outcomes.ToDictionary(o => o.Id, o => exam.QuestionOutcomes
            .Where(q => q.LearningOutcomeId == o.Id && q.Booklet == firstBooklet && q.ApprovedAt != null)
            .GroupBy(q => q.QuestionNo).ToDictionary(g => g.Key, g => g.Min(q => q.Priority)));

        var ctx = new Context(exam, course, report, instructor, outcomes, map, Today());

        using var pkg = new ExcelPackage();
        pkg.Workbook.Properties.Title = "Sınav Başarısı Analiz ve Değerlendirme Formu";
        pkg.Workbook.Properties.Company = "Selçuk Üniversitesi";

        var analysis = pkg.Workbook.Worksheets.Add("Analiz");
        var list = pkg.Workbook.Worksheets.Add("Liste");
        var iok = pkg.Workbook.Worksheets.Add("İOK Kağıt");

        // Her Excel sayfası kendi içinde numaralanır (Analiz 1/2, 2/2; Liste 1/n …)
        BuildAnalysis(analysis, ctx);
        BuildList(list, ctx);
        BuildIok(iok, ctx);

        var fileName = $"{course.Code}_{ExamService.DisplayName(exam).Replace(' ', '_')}_Analiz.xlsx";
        return (await pkg.GetAsByteArrayAsync(), fileName);
    }

    private static string Today()
    {
        DateTime now;
        try { now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Istanbul"); }
        catch { now = DateTime.UtcNow.AddHours(3); }
        return now.ToString("dd.MM.yyyy");
    }

    private static string EduShort(string t)
    {
        bool n = t.Contains("Normal", StringComparison.OrdinalIgnoreCase);
        bool i = t.Contains("İkinci", StringComparison.OrdinalIgnoreCase);
        return n && i ? "NÖ+İÖ" : i ? "İÖ" : n ? "NÖ" : "";
    }

    private static string SemesterName(Semester s) => s switch { Semester.Guz => "GÜZ", Semester.Bahar => "BAHAR", _ => "YAZ" };

    private static string Up(string s) => s.ToUpper(new System.Globalization.CultureInfo("tr-TR"));

    // ================================================================ ortak üst bilgi

    /// <summary>
    /// Logo, başlık satırları ve sağdaki bilgi kutusu (doküman no, revizyon no/tarihi, sayfa no, sınav).
    /// <paramref name="r0"/>: bloğun ilk satırı — her yazdırılan sayfanın başına ayrı ayrı yazılır, böylece
    /// "Sayfa No" o sayfanın kendi numarasını gösterir (tekrar eden başlık satırı tek bir değer gösterebilirdi).
    /// </summary>
    private static void Header(ExcelWorksheet ws, Context c, int lastCol, int page, int pages, int r0 = 1)
    {
        var e = c.Exam;
        if (r0 == 1)
        {
            ws.Cells.Style.Font.Name = Font;
            ws.Cells.Style.Font.Size = 10;
        }

        int boxFrom = lastCol - 5;        // sağ kutu: 6 sütun
        int titleTo = boxFrom - 1;

        // Logo
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "selcuk-logo.png");
        if (File.Exists(logoPath))
        {
            var pic = ws.Drawings.AddPicture($"logo{r0}", new FileInfo(logoPath));
            pic.SetPosition(r0 - 1, 6, 0, 10);
            pic.SetSize(78, 78);
        }

        var deptName = Up(c.Course.Department.Trim());
        var dept = deptName.Length == 0 ? ""
            : deptName.EndsWith("BÖLÜMÜ") || deptName.EndsWith("BÖLÜM") ? deptName : deptName + " BÖLÜMÜ";
        var edu = EduShort(c.Course.EducationType);
        var lines = new[]
        {
            ("T.C.", 11f),
            ("SELÇUK ÜNİVERSİTESİ", 12f),
            (dept, 11f),
            ($"{c.Course.Name}{(edu.Length > 0 ? $" ({edu})" : "")} DERSİ", 11f),
            ("SINAV BAŞARISI ANALİZ VE DEĞERLENDİRME FORMU", 12f),
        };
        for (int i = 0; i < lines.Length; i++)
        {
            var r = ws.Cells[r0 + i, 2, r0 + i, titleTo];
            r.Merge = true;
            r.Value = lines[i].Item1;
            r.Style.Font.Bold = true;
            r.Style.Font.Size = lines[i].Item2;
            r.Style.Font.Color.SetColor(i == 4 ? Accent : Ink);
            r.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            r.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            ws.Row(r0 + i).Height = 17;
            if (i == 2 && dept.Length == 0)
            {
                // Bölüm girilmemiş: boş bırakma, ders bilgilerinden eklenmesi gerektiğini yaz
                r.Value = "(Bölüm bilgisi çekilemedi — ders bilgilerinden eklenebilir)";
                r.Style.Font.Bold = false;
                r.Style.Font.Italic = true;
                r.Style.Font.Size = 9;
                r.Style.Font.Color.SetColor(Muted);
            }
        }

        // Sağ kutu: doküman no, revizyon no, revizyon tarihi, sayfa no, sınav
        var info = new[]
        {
            ("Doküman No:", Later), ("Revizyon No:", Later), ("Revizyon Tarihi:", c.Date),
            ("Sayfa No:", $"{page} / {pages}"), ("Sınav:", ExamService.DisplayName(e)),
        };
        for (int i = 0; i < info.Length; i++)
        {
            int row = r0 + i;
            var l = ws.Cells[row, boxFrom, row, boxFrom + 2];
            l.Merge = true; l.Value = info[i].Item1;
            l.Style.Font.Color.SetColor(Muted);
            var v = ws.Cells[row, boxFrom + 3, row, lastCol];
            v.Merge = true; v.Value = info[i].Item2;
            if (info[i].Item2 == Later) { v.Style.Font.Italic = true; v.Style.Font.Color.SetColor(Muted); v.Style.Font.Size = 9; }
            else v.Style.Font.Bold = true;
            Box(ws.Cells[row, boxFrom, row, lastCol]);
        }

        // Alt çizgi
        int lineRow = r0 + HeaderRows - 1;
        var line = ws.Cells[lineRow, 1, lineRow, lastCol];
        line.Style.Border.Bottom.Style = ExcelBorderStyle.Medium;
        line.Style.Border.Bottom.Color.SetColor(Accent);
        ws.Row(lineRow).Height = 6;
    }

    /// <param name="scale">Verilirse sabit ölçek (Liste: sayfa bölmeleri önceden hesaplandığı için); yoksa genişliğe sığdır.</param>
    private static void Print(ExcelWorksheet ws, int lastCol, int lastRow, int? scale = null)
    {
        var ps = ws.PrinterSettings;
        ps.PaperSize = ePaperSize.A4;
        ps.Orientation = eOrientation.Landscape;
        if (scale is int s)
        {
            ps.FitToPage = false;
            ps.Scale = s;
        }
        else
        {
            ps.FitToPage = true;
            ps.FitToWidth = 1;
            ps.FitToHeight = 0;
        }
        ps.TopMargin = 0.4m; ps.BottomMargin = 0.55m; ps.LeftMargin = 0.3m; ps.RightMargin = 0.3m;
        ps.HeaderMargin = 0.2m; ps.FooterMargin = 0.25m;
        ps.HorizontalCentered = true;
        ps.PrintArea = ws.Cells[1, 1, lastRow, lastCol];
        ws.HeaderFooter.OddFooter.LeftAlignedText = "Sınav Değerlendirme Sistemi";
        ws.View.ShowGridLines = false;
    }

    private static void Box(ExcelRange r, ExcelBorderStyle style = ExcelBorderStyle.Thin)
    {
        r.Style.Border.Top.Style = r.Style.Border.Bottom.Style = r.Style.Border.Left.Style = r.Style.Border.Right.Style = style;
        r.Style.Border.Top.Color.SetColor(Line); r.Style.Border.Bottom.Color.SetColor(Line);
        r.Style.Border.Left.Color.SetColor(Line); r.Style.Border.Right.Color.SetColor(Line);
    }

    private static void Band(ExcelRange r, string text)
    {
        r.Merge = true;
        r.Value = text;
        r.Style.Font.Bold = true;
        r.Style.Font.Color.SetColor(Color.White);
        r.Style.Fill.PatternType = ExcelFillStyle.Solid;
        r.Style.Fill.BackgroundColor.SetColor(Accent);
        r.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        r.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
    }

    private static void SoftHead(ExcelRange r)
    {
        r.Style.Font.Bold = true;
        r.Style.Font.Color.SetColor(Ink);
        r.Style.Fill.PatternType = ExcelFillStyle.Solid;
        r.Style.Fill.BackgroundColor.SetColor(AccentSoft);
        r.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        r.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
    }

    // ================================================================ ANALİZ

    private const int AnalysisPages = 2;

    private static void BuildAnalysis(ExcelWorksheet ws, Context c)
    {
        var e = c.Exam;
        var rep = c.Report;
        int q = Math.Max(1, e.QuestionCount);
        int qc = Math.Max(q, 28);       // soru sütunları (bilgi blokları için en az 28)
        int last = 1 + qc;

        ws.Column(1).Width = 26;
        for (int col = 2; col <= last; col++) ws.Column(col).Width = 4.4;

        Header(ws, c, last, 1, AnalysisPages);

        // ---------- Bilgi blokları (satır 8–17)
        int top = 8;
        var present = rep.Students.Where(s => !s.Absent).Select(s => s.FinalScore).ToList();
        var above15 = present.Where(x => x > 15).ToList();

        // Üç blok sayfa genişliğine yayılır: Ders bilgileri sola, aralık tablosu sağa yaslı,
        // aralarındaki iki boşluk eşit (boşluk sütunları aynı genişlikte). Artan sütun sınav bilgilerine verilir.
        const int dersW = 12, sinavMin = 8, aralikW = 6;
        int gap = Math.Max(1, (last - dersW - sinavMin - aralikW) / 2);
        int sinavW = last - dersW - aralikW - 2 * gap;
        int d1 = dersW;                       // ders: 1..d1
        int sinFrom = d1 + gap + 1, sinTo = sinFrom + sinavW - 1;
        int a0 = sinTo + gap + 1;                // aralık: a0..last

        // Ders bilgileri
        Band(ws.Cells[top, 1, top, d1], "DERS BİLGİLERİ");
        var course = c.Course;
        var ders = new (string, string)[]
        {
            ("Adı", course.Name),
            ("Öğretim Türü", Up(course.EducationType)),
            ("Kodu", course.Code),
            ("Öğretim Yılı", course.AcademicYear.Replace("-", " - ")),
            ("Sınıfı", ClassText(course.ClassLevel)),
            ("Dönemi", SemesterName(course.Semester)),
            ("Öğretim Elemanı", Up(c.Instructor)),
            ("Öğrenci Sayısı", rep.Students.Count.ToString()),
        };

        // 1. sütun, içindeki en geniş yazıya (çıktı kodları, 2. sayfa satır başlıkları) sağda 3 karakter boşluk
        // kalacak kadar geniş; genişlik Calibri karakter ölçüleriyle hesaplanır (TextWidth). Logo (78 px) için en az 13.
        // Ders bilgileri etiketleri gerekirse 2. sütuna da yayılır (labelCols).
        var col1Texts = c.Outcomes.Select((o, i) => OutcomeLabel(i, o))
            .Concat(new[] { "SORU NO", "SORUNUN", "Puanı", AvgLabel, DiffLabel });
        double col1W = Math.Max(13, Math.Ceiling(col1Texts.Max(t => TextWidth(t, 10, bold: true, padChars: 3)) * 2) / 2);
        ws.Column(1).Width = col1W;
        double labelW = ders.Max(d => TextWidth(d.Item1 + ":", 10, bold: true, padChars: 2));
        int labelCols = 1 + (int)Math.Ceiling(Math.Max(0, labelW - col1W) / ws.Column(2).Width);
        for (int i = 0; i < ders.Length; i++)
        {
            int r = top + 1 + i;
            ws.Cells[r, 1].Value = ders[i].Item1 + ":";
            ws.Cells[r, 1].Style.Font.Bold = true;
            if (labelCols > 1) ws.Cells[r, 1, r, labelCols].Merge = true;
            var v = ws.Cells[r, 1 + labelCols, r, d1];
            v.Merge = true;
            SetOrMissing(v, ders[i].Item2, NoData);
            Box(ws.Cells[r, 1, r, d1]);
            if (i % 2 == 1) Fill(ws.Cells[r, 1, r, d1], Zebra);
        }

        // Sınav bilgileri: etiket (sınavW-3 sütun) + değer (3 sütun)
        Band(ws.Cells[top, sinFrom, top, sinTo], "SINAV BİLGİLERİ");
        var sinav = new (string, object)[]
        {
            ("Türü", ExamService.DisplayName(e)),
            ("Tarihi", string.IsNullOrWhiteSpace(e.ExamDate) ? Later : e.ExamDate!),   // sınav tarihi alanı henüz yok
            ("Grup (Kitapçık) Sayısı", e.Method != ExamMethod.OpenEnded ? e.BookletCount : 1),
            ("Soru Sayısı", e.QuestionCount),
            ("Öğrenci Sayısı", rep.Students.Count),
            ("Girmeyen Öğr. Sayısı", rep.AbsentCount),
            ("Std. Sapma", rep.Summary.StdDev),
            ("Ort. (0–15 Dahil)", present.Count == 0 ? 0 : Math.Round(present.Average(), 2)),
            ("Ort. (0–15 Hariç)", above15.Count == 0 ? 0 : Math.Round(above15.Average(), 2)),
        };
        for (int i = 0; i < sinav.Length; i++)
        {
            int r = top + 1 + i;
            var l = ws.Cells[r, sinFrom, r, sinTo - 3]; l.Merge = true; l.Value = sinav[i].Item1 + ":"; l.Style.Font.Bold = true;
            var v = ws.Cells[r, sinTo - 2, r, sinTo]; v.Merge = true;
            if (sinav[i].Item2 is string sv) SetOrMissing(v, sv, NoData); else v.Value = sinav[i].Item2;
            v.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            if (sinav[i].Item2 is double) v.Style.Numberformat.Format = "0.00";
            Box(ws.Cells[r, sinFrom, r, sinTo]);
            if (i % 2 == 1) Fill(ws.Cells[r, sinFrom, r, sinTo], Zebra);
        }

        // Aralık tablosu: 2 sütun aralık, 2 sütun sayı, 2 sütun yüzde (sağ kenara yaslı)
        Band(ws.Cells[top, a0, top, a0 + 1], "ARALIK");
        Band(ws.Cells[top, a0 + 2, top, a0 + 3], "ÖĞ. SAY.");
        Band(ws.Cells[top, a0 + 4, top, a0 + 5], "YÜZDE");
        var rounded = present.Select(x => (int)Math.Round(x, MidpointRounding.AwayFromZero)).ToList();
        var counts = Ranges.Select(rg => rounded.Count(x => x >= rg.Min && x <= rg.Max)).ToArray();
        for (int i = 0; i < Ranges.Length; i++)
        {
            int r = top + 1 + i;
            Merge(ws, r, a0, a0 + 1, $"{Ranges[i].Min} - {Ranges[i].Max}");
            Merge(ws, r, a0 + 2, a0 + 3, counts[i]);
            Merge(ws, r, a0 + 4, a0 + 5, present.Count == 0 ? "% 0" : $"% {Math.Round(100.0 * counts[i] / present.Count)}");
            ws.Cells[r, a0, r, a0 + 5].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            Box(ws.Cells[r, a0, r, a0 + 5]);
            if (i % 2 == 1) Fill(ws.Cells[r, a0, r, a0 + 5], Zebra);
        }

        // ---------- Öğrenim çıktıları + Sınavın değerlendirmesi
        int ocTop = top + 1 + Math.Max(sinav.Length, Ranges.Length) + 1;
        int evalFrom = last - 6;
        int ocRows = Math.Max(c.Outcomes.Count, 1);
        // Her paragrafın başında paragraf girintisi (bölünmez boşluk: Excel baştaki boşlukları silmesin)
        const string Indent = "\u00A0\u00A0\u00A0\u00A0\u00A0";
        // [YZ] Kutuda: sınav analizi (YZ/öğretim üyesi) + kabul/düzenlenen iyileştirme önerileri + öğretim elemanının kendi değerlendirmesi
        var evalParts = new List<string>();
        // [YZ] tasarım A: sistemin hesapladığı kısa özet (çıktılar zaten soldaki tabloda)
        if (c.Report.EvaluationFacts is { } ef && (c.Exam.EvaluationJson != null || c.Exam.AiSummary != null))
        {
            var fl = new List<string>();
            if (ef.OutcomesMeasured > 0) fl.Add($"Hedefe ulaşan çıktı {ef.OutcomesReached}/{ef.OutcomesMeasured}");
            if (ef.Hardest.Count > 0) fl.Add("En zor sorular: " + string.Join(", ", ef.Hardest.Select(q => $"S{q.No} (%{q.Rate.ToString("0.#", new System.Globalization.CultureInfo("tr-TR"))})")));
            if (ef.Distractors.Count > 0) fl.Add($"Çeldiricili sorular: {Logic.EvaluationFacts.Questions(ef.Distractors)}");
            if (fl.Count > 0) evalParts.Add(string.Join(" · ", fl));
        }
        // [YZ] Genel değerlendirme bölümleri varsa kısa başlıklı satırlar; yoksa eski AiSummary + AiAction
        if (Logic.ExamEvaluation.Parse(c.Exam.EvaluationJson) is { IsEmpty: false } secs) evalParts.AddRange(Logic.ExamEvaluation.ExcelLines(secs));
        else
        {
            if (!string.IsNullOrWhiteSpace(c.Exam.AiSummary)) evalParts.Add(c.Exam.AiSummary!);
            if (!string.IsNullOrWhiteSpace(c.Exam.AiAction)) evalParts.Add(c.Exam.AiAction!);
        }
        var decided = (c.Report.Suggestions ?? new()).Where(x => x.Status is 1 or 2).ToList();
        if (decided.Count > 0)
            evalParts.Add("Kabul edilen öneriler: " + string.Join(" ", decided.Select(x =>
                "• " + (x.Status == 2 && !string.IsNullOrWhiteSpace(x.InstructorText) ? x.InstructorText : x.Text) + (x.Evidence.Length > 0 ? $" ({x.Evidence})" : ""))));
        if (!string.IsNullOrWhiteSpace(c.Report.InstructorEvaluation))
            evalParts.Add("Öğretim elemanının değerlendirmesi: " + c.Report.InstructorEvaluation);
        var analysisText = evalParts.Count == 0 ? null
            : string.Join("\n", evalParts
                .SelectMany(t => t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(p => Indent + p));

        // Değerlendirme metni kesilmez. Satır sayısı kelime kaydırmasıyla tahmin edilir. Gerçek Excel metni
        // LibreOffice'ten geniş çizdiği için ihtiyatlı: Calibri 9 ≈ 1,45 karakter / sütun genişlik birimi, satır ≈ 12 pt.
        double ColsWidth(int from, int to) => Enumerable.Range(from, to - from + 1).Sum(col => ws.Column(col).Width);
        int LinesFor(int from, int to) => analysisText == null ? 0
            : analysisText.Split('\n').Sum(p => WrappedLines(p, Math.Max(20, (int)(ColsWidth(from, to) * 1.45)))) + 1;
        // Metin sağdaki dar kutuya sığmayacak kadar uzunsa kutu, çıktı tablosunun altına tam genişlikte yerleşir.
        // Çıktı açıklamaları en fazla maxChars karakter gösterilir (uzunsa "..." ile kesilir). Tablo, en uzun gösterilen
        // açıklamanın sığacağı sütuna kadar uzar; boşta kalan alan değerlendirme kutusuna verilir.
        // Gerçek Excel'de Calibri 10 ≈ 1,3 karakter / sütun genişlik birimi (büyük harf, "M" gibi geniş karakterler dahil);
        // metnin sağında en az 3 karakterlik boşluk bırakılır. maxChars eski sabit genişliğe göre ≈ 1,15 ile tutucu.
        int maxChars = Math.Max(10, (int)(ColsWidth(2, evalFrom - 2) * 1.15));
        int longest = Math.Max(40, c.Outcomes.Count == 0 ? 0 : c.Outcomes.Max(o => { var t = OutcomeText(c, o); return Math.Min(t.Length, maxChars) + (t.Length > maxChars ? 3 : 0); }));
        int narrowLast = evalFrom - 2;
        for (int col = 3; col < evalFrom - 2; col++)
            if (ColsWidth(2, col) * 1.3 >= longest + 3) { narrowLast = col; break; }
        int narrowEvalFrom = Math.Min(narrowLast + 2, last - 3);   // tablo ile kutu arasında bir sütun boşluk

        bool wide = analysisText != null && LinesFor(narrowEvalFrom, last) * 12.0 > Math.Max(ocRows * 18.0, 15 * 12.0);
        int ocLast = wide ? last : narrowLast;
        evalFrom = wide ? evalFrom : narrowEvalFrom;

        Band(ws.Cells[ocTop, 1, ocTop, ocLast], "ÖĞRENİM ÇIKTILARI");
        if (!wide) Band(ws.Cells[ocTop, evalFrom, ocTop, last], "SINAVIN DEĞERLENDİRMESİ");
        for (int i = 0; i < ocRows; i++)
        {
            int r = ocTop + 1 + i;
            var o = i < c.Outcomes.Count ? c.Outcomes[i] : null;
            ws.Cells[r, 1].Value = o == null ? "" : OutcomeLabel(i, o);
            ws.Cells[r, 1].Style.Font.Bold = true;
            var d = ws.Cells[r, 2, r, ocLast];
            d.Merge = true;
            if (o == null) SetOrMissing(d, "", "Bu ders için öğrenim çıktısı girilmemiş");
            else d.Value = Ellipsis(OutcomeText(c, o), maxChars);
            d.Style.WrapText = false;
            Box(ws.Cells[r, 1, r, ocLast]);
            if (i % 2 == 1) Fill(ws.Cells[r, 1, r, ocLast], Zebra);
            ws.Row(r).Height = 18;
        }

        // Değerlendirme kutusunun konumu: dar düzende çıktı tablosunun sağında (gerekirse aşağı uzar),
        // geniş düzende çıktı tablosunun altında tam genişlikte.
        int evTop, evFrom;
        if (wide)
        {
            int bandRow = ocTop + ocRows + 2;
            ws.Row(bandRow - 1).Height = 8;
            Band(ws.Cells[bandRow, 1, bandRow, last], "SINAVIN DEĞERLENDİRMESİ");
            evTop = bandRow + 1;
            evFrom = 1;
        }
        else
        {
            evTop = ocTop + 1;
            evFrom = evalFrom;
        }
        int evRowsBase = wide ? 0 : ocRows;
        int evExtra = 0;
        if (analysisText != null)
        {
            double need = LinesFor(evFrom, last) * 12.0 + 4, have = evRowsBase * 18.0;
            if (need > have) evExtra = (int)Math.Ceiling((need - have) / 18.0);
            for (int i = 0; i < evExtra; i++) ws.Row(evTop + evRowsBase + i).Height = 18;
        }
        int evBottom = evTop + Math.Max(1, evRowsBase + evExtra) - 1;
        var ev = ws.Cells[evTop, evFrom, evBottom, last];
        ev.Merge = true;
        ev.Style.WrapText = true;
        ev.Style.Font.Size = 9;
        Box(ev, ExcelBorderStyle.Thin);
        if (analysisText != null)
        {
            // Sonuç raporundaki "Sınav analizi" metni (yapay zekâ / öğretim üyesi)
            ev.Value = analysisText;
            ev.Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            ev.Style.VerticalAlignment = ExcelVerticalAlignment.Top;
        }
        else
        {
            ev.Value = ocRows >= 3
                ? "Sonuç raporu sayfasında \"Sınav analizi\" oluşturulduğunda bu bölüm otomatik olarak doldurulur."
                : "Sonra eklenecek (sınav analizi)";
            ev.Style.Font.Italic = true;
            ev.Style.Font.Color.SetColor(Muted);
            ev.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            ev.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        }
        int sectionEnd = Math.Max(ocTop + ocRows, evBottom);

        // ---------- Soruların öğrenim çıktıları ile ilişkilendirilmesi
        // 2. sayfa: kendi başlık bloğu (Sayfa No 2 / 2), ardından soru tablosu, istatistikler ve grafikler
        int p2 = sectionEnd + 2;
        ws.Row(p2 - 1).PageBreak = true;
        Header(ws, c, last, 2, AnalysisPages, p2);
        int mTop = p2 + HeaderRows + 1;
        int mLast = 1 + Math.Max(q, 20);   // soru tablosu genişliği
        Band(ws.Cells[mTop, 1, mTop, mLast], "SORULARIN DERS ÖĞRENİM ÇIKTILARI İLE İLİŞKİLENDİRİLMESİ");
        ws.Cells[mTop + 1, 1].Value = "SORU NO";
        SoftHead(ws.Cells[mTop + 1, 1, mTop + 1, mLast]);
        for (int k = 1; k <= q; k++) ws.Cells[mTop + 1, 1 + k].Value = k;
        int mRows = Math.Max(c.Outcomes.Count, 1);
        for (int i = 0; i < mRows; i++)
        {
            int r = mTop + 2 + i;
            var o = i < c.Outcomes.Count ? c.Outcomes[i] : null;
            ws.Cells[r, 1].Value = o == null ? "—" : OutcomeLabel(i, o);
            ws.Cells[r, 1].Style.Font.Bold = true;
            if (o != null && c.OutcomeQuestions.TryGetValue(o.Id, out var qs))
            {
                ws.Cells[r, 2, r, mLast].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                Box(ws.Cells[r, 1, r, mLast]);
                if (i % 2 == 1) Fill(ws.Cells[r, 1, r, mLast], Zebra);
                // [YZ] hücreye öncelik numarası, zemin öncelik renginin açık tonu
                foreach (var (qn, pri) in qs.Where(x => x.Key <= q))
                {
                    var cell = ws.Cells[r, 1 + qn];
                    var (bg, _, fg) = OutcomePriorityColors.Of(pri);
                    cell.Value = pri;
                    cell.Style.Font.Bold = true;
                    cell.Style.Font.Color.SetColor(ColorTranslator.FromHtml(fg));
                    Fill(cell, ColorTranslator.FromHtml(bg));
                }
                continue;
            }
            ws.Cells[r, 2, r, mLast].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            Box(ws.Cells[r, 1, r, mLast]);
            if (i % 2 == 1) Fill(ws.Cells[r, 1, r, mLast], Zebra);
        }
        // [YZ] matris lejantı (matris ile soru istatistikleri arasındaki boş satır)
        {
            var lg = ws.Cells[mTop + 2 + mRows, 1, mTop + 2 + mRows, last];
            lg.Merge = true;
            lg.Value = "* Hücredeki sayı sorunun o çıktı için önceliğidir:  1 = en çok eşleşen çıktı   ·   2 = en çok uyuşan ikinci çıktı   ·   3 = diğer uyuşan çıktılar";
            lg.Style.Font.Italic = true;
            lg.Style.Font.Size = 9;
            lg.Style.Font.Color.SetColor(Muted);
            lg.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        }

        // ---------- Sorunun puanı / sınıf ortalaması / zorluk derecesi
        int sTop = mTop + 2 + mRows + 1;
        ws.Cells[sTop, 1].Value = "SORUNUN";
        SoftHead(ws.Cells[sTop, 1, sTop, mLast]);
        for (int k = 1; k <= q; k++) ws.Cells[sTop, 1 + k].Value = k;

        var mainStats = rep.Booklets.FirstOrDefault()?.Questions ?? new List<QuestionStatDto>();
        int rPoint = sTop + 1, rAvg = sTop + 2, rDiff = sTop + 3;
        ws.Cells[rPoint, 1].Value = "Puanı";
        ws.Cells[rAvg, 1].Value = AvgLabel;
        ws.Cells[rDiff, 1].Value = DiffLabel;
        for (int k = 1; k <= q; k++)
        {
            var st = mainStats.FirstOrDefault(x => x.QuestionNo == k);
            double max = st?.MaxPoints ?? 0, avg = st?.AverageScore ?? 0;
            ws.Cells[rPoint, 1 + k].Value = Math.Round(max, 2);
            ws.Cells[rAvg, 1 + k].Value = Math.Round(avg, 2);
            ws.Cells[rAvg, 1 + k].Style.Numberformat.Format = "0.00";
            int diff = Difficulty(max <= 0 ? 0 : avg / max);
            ws.Cells[rDiff, 1 + k].Value = diff;
            if (diff >= 5) ws.Cells[rDiff, 1 + k].Style.Font.Color.SetColor(Red);
        }
        for (int r = rPoint; r <= rDiff; r++)
        {
            ws.Cells[r, 1].Style.Font.Bold = true;
            ws.Cells[r, 1].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
            ws.Cells[r, 2, r, mLast].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            ws.Cells[r, 2, r, mLast].Style.Font.Size = 9;
            Box(ws.Cells[r, 1, r, mLast]);
        }
        Fill(ws.Cells[rAvg, 1, rAvg, mLast], Zebra);
        var legend = ws.Cells[rDiff + 1, 1, rDiff + 1, last];
        legend.Merge = true;
        legend.Value = "* Zorluk derecesi (sınıf ortalamasının soru puanına oranı):  Çok Kolay 1 (%80+)   ·   Kolay 2 (%60–80)   ·   Orta 3 (%40–60)   ·   Zor 4 (%20–40)   ·   Çok Zor 5 (%20 altı)";
        legend.Style.Font.Italic = true;
        legend.Style.Font.Size = 9;
        legend.Style.Font.Color.SetColor(Muted);
        legend.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

        // ---------- Grafikler
        int cTop = rDiff + 3;
        int chartRows = 15;

        // Histogram verisi: gizli asistan sütunlar (artan sırada)
        int hx = last + 3;
        var asc = Ranges.Reverse().ToArray();
        var ascCounts = counts.Reverse().ToArray();
        for (int i = 0; i < asc.Length; i++)
        {
            ws.Cells[cTop + i, hx].Value = asc[i].Min == 0 ? "0-15" : $"{asc[i].Min}-{asc[i].Max}";
            ws.Cells[cTop + i, hx + 1].Value = present.Count == 0 ? 0 : Math.Round(100.0 * ascCounts[i] / present.Count);
        }
        ws.Column(hx).Hidden = true;
        ws.Column(hx + 1).Hidden = true;

        var c1 = (ExcelBarChart)ws.Drawings.AddChart("sorular", eChartType.ColumnClustered);
        c1.Title.Text = "Sorulara Göre Ortalama Puanlar";
        c1.Title.Font.Size = 11;
        c1.Title.Font.Bold = true;
        var s1 = c1.Series.Add(ws.Cells[rPoint, 2, rPoint, 1 + q], ws.Cells[sTop, 2, sTop, 1 + q]);
        s1.Header = "Soru puanı";
        s1.Fill.Color = ColorTranslator.FromHtml("#E7E5E4");
        var s2 = c1.Series.Add(ws.Cells[rAvg, 2, rAvg, 1 + q], ws.Cells[sTop, 2, sTop, 1 + q]);
        s2.Header = "Sınıf ortalaması";
        s2.Fill.Color = ChartBar;
        c1.Overlap = 100;
        c1.GapWidth = 50;
        c1.Legend.Position = eLegendPosition.Bottom;
        c1.YAxis.MinValue = 0;
        // Yerleşim sütunlara göre: soldaki grafik A..split, sağdaki split+1..son sütun (piksel kaydırması
        // sütun genişliğini aşınca Excel'de kesiliyor ve grafikler üst üste biniyordu)
        int split = 1 + (int)Math.Round(qc * 0.58);
        Anchor(c1, cTop - 1, 0, cTop - 1 + chartRows, split);

        var c2 = (ExcelBarChart)ws.Drawings.AddChart("histogram", eChartType.ColumnClustered);
        c2.Title.Text = "Tüm Notlar İçin Histogram (%)";
        c2.Title.Font.Size = 11;
        c2.Title.Font.Bold = true;
        var h = c2.Series.Add(ws.Cells[cTop, hx + 1, cTop + asc.Length - 1, hx + 1], ws.Cells[cTop, hx, cTop + asc.Length - 1, hx]);
        h.Header = "Yüzde";
        h.Fill.Color = ChartBar;
        c2.GapWidth = 60;
        c2.Legend.Remove();
        c2.YAxis.MinValue = 0;
        c2.YAxis.MaxValue = 100;
        c2.DataLabel.ShowValue = true;
        c2.ShowHiddenData = true;   // veri gizli asistan sütunlarda
        Anchor(c2, cTop - 1, split + 1, cTop - 1 + chartRows, last);

        // ---------- İmza
        int sig = cTop + chartRows + 1;
        var who = ws.Cells[sig, last - 10, sig, last];
        who.Merge = true;
        who.Value = c.Instructor;
        who.Style.Font.Bold = true;
        who.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        var lbl = ws.Cells[sig + 1, last - 10, sig + 1, last];
        lbl.Merge = true;
        lbl.Value = "Dersin Öğretim Elemanı";
        lbl.Style.Font.Color.SetColor(Muted);
        lbl.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        who.Style.Border.Top.Style = ExcelBorderStyle.Thin;
        who.Style.Border.Top.Color.SetColor(Line);

        Print(ws, last, sig + 1);
    }

    /// <summary>Grafiği hücrelere sabitler: (satır, sütun) 0 tabanlı, "to" hariç.</summary>
    private static void Anchor(ExcelChart chart, int fromRow, int fromCol, int toRow, int toCol)
    {
        chart.SetPosition(fromRow, 0, fromCol, 0);
        chart.To.Row = toRow; chart.To.RowOff = 0;
        chart.To.Column = toCol; chart.To.ColumnOff = 0;
    }

    /// <summary>Sınıf ortalamasının soru puanına oranına göre zorluk: 1 çok kolay … 5 çok zor.</summary>
    public static int Difficulty(double ratio) => ratio >= 0.8 ? 1 : ratio >= 0.6 ? 2 : ratio >= 0.4 ? 3 : ratio >= 0.2 ? 4 : 5;

    // ================================================================ LİSTE

    // A4 yatay, kenar boşlukları düşülmüş yazdırılabilir alan (Print ile aynı boşluklar)
    private const double PrintableWidthPx = (11.69 - 0.6) * 96;     // ≈ 1065 px
    private const double PrintableHeightPt = (8.27 - 0.95) * 72;    // ≈ 527 pt
    private const double ListRowPt = 16, ListHeadPt = 20;

    /// <summary>
    /// Öğrenci listesi. Sayfa bölmeleri önceden hesaplanır: her yazdırılan sayfanın başına başlık bloğu
    /// (kendi "Sayfa No" değeriyle) ve sütun başlıkları yazılır.
    /// </summary>
    private static void BuildList(ExcelWorksheet ws, Context c)
    {
        var e = c.Exam;
        var rep = c.Report;
        int q = Math.Max(1, e.QuestionCount);
        int first = 5;                 // S1 sütunu
        int last = Math.Max(first + q - 1, 4 + 12);
        int tableLast = first + q - 1;

        ws.Column(1).Width = 4.5;      // SN
        ws.Column(2).Width = 12;       // No
        ws.Column(3).Width = 28;       // Ad Soyad
        ws.Column(4).Width = 7.5;      // Puan
        for (int col = first; col <= last; col++) ws.Column(col).Width = q > 30 ? 3.6 : 4.4;

        var students = rep.Students
            .OrderBy(s => s.Absent)
            .ThenByDescending(s => s.FinalScore)
            .ThenBy(s => s.FullName, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), false))
            .ToList();
        var present = students.Where(s => !s.Absent).ToList();

        // ---- Ölçek ve sayfa başına satır sayısı
        double widthPx = Enumerable.Range(1, last).Sum(col => ws.Column(col).Width * 7 + 5);
        int scale = Math.Clamp((int)Math.Floor(PrintableWidthPx * 100 / widthPx), 40, 100);
        double avail = PrintableHeightPt * 100 / scale * 0.95;          // %5 pay
        double headerPt = 5 * 17 + 6;                                   // başlık bloğu
        int perFirst = Math.Max(5, (int)((avail - headerPt - 15 - 20 - 15 - ListHeadPt - 15) / ListRowPt));
        int perNext = Math.Max(5, (int)((avail - headerPt - 15 - ListHeadPt) / ListRowPt));
        int pages = students.Count <= perFirst ? 1 : 1 + (int)Math.Ceiling((students.Count - perFirst) / (double)perNext);

        Header(ws, c, last, 1, pages);

        // Sorulara göre ortalama puanlar (yalnızca 1. sayfada)
        int avgRow = 8;
        var label = ws.Cells[avgRow, 1, avgRow, 3];
        Band(label, "SORULARA GÖRE ORTALAMA PUANLAR");
        label.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        ws.Cells[avgRow, 4].Value = present.Count == 0 ? 0 : Math.Round(present.Average(s => s.FinalScore), 2);
        for (int k = 0; k < q; k++)
            ws.Cells[avgRow, first + k].Value = present.Count == 0 ? 0 : Math.Round(present.Average(s => k < s.Answers.Count ? s.Answers[k].Score : 0), 2);
        var avgCells = ws.Cells[avgRow, 4, avgRow, tableLast];
        avgCells.Style.Numberformat.Format = "0.00";
        avgCells.Style.Font.Bold = true;
        avgCells.Style.Font.Size = 8;
        avgCells.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        ws.Cells[avgRow, 4].Style.Font.Size = 10;
        Fill(avgCells, AccentSoft);
        Box(ws.Cells[avgRow, 1, avgRow, tableLast]);
        ws.Row(avgRow).Height = 20;

        void ColumnHeads(int row)
        {
            var heads = new[] { "SN", "ÖĞR. NO", "ÖĞRENCİ ADI SOYADI", "PUAN" };
            for (int i = 0; i < heads.Length; i++) ws.Cells[row, i + 1].Value = heads[i];
            for (int k = 0; k < q; k++) ws.Cells[row, first + k].Value = $"S{k + 1}";
            var r = ws.Cells[row, 1, row, tableLast];
            r.Style.Font.Bold = true;
            r.Style.Font.Color.SetColor(Color.White);
            r.Style.Fill.PatternType = ExcelFillStyle.Solid;
            r.Style.Fill.BackgroundColor.SetColor(Accent);
            r.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            r.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            ws.Cells[row, first, row, tableLast].Style.Font.Size = 8;
            ws.Row(row).Height = ListHeadPt;
        }

        int firstHead = 10;
        ColumnHeads(firstHead);
        int r = firstHead + 1, blockStart = firstHead, page = 1, onPage = 0;
        for (int i = 0; i < students.Count; i++)
        {
            if (onPage == (page == 1 ? perFirst : perNext))
            {
                // Sayfa sonu: bloğu çerçevele, yeni sayfaya başlık + sütun başlıkları yaz
                Box(ws.Cells[blockStart, 1, r - 1, tableLast]);
                ws.Row(r - 1).PageBreak = true;
                page++;
                Header(ws, c, last, page, pages, r);
                r += HeaderRows + 1;
                ColumnHeads(r);
                blockStart = r;
                r++;
                onPage = 0;
            }

            var s = students[i];
            ws.Cells[r, 1].Value = i + 1;
            ws.Cells[r, 2].Value = s.StudentNo;
            ws.Cells[r, 3].Value = s.FullName;
            if (s.Absent) ws.Cells[r, 4].Value = "G";
            else ws.Cells[r, 4].Value = s.FinalScore;
            ws.Cells[r, 4].Style.Font.Bold = true;
            ws.Cells[r, 4].Style.Numberformat.Format = "0.##";
            for (int k = 0; k < q; k++)
            {
                if (s.Absent || k >= s.Answers.Count) continue;
                var a = s.Answers[k];
                var cell = ws.Cells[r, first + k];
                cell.Value = a.Score;
                cell.Style.Numberformat.Format = "0.##";
                if (a.Score <= 0) cell.Style.Font.Color.SetColor(ColorTranslator.FromHtml("#A8A29E"));
            }
            var row = ws.Cells[r, 1, r, tableLast];
            row.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            ws.Cells[r, 3].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            ws.Cells[r, first, r, tableLast].Style.Font.Size = 9;
            if (i % 2 == 1) Fill(row, Zebra);
            row.Style.Border.Bottom.Style = ExcelBorderStyle.Hair;
            row.Style.Border.Bottom.Color.SetColor(Line);
            if (s.Absent) ws.Cells[r, 1, r, 4].Style.Font.Color.SetColor(Muted);
            ws.Row(r).Height = ListRowPt;
            r++;
            onPage++;
        }
        Box(ws.Cells[blockStart, 1, Math.Max(r - 1, blockStart + 1), tableLast]);

        int lastRow = Math.Max(r, blockStart + 2);
        var note = ws.Cells[lastRow, 1, lastRow, last];
        note.Merge = true;
        note.Value = "G: Sınava girmedi.   Puan: bonus ve proje notları dahil nihai puandır; soru sütunları öğrencinin kendi kitapçığındaki soru sırasına göredir.";
        note.Style.Font.Size = 8;
        note.Style.Font.Italic = true;
        note.Style.Font.Color.SetColor(Muted);

        ws.View.FreezePanes(firstHead + 1, first);
        Print(ws, last, lastRow, scale);
    }

    // ================================================================ İOK KAĞIT

    private static void BuildIok(ExcelWorksheet ws, Context c)
    {
        int last = 20;
        ws.Column(1).Width = 26;
        for (int col = 2; col <= last; col++) ws.Column(col).Width = 6;
        Header(ws, c, last, 1, 1);
        var r = ws.Cells[9, 1, 14, last];
        r.Merge = true;
        r.Value = "İOK KAĞIT\n\nBu sayfa daha sonra eklenecektir.";
        r.Style.WrapText = true;
        r.Style.Font.Size = 12;
        r.Style.Font.Color.SetColor(Muted);
        r.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        r.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        r.Style.Border.BorderAround(ExcelBorderStyle.Dashed, Line);
        Print(ws, last, 15);
    }

    // ================================================================ asistanlar

    /// <summary>Veri olması gereken ama boş gelen hücre.</summary>
    private const string NoData = "Veri çekilemedi";
    /// <summary>Henüz sistemde karşılığı olmayan alan.</summary>
    private const string Later = "Sonra eklenecek";

    /// <summary>Değer boşsa yerine soluk italik açıklama yazar ("Veri çekilemedi" / "Sonra eklenecek").</summary>
    private static void SetOrMissing(ExcelRange cell, string? value, string missing)
    {
        if (!string.IsNullOrWhiteSpace(value) && value != Later)
        {
            cell.Value = value;
            return;
        }
        cell.Value = value == Later ? Later : missing;
        cell.Style.Font.Italic = true;
        cell.Style.Font.Size = 9;
        cell.Style.Font.Color.SetColor(Muted);
    }

    /// <summary>
    /// Calibri'de bir yazının Excel sütun genişliği birimi cinsinden yaklaşık genişliği (+ padChars ortalama karakter boşluk).
    /// Karakter genişlikleri Calibri'nin em ölçüleridir; Excel birimi = varsayılan yazı tipindeki (Calibri 11) "0" genişliği ≈ 7 px.
    /// </summary>
    internal static double TextWidth(string text, double sizePt, bool bold = false, int padChars = 0)
    {
        static double Em(char ch) => ch switch
        {
            ' ' => .226, '.' or ',' => .252, ':' or ';' => .268, '-' or '–' => .306, '*' => .498, '(' or ')' => .303, '/' => .386,
            >= '0' and <= '9' => .507,
            'I' or 'İ' => .252, 'J' => .319, 'L' => .42, 'M' => .855, 'W' => .89, 'O' or 'Ö' or 'Q' or 'G' or 'Ğ' => .65,
            'D' or 'H' or 'N' or 'U' or 'Ü' => .63, 'C' or 'Ç' => .533, 'S' or 'Ş' or 'F' or 'Z' => .46,
            >= 'A' and <= 'Z' => .53,
            'i' or 'ı' or 'l' or 'j' => .233, 'f' or 't' or 'r' => .34, 'm' => .8, 'w' => .715, 's' or 'ş' or 'z' or 'c' or 'ç' => .41,
            _ when char.IsUpper(ch) => .55,
            _ when char.IsLetter(ch) => .5,
            _ => .5,
        };
        double em = text.Sum(Em) + padChars * .5;
        double px = em * sizePt * (bold ? 1.05 : 1.0) * 96 / 72;
        return (px + 8) / 7.0;   // + hücre iç boşluğu
    }

    // 2. sayfa istatistik satırı başlıkları (1. sütun dar kalsın diye kısa; açıklaması tablonun altında)
    private const string AvgLabel = "Sınıf Ort.";
    private const string DiffLabel = "Zorluk Der. *";

    /// <summary>Çıktı satır etiketi (1. ve 2. sayfada aynı): "1. D.Ö.Ç.1".</summary>
    private static string OutcomeLabel(int i, LearningOutcome o) => $"{i + 1}. {o.Code}";

    /// <summary>
    /// [YZ] Çıktı açıklaması + sürüm (v2'den itibaren) + başarı. Başarı rapor ekranıyla aynı hesaptan gelir
    /// (<see cref="OutcomeCalculator"/>): "Ölçülmedi", "Yetersiz veri" ya da yüzde.
    /// </summary>
    private static string OutcomeText(Context c, LearningOutcome o)
    {
        var st = c.Report.Outcomes.FirstOrDefault(x => x.OutcomeId == o.Id);
        var tail = st == null ? "" : st.Status switch
        {
            "NotMeasured" => " — Ölçülmedi",
            "InsufficientData" => $" — Başarı: %{st.SuccessRate:0.#} (yetersiz veri)",
            _ => $" — Başarı: %{st.SuccessRate:0.#}",
        };
        var ver = o.Version > 1 ? $" (v{o.Version})" : "";
        return o.Description + ver + tail;
    }

    /// <summary>Metnin kelime kaydırmasıyla kaç satır tutacağı (bir satıra en fazla perLine karakter).</summary>
    internal static int WrappedLines(string text, int perLine)
    {
        int lines = 1, len = 0;
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int wl = Math.Min(w.Length, perLine);
            if (len == 0) len = wl;
            else if (len + 1 + wl <= perLine) len += 1 + wl;
            else { lines++; len = wl; }
        }
        return lines;
    }

    private static string Ellipsis(string s, int max)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length <= max ? s : s[..Math.Max(1, max - 3)].TrimEnd() + "...";
    }

    private static string ClassText(string level)
        => string.IsNullOrWhiteSpace(level) ? "" : System.Text.RegularExpressions.Regex.IsMatch(level.Trim(), "^\\d$") ? $"{level.Trim()}. Sınıf" : level.Trim();

    private static void Fill(ExcelRange r, Color color)
    {
        r.Style.Fill.PatternType = ExcelFillStyle.Solid;
        r.Style.Fill.BackgroundColor.SetColor(color);
    }

    private static void Merge(ExcelWorksheet ws, int row, int from, int to, object value)
    {
        var r = ws.Cells[row, from, row, to];
        r.Merge = true;
        r.Value = value;
    }
}
