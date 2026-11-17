using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Sonuç raporu için kısa yapay zekâ sınav analizi (tek Gemini isteği):
///  • genel değerlendirme — öğrencilerin genel performansı, çeldiriciler (1–2 cümle)
///  • iyileştirme — en düşük oranda cevaplanan soruların konuları tekrar edilecek, ders içi çalışmalar (1–2 cümle)
/// Sonuç sınava kaydedilir (raporda ve Excel'deki "Sınavın değerlendirmesi" kutusunda gösterilir).
/// </summary>
public class ExamAnalysisService
{
    /// <summary>Yalnızca aşırı uzun (bozuk) yanıtlara karşı güvenlik sınırı; normal metin kesilmez.</summary>
    public const int MaxChars = 2000;
    private static readonly CultureInfo Tr = new("tr-TR");

    private readonly AppDbContext _db;
    private readonly ReportService _reports;
    private readonly GeminiService _gemini;

    public ExamAnalysisService(AppDbContext db, ReportService reports, GeminiService gemini)
    {
        _db = db;
        _reports = reports;
        _gemini = gemini;
    }

    public async Task<ExamAnalysisDto> GenerateAsync(Exam exam)
    {
        var report = await _reports.BuildAsync(exam);
        if (report.Summary.Count == 0)
            throw new ApiException(400, "Sınava giren öğrenci olmadığı için analiz yapılamaz.") { Code = "NO_STUDENTS" };

        var prompt = BuildPrompt(exam, report);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["genel_degerlendirme"] = new JsonObject { ["type"] = "STRING" },
                ["iyilestirme"] = new JsonObject { ["type"] = "STRING" },
            },
            ["required"] = new JsonArray("genel_degerlendirme", "iyilestirme"),
            ["propertyOrdering"] = new JsonArray("genel_degerlendirme", "iyilestirme"),
        };

        static string? Get(JsonNode node, string k) => (node[k] as JsonValue)?.TryGetValue<string>(out var v) == true ? v.Trim() : null;
        var ai = await _gemini.GenerateJsonAsync(prompt, schema, node =>
            string.IsNullOrWhiteSpace(Get(node, "genel_degerlendirme")) || string.IsNullOrWhiteSpace(Get(node, "iyilestirme"))
                ? throw new ApiException(502, "Gemini analiz metnini eksik döndürdü. Tekrar deneyin.") { Code = "GEMINI_BAD_SHAPE", Detail = node.ToJsonString() }
                : node);
        var summary = Get(ai.Json, "genel_degerlendirme")!;
        var action = Get(ai.Json, "iyilestirme")!;

        exam.AiSummary = Clip(summary);
        exam.AiAction = Clip(action);
        exam.AiGeneratedAt = DateTime.UtcNow;
        exam.AiEdited = false;
        exam.AiModel = ai.ModelName;
        await _db.SaveChangesAsync();
        return ReportService.AnalysisOf(exam)! with { Notes = ai.Notes };
    }

    public async Task<ExamAnalysisDto> SaveAsync(Exam exam, SaveExamAnalysisRequest req)
    {
        var summary = (req.Summary ?? "").Trim();
        var action = (req.Action ?? "").Trim();
        if (summary.Length == 0) throw ApiException.BadRequest("Genel değerlendirme boş olamaz.");
        if (summary.Length > MaxChars || action.Length > MaxChars) throw ApiException.BadRequest("Metin çok uzun; kısa ve öz tutun.");
        exam.AiSummary = summary;
        exam.AiAction = action;
        exam.AiGeneratedAt ??= DateTime.UtcNow;
        if (exam.UpdatedAt > exam.AiGeneratedAt) exam.AiGeneratedAt = DateTime.UtcNow; // elle onaylanan metin güncel sayılır
        exam.AiEdited = true;
        await _db.SaveChangesAsync();
        return ReportService.AnalysisOf(exam)!;
    }

    private static string Clip(string s) => s.Length <= MaxChars ? s : s[..MaxChars].TrimEnd();
    private static string F(double v) => v.ToString("0.#", Tr);

    /// <summary>İstem: özet istatistikler + soru bazlı oranlar/çeldiriciler + en düşük sorular ve ilişkili öğrenme çıktıları.</summary>
    /// <summary>Herkese doğru sayılan (anahtarı "*") iptal soru.</summary>
    private static bool IsVoided(QuestionStatDto q) => q.CorrectAnswer == "Tümü" || q.CorrectAnswer == "*";

    public static string BuildPrompt(Exam exam, ReportDto r)
    {
        var mc = exam.Method != ExamMethod.OpenEnded; // [SINAV] karma: çoktan seçmeli kısım
        var stats = r.AllBooklets ?? r.Booklets.FirstOrDefault();
        var missing = (r.AllMissing ?? new()).ToHashSet();
        var qs = (stats?.Questions ?? new()).Where(q => !missing.Contains(q.QuestionNo)).ToList();

        // soru → ilgili öğrenme çıktıları (ilk kitapçık numaralarıyla)
        var qOutcomes = new Dictionary<int, List<OutcomeStatDto>>();
        foreach (var o in r.Outcomes)
            foreach (var q in o.Questions)
                (qOutcomes.TryGetValue(q, out var l) ? l : qOutcomes[q] = new()).Add(o);

        var s = r.Summary;
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir üniversitede ölçme-değerlendirme uzmanısın. Aşağıdaki sınav sonuçlarını, dersin öğretim üyesi adına resmi bir sınav analiz formuna yazılacak biçimde yorumla.");
        sb.AppendLine("İki alan üret, ikisi de Türkçe, resmî ve sade dille:");
        sb.AppendLine("1) genel_degerlendirme: Öğrencilerin sınavdaki genel performansını 1–2 cümlede yorumla (en fazla 350 karakter). Ortalama/dağılım düzeyini değerlendir; " +
                      "yanlış bir şıkkın doğru şıktan daha çok seçildiği sorular varsa öğrencilerin çeldiricilere yöneldiğini belirt. Gereksiz sayı yığma, en önemli 1–2 bulguyu söyle.");
        sb.AppendLine("2) iyilestirme: 1–2 cümle (en fazla 350 karakter). En düşük oranda doğru cevaplanan soruların numaralarını ve ilgili konuları (öğrenme çıktısı açıklamalarından kısa konu adı çıkararak) belirt; " +
                      "bu konuların derste tekrar edileceğini ve ders içi performans çalışmalarına yer verileceğini gelecek zaman, edilgen yapıyla yaz. " +
                      "Örnek kalıp: \"Sınavda en düşük oranda doğru cevaplanan 4., 11. ve 16. soruların yer aldığı ... konuları derste tekrar edilecek ve ders içi performans çalışmalarına yer verilecektir.\"");
        sb.AppendLine("Çeldirici yorumunu YALNIZCA \"(doğru şıktan fazla seçilmiş)\" notu olan sorular için yap; bu not hiçbir soruda yoksa çeldiriciden söz etme.");
        sb.AppendLine("\"iptal\" olarak işaretlenen sorular tüm öğrencilere doğru sayılmıştır: onların doğru oranını başarı, şık dağılımını çeldirici olarak yorumlama.");
        sb.AppendLine("Başlık, madde işareti, emoji kullanma. Verilmeyen bilgi uydurma.");
        sb.AppendLine();
        sb.AppendLine($"### DERS: {exam.Course.Code} — {exam.Course.Name} · {ExamService.DisplayName(exam)} sınavı · {(mc ? "çoktan seçmeli" : "açık uçlu")}");
        sb.AppendLine($"Sınava giren: {s.Count}, girmeyen: {r.AbsentCount}. Puanlar 100 üzerinden: ortalama {F(s.Mean)}, medyan {F(s.Median)}, std. sapma {F(s.StdDev)}, en düşük {F(s.Min)}, en yüksek {F(s.Max)}.");
        sb.AppendLine("Puan dağılımı: " + string.Join(", ", r.Histogram.Where(h => h.Count > 0).Select(h => $"{h.Label}: {h.Count}")));
        if (r.Booklets.Count > 1)
            sb.AppendLine($"Kitapçıklar: {string.Join(", ", r.Booklets.Select(b => b.Booklet))}; soru numaraları {r.Booklets[0].Booklet} kitapçığına göredir.");
        sb.AppendLine();
        sb.AppendLine("### SORULAR");
        foreach (var q in qs)
        {
            var line = new StringBuilder($"S{q.QuestionNo}: ");
            if (mc && IsVoided(q))
            {
                line.Append("iptal edilmiş soru — tüm öğrencilere doğru sayıldı (yorumlanmaz)");
            }
            else if (mc)
            {
                line.Append(q.CorrectAnswer.Length > 1
                    ? $"%{F(q.CorrectRate)} doğru (iptal edildi; {string.Join(" ve ", q.CorrectAnswer.ToCharArray())} şıkları doğru kabul edildi)"
                    : $"%{F(q.CorrectRate)} doğru (doğru şık {q.CorrectAnswer})");
                int total = q.Choices.Values.Sum();
                var wrong = q.Choices.Where(c => c.Key.Length == 1 && !q.CorrectAnswer.Contains(c.Key) && c.Value > 0)
                    .OrderByDescending(c => c.Value).FirstOrDefault();
                if (total > 0 && wrong.Key != null)
                {
                    double wrongPct = 100.0 * wrong.Value / total;
                    line.Append($", en çok seçilen yanlış şık {wrong.Key} %{F(wrongPct)}");
                    if (wrongPct > q.CorrectRate) line.Append(" (doğru şıktan fazla seçilmiş)");
                }
                if (q.Choices.TryGetValue("Boş", out var blank) && total > 0 && blank * 5 >= total) line.Append($", boş %{F(100.0 * blank / total)}");
            }
            else line.Append($"ortalama {F(q.AverageScore)}/{F(q.MaxPoints)} (%{F(q.CorrectRate)})");
            if (qOutcomes.TryGetValue(q.QuestionNo, out var os)) line.Append(" · " + string.Join(", ", os.Select(o => o.Code)));
            sb.AppendLine(line.ToString());
        }

        var lowest = qs.Where(q => !(mc && IsVoided(q))).OrderBy(q => q.CorrectRate).Take(Math.Min(4, Math.Max(1, qs.Count / 5))).OrderBy(q => q.QuestionNo).ToList();
        sb.AppendLine();
        sb.AppendLine("### EN DÜŞÜK ORANDA DOĞRU CEVAPLANAN SORULAR");
        foreach (var q in lowest)
            sb.AppendLine($"S{q.QuestionNo} (%{F(q.CorrectRate)})" + (qOutcomes.TryGetValue(q.QuestionNo, out var os)
                ? " → " + string.Join("; ", os.Select(o => $"{o.Code}: {o.Description}")) : " → (öğrenme çıktısı eşleştirilmemiş)"));

        if (r.Outcomes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### ÖĞRENME ÇIKTISI BAŞARILARI");
            foreach (var o in r.Outcomes) sb.AppendLine($"{o.Code} (%{F(o.SuccessRate)}): {o.Description}");
        }
        return sb.ToString();
    }
}
