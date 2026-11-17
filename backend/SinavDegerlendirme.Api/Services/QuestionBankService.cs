using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [RAPOR] Soru bankası. "Sınav ile Otomatik Eşleştir"de Word'den okunan soru metinleri sınava kaydedilir;
/// sınav tamamlanınca (5. adım kaydı) sorular ders koduna bağlı bankaya eklenir ya da mevcut soruyla eşleşir
/// (parmak izi aynı ya da QuestionMatcher benzerliği ≥ 0,86). Aynı sınavın kullanımı güncellenir, çoğaltılmaz.
/// Banka yalnızca dersin öğretim elemanlarına, aynı ders kodunun tüm dönemleri için açıktır.
/// </summary>
public class QuestionBankService
{
    private readonly AppDbContext _db;
    private readonly ReportService _reports;
    private readonly ILogger<QuestionBankService> _log;

    public QuestionBankService(AppDbContext db, ReportService reports, ILogger<QuestionBankService> log)
    {
        _db = db;
        _reports = reports;
        _log = log;
    }

    /// <summary>Word'den okunan soru metinlerini sınava kaydeder (okunan kitapçıkların eski metinleri değiştirilir).</summary>
    public async Task SaveQuestionTextsAsync(Exam exam, AutoParseResultDto parsed)
    {
        var letters = parsed.Booklets.Where(b => b.Letter != null).Select(b => b.Letter!).ToList();
        if (letters.Count == 0) return;
        var old = await _db.ExamQuestionTexts.Where(t => t.ExamId == exam.Id && letters.Contains(t.Booklet)).ToListAsync();
        _db.ExamQuestionTexts.RemoveRange(old);
        foreach (var b in parsed.Booklets.Where(b => b.Letter != null))
            foreach (var q in b.Questions.GroupBy(q => q.No).Select(g => g.First()))
            {
                var t = new ExamQuestionText { ExamId = exam.Id, Booklet = b.Letter!, QuestionNo = q.No, Stem = q.Stem };
                t.SetOptions(q.Options);
                _db.ExamQuestionTexts.Add(t);
            }
        await _db.SaveChangesAsync();
    }

    /// <summary>Sınav tamamlandığında/yeniden kaydedildiğinde soruları bankaya işler. Soru metni yoksa atlar; hata kaydı bozmaz.</summary>
    public async Task SyncExamSafeAsync(Exam exam)
    {
        try { await SyncExamAsync(exam); }
        catch (Exception ex) { _log.LogWarning(ex, "Soru bankası güncellenemedi (sınav {Exam})", exam.Id); }
    }

    public async Task SyncExamAsync(Exam exam)
    {
        if (exam.CompletedStep < 5) return;
        var texts = await _db.ExamQuestionTexts.Where(t => t.ExamId == exam.Id).OrderBy(t => t.Booklet).ThenBy(t => t.QuestionNo).ToListAsync();
        if (texts.Count == 0) return;

        var report = await _reports.BuildAsync(exam);
        var outcomeCodes = await _db.LearningOutcomes.Where(o => o.CourseCode == exam.Course.Code).ToDictionaryAsync(o => o.Id, o => o.Code);
        var code = exam.Course.Code;

        var items = await _db.QuestionBankItems.Where(i => i.CourseCode == code).ToListAsync();
        // Eşleştirme havuzu: mevcut öğeler + bu eşitlemede yeni açılanlar (metin, şıklar önceden hazırlanır)
        var pool = items.Select(i => (Item: i, Q: new ParsedQuestion(0, i.Stem, i.GetOptions()))).ToList();
        var usages = await _db.QuestionBankUsages.Where(u => u.ExamId == exam.Id).ToListAsync();
        var usedBy = new Dictionary<QuestionBankItem, string>(); // öğe → bu sınavda onu kullanan kitapçık
        var used = new HashSet<QuestionBankUsage>();             // bu eşitlemede yazılan/güncellenen kullanımlar

        foreach (var t in texts)
        {
            if (string.IsNullOrWhiteSpace(t.Stem)) continue;
            var stats = report.Booklets.FirstOrDefault(b => b.Booklet == t.Booklet || (b.Booklet == "" && t.Booklet == "A"));
            var q = stats?.Questions.FirstOrDefault(x => x.QuestionNo == t.QuestionNo);
            if (stats == null || q == null) continue;
            if (q.CorrectAnswer == "Tümü" || q.CorrectAnswer.Length > 1) continue; // iptal soru: analiz dışı

            var options = t.GetOptions();
            var stem = QuestionFingerprint.ShortStem(t.Stem);
            var fp = QuestionFingerprint.Compute(stem, options);
            var pq = new ParsedQuestion(0, stem, options);

            // Aday sıra: aynı parmak izi, sonra benzerliği ≥ 0,86 olanlar (en benzer önce). Aynı kitapçıkta bu sınavda zaten
            // başka soruyla eşleşmiş öğe aday olmaz (aynı sınavdaki iki ayrı soru tek soruya birleştirilmez).
            var candidates = pool.Where(p => p.Item.Fingerprint == fp).Select(p => (p.Item, S: 2.0))
                .Concat(pool.Select(p => (p.Item, S: QuestionMatcher.Similarity(pq, p.Q))).Where(x => x.S >= QuestionMatcher.AutoThreshold))
                .OrderByDescending(x => x.S)
                .Where(x => !(usedBy.TryGetValue(x.Item, out var bk) && bk == t.Booklet))
                .Select(x => x.Item).FirstOrDefault();
            var item = candidates;
            if (item == null)
            {
                item = new QuestionBankItem { CourseCode = code, Fingerprint = fp, Stem = stem, FirstUsedExamId = exam.Id };
                item.SetOptions(options);
                _db.QuestionBankItems.Add(item);
                pool.Add((item, pq));
            }
            // Aynı soru başka kitapçıkta da yer alıyorsa (ilk geçen kullanılır) çoğaltılmaz
            if (usedBy.ContainsKey(item)) continue;
            usedBy[item] = t.Booklet;

            var it = stats.Items?.FirstOrDefault(x => x.QuestionNo == t.QuestionNo);
            bool ok = it is { Status: "Tamam" };
            var codes = string.Join(",", exam.QuestionOutcomes.Where(x => x.Booklet == t.Booklet && x.QuestionNo == t.QuestionNo)
                .Select(x => outcomeCodes.GetValueOrDefault(x.LearningOutcomeId)).Where(c => c != null).Distinct().OrderBy(c => c));
            var usage = item.Id != 0 ? usages.FirstOrDefault(u => u.ItemId == item.Id) : null;
            if (usage == null)
            {
                usage = new QuestionBankUsage { Item = item, ExamId = exam.Id };
                _db.QuestionBankUsages.Add(usage);
            }
            usage.AcademicYear = exam.Course.AcademicYear;
            usage.Semester = exam.Course.Semester;
            usage.ExamType = exam.Type;
            usage.QuestionNo = t.QuestionNo;
            usage.Booklet = t.Booklet;
            usage.CorrectRate = q.CorrectRate;
            usage.Difficulty = ok ? it!.P : null;
            usage.Discrimination = ok ? it!.D : null;
            usage.OutcomeCodes = codes;
            used.Add(usage);
        }

        // Bu sınavda artık bulunmayan sorunun eski kullanımı silinir; kullanımı kalmayan öğe bankadan kalkar
        foreach (var u in usages.Where(u => !used.Contains(u))) _db.QuestionBankUsages.Remove(u);
        await _db.SaveChangesAsync();

        var orphanIds = await _db.QuestionBankItems.Where(i => i.CourseCode == code && !i.Usages.Any()).Select(i => i.Id).ToListAsync();
        if (orphanIds.Count > 0)
            await _db.QuestionBankItems.Where(i => orphanIds.Contains(i.Id)).ExecuteDeleteAsync();
    }

    // ------------------------------------------------------------------ okuma

    private static string Label(QuestionBankUsage u) =>
        $"{u.AcademicYear} {Reports.ReportBuilders.SemesterName(u.Semester)} {OpticalParser.ExamTypeName(u.ExamType)}";

    public async Task<QuestionBankDto> GetAsync(Course course)
    {
        // Yalnızca bu ders kodunun soruları; başka dersin bankası sorguya hiç girmez
        var items = await _db.QuestionBankItems.Include(i => i.Usages).Where(i => i.CourseCode == course.Code).OrderBy(i => i.Id).ToListAsync();
        var dtos = items.Select(i =>
        {
            var us = i.Usages.OrderBy(u => u.AcademicYear).ThenBy(u => u.Semester).ThenBy(u => u.ExamType).ToList();
            return new QuestionBankItemDto(i.Id, i.Stem, i.GetOptions(), us.Count,
                us.Count == 0 ? 0 : Math.Round(us.Average(u => u.CorrectRate), 1, MidpointRounding.AwayFromZero),
                us.Count == 0 ? "" : Label(us[0]),
                us.Select(u => new QuestionBankUsageDto(u.ExamId, u.AcademicYear, u.Semester, u.ExamType, u.QuestionNo, u.Booklet,
                    u.CorrectRate, u.Difficulty, u.Discrimination, u.OutcomeCodes.Length == 0 ? Array.Empty<string>() : u.OutcomeCodes.Split(','))).ToList());
        }).OrderByDescending(d => d.UsageCount).ThenBy(d => d.Id).ToList();
        return new QuestionBankDto(course.Code, course.Name, dtos.Count, dtos.Count(d => d.UsageCount > 1), dtos);
    }
}
