using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services.Reports;

public enum ReportKind { Exam, Students, Outcomes, Improvement }
public enum ReportFormatKind { Pdf, Docx, Xlsx }

/// <summary>
/// [RAPOR] Rapor türü × biçim → dosya. Sayılar ReportService'in ekrana verdiği aynı ReportDto'dan alınır;
/// burada yeniden hesaplama yapılmaz.
/// </summary>
public class ReportExportService
{
    private readonly AppDbContext _db;
    private readonly ReportService _reports;
    private readonly ImprovementService _improvement;

    public ReportExportService(AppDbContext db, ReportService reports, ImprovementService improvement)
    {
        _db = db;
        _reports = reports;
        _improvement = improvement;
    }

    public static bool TryParseFormat(string? s, out ReportFormatKind f)
    {
        switch (s?.ToLowerInvariant())
        {
            case "pdf": f = ReportFormatKind.Pdf; return true;
            case "docx": f = ReportFormatKind.Docx; return true;
            case "xlsx": f = ReportFormatKind.Xlsx; return true;
            default: f = default; return false;
        }
    }

    public static string ContentType(ReportFormatKind f) => f switch
    {
        ReportFormatKind.Pdf => "application/pdf",
        ReportFormatKind.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };

    public static byte[] Render(ReportDocument doc, ReportFormatKind f) => f switch
    {
        ReportFormatKind.Pdf => PdfReportWriter.Write(doc),
        ReportFormatKind.Docx => WordReportWriter.Write(doc),
        _ => ExcelTableReportWriter.Write(doc),
    };

    private async Task<string> InstructorsAsync(int courseId)
    {
        var users = await _db.CourseInstructors.Where(ci => ci.CourseId == courseId).Select(ci => ci.User).ToListAsync();
        return string.Join(", ", users.OrderBy(u => u.FullName).Select(u => u.DisplayName));
    }

    /// <summary>Sınav düzeyindeki raporlar (sınav, öğrenci performansı, öğrenme çıktısı). exam: ExamService.IncludeAll ile yüklenmiş olmalı.</summary>
    public async Task<ReportDocument> BuildExamDocumentAsync(Exam exam, ReportKind kind, ReportViewer viewer = ReportViewer.Writer, bool identified = false)
    {
        var full = await _reports.BuildAsync(exam);
        var report = ReportAccess.Redact(full with { Anomalies = ReportAccess.Anomalies(full), Viewer = viewer.ToString() }, viewer);
        var title = kind switch
        {
            ReportKind.Students => "Öğrenci Performans Raporu",
            ReportKind.Outcomes => "Ders Öğrenme Çıktısı Raporu",
            _ => "Sınav Raporu",
        };
        var header = ReportBuilders.HeaderFor(title, exam.Course, await InstructorsAsync(exam.CourseId), OpticalParser.ExamTypeName(exam.Type), DateTime.Now);
        return kind switch
        {
            ReportKind.Students => ReportBuilders.Students(report, header, identified && viewer == ReportViewer.Writer),
            ReportKind.Outcomes => ReportBuilders.Outcomes(report, header, await OutcomeContextAsync(exam)),
            _ => ReportBuilders.Exam(report, header),
        };
    }

    /// <summary>
    /// Öğrenme çıktısı raporunun ek bağlamı: Bologna kataloğundan çıktı → PÇ ilişkisi; karşılaştırma için dersin bu dönemdeki
    /// diğer tamamlanmış sınavları ve önceki dönemde aynı türdeki sınav (yalnızca raporu gönderilmiş olanlar).
    /// </summary>
    private async Task<ReportBuilders.OutcomeContext> OutcomeContextAsync(Exam exam)
    {
        var course = exam.Course;
        var code = course.Code.Trim().ToUpperInvariant();
        Dictionary<string, List<int>>? pc = null;
        if (course.DepartmentId is int deptId)
        {
            var cat = await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes)
                .Where(c => c.DepartmentId == deptId && c.Code.ToUpper() == code).FirstOrDefaultAsync();
            if (cat != null)
                pc = cat.Outcomes.GroupBy(o => ReportCenterLogic.OutcomeKey(o.Code))
                    .ToDictionary(g => g.Key, g => ReportCenterLogic.ParsePc(g.First().ProgramOutcomes));
        }

        var comparisons = new List<(string, Dictionary<string, double>)>();
        var others = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course))
            .Where(e => e.CourseId == exam.CourseId && e.Id != exam.Id && e.CompletedStep >= 5).OrderBy(e => e.Type).ToListAsync();
        foreach (var o in others)
            comparisons.Add(($"{OpticalParser.ExamTypeName(o.Type)}", await RatesAsync(o)));

        var previous = await _db.Courses.AsNoTracking()
            .Where(c => c.Id != course.Id && c.Code.ToUpper() == code && c.DepartmentId == course.DepartmentId).ToListAsync();
        var prev = previous.Where(c => TermIndex(c.AcademicYear, c.Semester) < TermIndex(course.AcademicYear, course.Semester))
            .OrderByDescending(c => TermIndex(c.AcademicYear, c.Semester)).FirstOrDefault();
        if (prev != null)
        {
            var pe = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course))
                .Where(e => e.CourseId == prev.Id && e.Type == exam.Type && e.CompletedStep >= 5 && e.ReportStatus != ReportStatus.Draft).FirstOrDefaultAsync();
            if (pe != null)
                comparisons.Add(($"{prev.AcademicYear} {(prev.Semester == Semester.Guz ? "Güz" : prev.Semester == Semester.Bahar ? "Bahar" : "Yaz")} {OpticalParser.ExamTypeName(pe.Type)}", await RatesAsync(pe)));
        }
        return new ReportBuilders.OutcomeContext(pc, comparisons);
    }

    private static int TermIndex(string year, Semester s) => ImprovementService.TermKey(year, s);

    private async Task<Dictionary<string, double>> RatesAsync(Exam e)
    {
        var r = await _reports.BuildAsync(e);
        return r.Outcomes.Where(o => o.Status != "NotMeasured")
            .GroupBy(o => ReportCenterLogic.OutcomeKey(o.Code)).ToDictionary(g => g.Key, g => g.First().SuccessRate);
    }

    public async Task<ReportDocument> BuildImprovementDocumentAsync(Course course, bool releasedOnly = false)
    {
        // [RAPOR] releasedOnly: başkan/dekan bakışında Taslak sınavların analiz metinleri belgeye girmez
        var exams = await ExamService.IncludeAll(_db.Exams.Include(e => e.Course))
            .Where(e => e.CourseId == course.Id && e.CompletedStep >= 5 && (!releasedOnly || e.ReportStatus != ReportStatus.Draft)).OrderBy(e => e.Type).ToListAsync();
        var texts = new List<ReportBuilders.ImprovementExam>();
        foreach (var e in exams)
        {
            var r = await _reports.BuildAsync(e);
            texts.Add(new($"{OpticalParser.ExamTypeName(e.Type)}", r with { Anomalies = ReportAccess.Anomalies(r) }));
        }
        var actions = (await _improvement.GetAsync(course, releasedOnly)).Actions.OrderBy(a => a.AcademicYear).ThenBy(a => a.Semester).ThenBy(a => a.Id).ToList();
        var header = ReportBuilders.HeaderFor("İyileştirme Raporu", course, await InstructorsAsync(course.Id), "Tüm sınavlar", DateTime.Now);
        return ReportBuilders.Improvement(texts, actions, header, course.AcademicYear, course.Semester);
    }

    public static string FileName(Course course, string? suffix, ReportDocument doc, ReportFormatKind f)
        => $"{course.Code}_{suffix}{(suffix == null ? "" : "_")}{doc.FileName}.{f.ToString().ToLowerInvariant()}";
}
