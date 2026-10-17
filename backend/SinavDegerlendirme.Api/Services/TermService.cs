using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>Dönem değerlendirme: vize + final/bütünleme → dönem puanı → harf notu.</summary>
public class TermService
{
    private readonly AppDbContext _db;
    public TermService(AppDbContext db) => _db = db;

    private static bool Done(IEnumerable<Exam> exams, ExamType t) => exams.Any(e => e.Type == t && e.CompletedStep >= 5);

    /// <summary>En az iki sınav: Vize + Final veya Vize + Bütünleme tamamlanmış olmalı.</summary>
    public static bool CanEvaluate(IEnumerable<Exam> exams)
        => Done(exams, ExamType.Vize) && (Done(exams, ExamType.Final) || Done(exams, ExamType.Butunleme));

    public async Task<List<GradeRange>> ActiveRangesAsync()
    {
        var scheme = await _db.GradingSchemes.Include(s => s.Ranges).FirstOrDefaultAsync(s => s.IsActive)
                     ?? await _db.GradingSchemes.Include(s => s.Ranges).FirstAsync();
        return scheme.Ranges.OrderByDescending(r => r.Min).ToList();
    }

    public async Task<TermDto> BuildAsync(Course course)
    {
        var exams = await _db.Exams.Include(e => e.Results).Where(e => e.CourseId == course.Id).ToListAsync();
        var settings = await _db.SystemSettings.FirstAsync();
        var ranges = await ActiveRangesAsync();
        var rangeDtos = ranges.Select(r => new GradeRangeDto(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList();

        if (!CanEvaluate(exams))
            return new TermDto(false, "Dönem değerlendirmesi için Vize ve Final (ya da Vize ve Bütünleme) sınav girişlerinin tamamlanmış olması gerekir.",
                settings.MidtermWeight, settings.FinalWeight, settings.MakeupRule, false, rangeDtos, new(), new());

        List<TermExamScore>? Scores(ExamType t)
        {
            var e = exams.FirstOrDefault(x => x.Type == t && x.CompletedStep >= 5);
            return e?.Results.Select(r => new TermExamScore(r.StudentNo, r.FullName, r.FinalScore, r.Absent)).ToList();
        }

        var makeup = Scores(ExamType.Butunleme);
        var rows = TermCalculator.Calculate(Scores(ExamType.Vize), Scores(ExamType.Final), makeup,
            settings.MidtermWeight, settings.FinalWeight, settings.MakeupRule, ranges);

        var counts = ranges.Select(r => new LetterCountDto(r.Letter, rows.Count(x => x.Letter == r.Letter))).ToList();
        return new TermDto(true, null, settings.MidtermWeight, settings.FinalWeight, settings.MakeupRule,
            makeup != null, rangeDtos, rows, counts);
    }

    /// <summary>
    /// Excel: Öğrenci No | Ad Soyad | Vize (Puan) | Final (Puan) | [Bütünleme (Puan)] | Final (Harf)
    /// Sınava girmeyen öğrenci için "G" yazılır.
    /// </summary>
    public static byte[] ToExcel(Course course, TermDto term)
    {
        using var wb = new XLWorkbook();
        var headers = new List<string> { "Öğrenci No", "Ad Soyad", "Vize (Puan)", "Final (Puan)" };
        if (term.HasMakeup) headers.Add("Bütünleme (Puan)");
        headers.Add("Final (Harf)");

        static object? Cell(double? score, bool absent) => absent ? "G" : score;

        var rows = term.Rows.Select(r =>
        {
            var cells = new List<object?> { r.StudentNo, r.FullName, Cell(r.Midterm, r.MidtermAbsent), Cell(r.Final, r.FinalAbsent) };
            if (term.HasMakeup) cells.Add(Cell(r.Makeup, r.MakeupAbsent));
            cells.Add(r.Letter ?? "");
            return cells.ToArray();
        });

        var ws = ExcelService.AddTable(wb, "Dönem Notları", headers, rows);
        // Harf notu başlığına not aralıklarını açıklama olarak ekle (fareyle üzerine gelince görünür)
        var letterHeader = ws.Cell(1, headers.Count);
        letterHeader.GetComment().AddText(string.Join("\n", term.Ranges.Select(r => $"{r.Letter} = {r.Min}–{r.Max} {r.Description}")));

        ExcelService.AddTable(wb, "Not Aralıkları", new[] { "Harf", "Alt", "Üst", "Açıklama", "Katsayı" },
            term.Ranges.Select(r => new object?[] { r.Letter, r.Min, r.Max, r.Description, r.Coefficient }));

        ExcelService.AddTable(wb, "Bilgi", new[] { "Bilgi", "Değer" }, new List<object?[]>
        {
            new object?[] { "Ders", $"{course.Code} — {course.Name}" },
            new object?[] { "Akademik Yıl", course.AcademicYear },
            new object?[] { "Vize Ağırlığı (%)", term.MidtermWeight },
            new object?[] { "Final / Bütünleme Ağırlığı (%)", term.FinalWeight },
            new object?[] { "Bütünleme Kuralı", term.MakeupRule == MakeupRule.MakeupReplacesFinal ? "Bütünleme esas alınır" : "Final ve bütünlemeden yüksek olan alınır" },
        });

        return ExcelService.Save(wb);
    }
}
