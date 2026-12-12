using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

// [RAPOR] Sınav raporu gönderim akışı: veritabanına dokunmayan saf kurallar (birim testli).
// Taslak rapor yalnızca dersi verenlerce görülür; gönderilince bölüm başkanlığı/dekanlık da görür.

public static class ReportFlow
{
    public const int MaxNoteLength = 1000;
    public const string NotSubmittedMessage = "Bu sınavın raporu öğretim elemanı tarafından henüz bölüm başkanlığına gönderilmedi.";
    public const string NotSubmittedCode = "REPORT_NOT_SUBMITTED";

    /// <summary>Bölüm başkanlığı/dekanlık bakışında rapora (ve toplu raporlara) girebilir mi? Taslak: hayır.</summary>
    public static bool IsReleased(ReportStatus status) => status != ReportStatus.Draft;

    /// <summary>Gönderme: yalnızca dersin sorumlusu (yardımcı değil); sınav tamamlanmış; durum Taslak ya da Revizyon istendi.</summary>
    public static bool CanSubmit(Subject s, CourseScope c, Exam exam)
        => AccessRules.IsResponsible(s, c) && exam.CompletedStep >= 5
           && exam.ReportStatus is ReportStatus.Draft or ReportStatus.RevisionRequested;

    /// <summary>Revizyon isteme: dersin bölümünün başkanı (dekanlık da); dersi veren değil; durum Gönderildi.</summary>
    public static bool CanRequestRevision(Subject s, CourseScope c, ReportStatus status)
        => status == ReportStatus.Submitted && !AccessRules.CanWrite(s, c) && AccessRules.CanView(s, c);

    /// <summary>Rapor görme: yazabilenler her zaman; başkan/dekan yalnızca Gönderildi ya da Revizyon istendi iken.</summary>
    public static bool CanViewReport(Subject s, CourseScope c, ReportStatus status)
    {
        if (AccessRules.CanWrite(s, c)) return true;
        return AccessRules.CanView(s, c) && IsReleased(status);
    }

    /// <summary>Başkan/dekan bakışında bu sınav toplu rapor verisine katılır mı? Dersi verenler için her zaman.</summary>
    public static bool CountsInAggregate(bool isWriter, ReportStatus status) => isWriter || IsReleased(status);

    /// <summary>Sınav verisi değişince yeni durum: Gönderildi → Taslak. Taslak ve Revizyon istendi değişmez.</summary>
    public static ReportStatus StatusAfterDataChange(ReportStatus status)
        => status == ReportStatus.Submitted ? ReportStatus.Draft : status;

    /// <summary>Gönderim/revizyon alanları: bunların değişmesi veri değişikliği sayılmaz.</summary>
    public static bool IsReportField(string property) => property.StartsWith("Report", StringComparison.Ordinal);

    /// <summary>Revizyon notu doğrulaması: hata varsa açıklaması, yoksa null.</summary>
    public static string? CheckRevisionNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return "Revizyon isteği için açıklama yazmalısınız.";
        if (note.Trim().Length > MaxNoteLength) return $"Açıklama en çok {MaxNoteLength} karakter olabilir.";
        return null;
    }
}
