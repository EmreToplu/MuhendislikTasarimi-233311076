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

    /// <summary>Gönderme: yalnızca dersin sorumlusu (asistan değil); sınav tamamlanmış; durum Taslak ya da Revizyon istendi.</summary>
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

    // ------------------------------------------------------------------ dönem değerlendirmesi raporu

    public const string TermNotSubmittedMessage = "Bu dersin dönem değerlendirmesi raporu öğretim elemanı tarafından henüz gönderilmedi.";

    /// <summary>Bir sınavın gönderim için durumu (dönem raporu kilidi): tamamlandı mı, raporu gönderildi mi.</summary>
    public readonly record struct ExamState(int CompletedStep, ReportStatus Status);

    /// <summary>
    /// Dönem raporu neden gönderilemez? Null: gönderilebilir (sınav tarafı uygun). Kural: en az bir sınav var, bütün sınavlar
    /// tamamlanmış (5 adım) ve raporları gönderilmiş (Gönderildi). Revizyonu istenmiş ya da taslak sınav kilitler.
    /// </summary>
    public static string? TermBlockReason(IReadOnlyCollection<ExamState> exams)
    {
        if (exams.Count == 0) return "Derste henüz sınav yok.";
        int incomplete = exams.Count(e => e.CompletedStep < 5);
        if (incomplete > 0) return $"{incomplete} sınavın girişi tamamlanmadı. Dönem değerlendirmesi, bütün sınavlar tamamlanıp raporları gönderildikten sonra gönderilir.";
        int revision = exams.Count(e => e.Status == ReportStatus.RevisionRequested);
        if (revision > 0) return $"{revision} sınav raporu için revizyon istendi. Önce o raporları düzeltip yeniden gönderin.";
        int draft = exams.Count(e => e.Status == ReportStatus.Draft);
        if (draft > 0) return $"{draft} sınavın raporu henüz gönderilmedi. Önce vize, final ve bütünleme raporlarını ayrı ayrı gönderin.";
        return null;
    }

    /// <summary>Dönem raporunu gönderme: sorumlu öğretim elemanı; sınavların hepsi gönderilmiş; durum Taslak ya da Revizyon istendi.</summary>
    public static bool CanSubmitTerm(Subject s, CourseScope c, ReportStatus termStatus, IReadOnlyCollection<ExamState> exams)
        => AccessRules.IsResponsible(s, c) && termStatus is ReportStatus.Draft or ReportStatus.RevisionRequested
           && TermBlockReason(exams) == null;

    /// <summary>Başkan/dekan bakışında dönem notları ve dönem raporu görünür mü? Dönem raporu gönderildiyse (ya da revizyondaysa).</summary>
    public static bool TermReleased(ReportStatus termStatus) => IsReleased(termStatus);

    /// <summary>Bir sınav raporu Gönderildi'den çıkınca (taslağa dönüş, revizyon) gönderilmiş dönem raporu da taslağa döner.</summary>
    public static ReportStatus TermStatusAfterExamChange(ReportStatus termStatus) => termStatus == ReportStatus.Submitted ? ReportStatus.Draft : termStatus;

    /// <summary>Örnek kâğıt sayısı sınırı (her grup için).</summary>
    public const int MaxExemplars = 5;

    /// <summary>Revizyon notu doğrulaması: hata varsa açıklaması, yoksa null.</summary>
    public static string? CheckRevisionNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return "Revizyon isteği için açıklama yazmalısınız.";
        if (note.Trim().Length > MaxNoteLength) return $"Açıklama en çok {MaxNoteLength} karakter olabilir.";
        return null;
    }
}
