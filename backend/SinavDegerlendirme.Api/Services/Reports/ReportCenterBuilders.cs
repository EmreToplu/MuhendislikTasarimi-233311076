using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using F = SinavDegerlendirme.Api.Logic.ReportFormat;

namespace SinavDegerlendirme.Api.Services.Reports;

/// <summary>[RAPOR] Rapor merkezi belgeleri (PDF/Word/Excel).</summary>
public static class ReportCenterBuilders
{
    private static string Sem(Semester? s) => s == null ? "Tüm dönemler" : ReportBuilders.SemesterName(s.Value);
    private static string YearText(string year) => year == "all" ? "Tüm yıllar" : year;

    /// <summary>MÜDEK / akreditasyon kanıt dosyası: PÇ başarımı ve (başkan için) derslerin DÖÇ başarımı ile DÖÇ-PÇ ilişkisi.</summary>
    public static ReportDocument Accreditation(AccreditationDto r)
    {
        var header = new ReportHeader("Akreditasyon Kanıt Dosyası", YearText(r.Year), Sem(r.Semester), r.DepartmentName, r.DepartmentName,
            F.Missing, "Tüm dersler", F.Date(r.ReportDate), new List<(string, string)>
            {
                ("Akademik yıl", YearText(r.Year)), ("Dönem", Sem(r.Semester)), ("Bölüm", r.DepartmentName), ("Rapor tarihi", F.Date(r.ReportDate)),
            });
        var doc = new ReportDocument { Header = header, Landscape = true, FileName = "Akreditasyon_Kanit_Dosyasi" };

        if (!r.HasProgramOutcomes)
            doc.Add("Program çıktıları", new ParagraphBlock("Bölümün program çıktıları henüz Bologna'dan aktarılmadı. Bölüm yönetiminde Bologna aktarımını yeniden çalıştırın.", Muted: true));
        else
            doc.Add("Program çıktılarının (PÇ) başarımı", new TableBlock(null,
                new[] { "PÇ", "Açıklama", "Başarım", "İlişkili DÖÇ", "Ders", "Dersler", "Durum" },
                r.Programs.Select(p => new Cell[]
                {
                    p.Code, p.Description, new(F.Percent(p.Rate), p.Rate), new(p.OutcomeCount.ToString(), p.OutcomeCount),
                    new(p.CourseCount.ToString(), p.CourseCount), string.Join(", ", p.Courses),
                    p.Rate == null ? "Ölçülmedi" : p.BelowThreshold ? "Eşik altı" : "Ulaşıldı",
                }).ToList(),
                new[] { false, false, true, true, true, false, false }),
                new ParagraphBlock($"PÇ başarımı: PÇ ile ilişkili bütün ders öğrenme çıktılarının (gönderilmiş sınav raporlarından) başarı oranlarının eşit ağırlıklı ortalamasıdır. DÖÇ-PÇ ilişkisi Bologna ders ayrıntısındaki ilişki tablosundan alınır. Eşik: %{F.Num(r.Threshold, 0)}.", Muted: true));

        if (r.Courses.Count > 0)
        {
            var rows = new List<Cell[]>();
            foreach (var c in r.Courses)
                foreach (var o in c.Outcomes)
                    rows.Add(new Cell[]
                    {
                        $"{c.Code} {c.Name}", $"{c.AcademicYear} {ReportBuilders.SemesterName(c.Semester)}", o.Code, o.Description,
                        new(F.Percent(o.Rate), o.Rate), o.ProgramOutcomes.Count == 0 ? F.Missing : string.Join(", ", o.ProgramOutcomes.Select(n => "PÇ " + n)),
                        o.Status == "Ok" ? (o.BelowThreshold ? "Eşik altı" : "Ulaşıldı") : o.Status == "NotMeasured" ? "Ölçülmedi" : "Yetersiz veri",
                    });
            doc.Add("Derslerin öğrenme çıktısı (DÖÇ) başarımı", new TableBlock(null,
                new[] { "Ders", "Dönem", "DÖÇ", "Açıklama", "Başarı", "İlişkili PÇ", "Durum" }, rows, new[] { false, false, false, false, true, false, false }));
            if (r.CoursesWithoutMapping > 0)
                doc.Add("Not", new ParagraphBlock($"{r.CoursesWithoutMapping} dersin DÖÇ-PÇ ilişkisi katalogda bulunamadı; bu derslerin çıktıları PÇ başarımına katılmadı.", Muted: true));
        }
        return doc;
    }
}
