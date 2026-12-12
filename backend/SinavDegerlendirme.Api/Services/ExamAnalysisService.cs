using Microsoft.EntityFrameworkCore;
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

    private readonly AuditService? _audit;
    public ExamAnalysisService(AppDbContext db, ReportService reports, GeminiService gemini, AuditService? audit = null)
    {
        _audit = audit;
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
                // [YZ] genel değerlendirme: beş bölüm
                ["genel_basari"] = new JsonObject { ["type"] = "STRING" },
                ["zorlanilan_konular"] = new JsonObject { ["type"] = "STRING" },
                ["basarili_ciktilar"] = new JsonObject { ["type"] = "STRING" },
                ["eksik_kazanimlar"] = new JsonObject { ["type"] = "STRING" },
                ["iyilestirme_onerileri"] = new JsonObject { ["type"] = "STRING" },
                // [YZ] yapılandırılmış öneriler (sunucu gerçek istatistikle doğrular)
                ["oneriler"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "OBJECT",
                        ["properties"] = new JsonObject
                        {
                            ["tur"] = new JsonObject { ["type"] = "STRING", ["enum"] = new JsonArray("konu_tekrari", "ornek_soru", "soru_ifadesi", "diger") },
                            ["metin"] = new JsonObject { ["type"] = "STRING" },
                            ["soru_nolari"] = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "INTEGER" } },
                            ["oran"] = new JsonObject { ["type"] = "NUMBER" },
                            ["cikti_kodlari"] = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "STRING" } },
                        },
                        ["required"] = new JsonArray("tur", "metin", "soru_nolari", "oran", "cikti_kodlari"),
                        ["propertyOrdering"] = new JsonArray("tur", "metin", "soru_nolari", "oran", "cikti_kodlari"),
                    },
                },
            },
            ["required"] = new JsonArray("genel_basari", "zorlanilan_konular", "basarili_ciktilar", "eksik_kazanimlar", "iyilestirme_onerileri", "oneriler"),
            ["propertyOrdering"] = new JsonArray("genel_basari", "zorlanilan_konular", "basarili_ciktilar", "eksik_kazanimlar", "iyilestirme_onerileri", "oneriler"),
        };

        var ai = await _gemini.GenerateJsonAsync(prompt, schema, ValidateShape, feature: "sinav_analizi", studentNames: exam.Results.Select(r => r.FullName));
        ApplySections(exam, SectionsFrom(ai.Json), ExamEvaluation.SourceAi);
        exam.AiModel = ai.ModelName;
        exam.AiGeneratedAt = DateTime.UtcNow;

        // [YZ] Öneriler: gerçek istatistikle doğrulanır; doğrulanamayanlar atılır ve notlara yazılır
        var notes = new List<string>(ai.Notes);
        var validation = SuggestionValidator.Validate(ReadSuggestions(ai.Json), FactsOf(exam, report), OutcomeQuestionsOf(report),
            exam.Method == ExamMethod.MultipleChoice);
        var existing = await _db.ImprovementSuggestions.Where(x => x.ExamId == exam.Id).ToListAsync();
        _db.ImprovementSuggestions.RemoveRange(existing.Where(x => x.Status == SuggestionStatus.Suggested));
        var decided = existing.Where(x => x.Status != SuggestionStatus.Suggested).Select(x => x.Kind + "|" + string.Join(",", x.QuestionNos)).ToHashSet();
        foreach (var a in validation.Accepted.Where(a => !decided.Contains(a.Kind + "|" + string.Join(",", a.QuestionNos))))
            _db.ImprovementSuggestions.Add(new ImprovementSuggestion
            {
                ExamId = exam.Id, Kind = a.Kind, Text = a.Text, QuestionNos = a.QuestionNos, Rate = a.Rate, OutcomeCodes = a.OutcomeCodes,
                Note = a.Note, Status = SuggestionStatus.Suggested, Model = ai.ModelName, ModelVersion = ai.ModelVersion, CreatedAt = DateTime.UtcNow,
            });
        foreach (var r in validation.Rejected.Take(6))
            notes.Add($"Doğrulanamayan öneri atıldı: \"{r.Text}\" — {r.Reason}");
        if (validation.Rejected.Count > 6) notes.Add($"… ve doğrulanamayan {validation.Rejected.Count - 6} öneri daha atıldı.");
        if (_audit != null)
            await _audit.LogAsync("AiAnalysisGenerated", "Exam", exam.Id.ToString(), null,
                new { Model = ai.ModelName, ai.ModelVersion, Accepted = validation.Accepted.Count, Rejected = validation.Rejected.Count }, null, exam.Course?.DepartmentId);

        await _db.SaveChangesAsync();
        return ReportService.AnalysisOf(exam)! with { Notes = notes };
    }

    // =====================================================================
    // [YZ] İyileştirme önerileri: doğrulama bağlamı, karar, öğretim elemanı değerlendirmesi
    // =====================================================================
    private static List<RawSuggestion> ReadSuggestions(JsonNode json)
    {
        var res = new List<RawSuggestion>();
        foreach (var it in (json["oneriler"] as JsonArray) ?? new JsonArray())
        {
            static string? Str(JsonNode? n) => (n as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
            static double? Dbl(JsonNode? n)
            {
                if (n is not JsonValue v) return null;
                if (v.TryGetValue<double>(out var d)) return d;
                if (v.TryGetValue<string>(out var s) && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
                return null;
            }
            var qs = ((it?["soru_nolari"] as JsonArray) ?? new JsonArray()).Select(Dbl).Where(x => x != null).Select(x => (int)x!.Value).ToList();
            var codes = ((it?["cikti_kodlari"] as JsonArray) ?? new JsonArray()).Select(Str).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList();
            res.Add(new RawSuggestion(Str(it?["tur"]), Str(it?["metin"]), qs, Dbl(it?["oran"]), codes));
        }
        return res;
    }

    /// <summary>Doğrulayıcının kullanacağı gerçek soru istatistikleri (rapordaki "Tümü"/ilk kitapçık numaralamasıyla).</summary>
    public static Dictionary<int, QuestionFacts> FactsOf(Exam exam, ReportDto r)
    {
        var mc = exam.Method == ExamMethod.MultipleChoice;
        var stats = r.AllBooklets ?? r.Booklets.FirstOrDefault();
        var missing = (r.AllMissing ?? new()).ToHashSet();
        var facts = new Dictionary<int, QuestionFacts>();
        foreach (var q in (stats?.Questions ?? new()).Where(q => !missing.Contains(q.QuestionNo)))
        {
            double? topWrong = null;
            if (mc)
            {
                int total = q.Choices.Values.Sum();
                var wrong = q.Choices.Where(c => c.Key.Length == 1 && !q.CorrectAnswer.Contains(c.Key) && c.Value > 0).Select(c => c.Value).DefaultIfEmpty(0).Max();
                if (total > 0) topWrong = 100.0 * wrong / total;
            }
            facts[q.QuestionNo] = new QuestionFacts(q.QuestionNo, q.CorrectRate, topWrong, mc && IsVoided(q));
        }
        return facts;
    }

    /// <summary>Çıktı kodu → bağlı sorular (yalnızca ölçülen çıktılar, onaylı bağlantılar).</summary>
    public static Dictionary<string, HashSet<int>> OutcomeQuestionsOf(ReportDto r)
    {
        var d = new Dictionary<string, HashSet<int>>();
        foreach (var o in r.Outcomes.Where(o => o.Status != "NotMeasured"))
        {
            if (!d.TryGetValue(o.Code, out var set)) d[o.Code] = set = new();
            foreach (var q in o.Questions) set.Add(q);
        }
        return d;
    }

    public static SuggestionDto ToDto(ImprovementSuggestion s)
    {
        var parts = new List<string>();
        if (s.QuestionNos.Length > 0) parts.Add(string.Join(", ", s.QuestionNos.Select(q => $"S{q}")));
        if (s.Rate != null) parts.Add($"doğru oranı %{F(s.Rate.Value)}");
        if (s.OutcomeCodes.Length > 0) parts.Add(string.Join(", ", s.OutcomeCodes));
        return new SuggestionDto(s.Id, s.Kind, s.Text, s.QuestionNos, s.Rate, s.OutcomeCodes, s.Note, (int)s.Status,
            s.InstructorText, s.DecidedAt, s.Model, s.ModelVersion, string.Join(" · ", parts));
    }

    /// <summary>Öğretim elemanı öneriyi kabul eder (1), düzenler (2: kendi metniyle), reddeder (3) ya da kararı geri alır (0).</summary>
    public async Task<SuggestionDto> DecideAsync(Exam exam, int suggestionId, DecideSuggestionRequest req, int userId)
    {
        var s = await _db.ImprovementSuggestions.FirstOrDefaultAsync(x => x.Id == suggestionId && x.ExamId == exam.Id)
                ?? throw ApiException.NotFound("Öneri bulunamadı.");
        if (req.Status is < 0 or > 3) throw ApiException.BadRequest("Geçersiz karar.");
        var text = (req.InstructorText ?? "").Trim();
        if (req.Status == (int)SuggestionStatus.Edited && text.Length == 0) throw ApiException.BadRequest("Düzenlenen öneri metni boş olamaz.");
        if (text.Length > 1000) throw ApiException.BadRequest("Metin çok uzun.");
        s.Status = (SuggestionStatus)req.Status;
        s.InstructorText = s.Status == SuggestionStatus.Edited ? text : null;
        s.DecidedBy = s.Status == SuggestionStatus.Suggested ? null : userId;
        s.DecidedAt = s.Status == SuggestionStatus.Suggested ? null : DateTime.UtcNow;
        if (_audit != null)
            await _audit.LogAsync("SuggestionDecided", "ImprovementSuggestion", s.Id.ToString(), null, new { s.ExamId, s.Status, s.InstructorText }, null);
        await _db.SaveChangesAsync();
        return ToDto(s);
    }

    public async Task SaveEvaluationAsync(Exam exam, string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length > 4000) throw ApiException.BadRequest("Değerlendirme çok uzun (en fazla 4000 karakter).");
        exam.InstructorEvaluation = t.Length == 0 ? null : t;
        await _db.SaveChangesAsync();
    }

    private static string? Get(JsonNode node, string k) => (node[k] as JsonValue)?.TryGetValue<string>(out var v) == true ? v.Trim() : null;

    /// <summary>Genel başarı ve iyileştirme önerileri boşsa yanıt geçersiz sayılır (sıradaki model denenir).</summary>
    public static JsonNode ValidateShape(JsonNode node) =>
        string.IsNullOrWhiteSpace(Get(node, "genel_basari")) || string.IsNullOrWhiteSpace(Get(node, "iyilestirme_onerileri"))
            ? throw new ApiException(502, "Gemini analiz metnini eksik döndürdü. Tekrar deneyin.") { Code = "GEMINI_BAD_SHAPE", Detail = node.ToJsonString() }
            : node;

    public static EvaluationSections SectionsFrom(JsonNode json) => new(
        Clip(Get(json, "genel_basari") ?? ""), Clip(Get(json, "zorlanilan_konular") ?? ""), Clip(Get(json, "basarili_ciktilar") ?? ""),
        Clip(Get(json, "eksik_kazanimlar") ?? ""), Clip(Get(json, "iyilestirme_onerileri") ?? ""));

    /// <summary>Bölümleri sınava yazar; eski alanlar (AiSummary = genel başarı, AiAction = iyileştirme önerileri) da güncellenir.</summary>
    public static void ApplySections(Exam exam, EvaluationSections sec, string source)
    {
        exam.EvaluationJson = ExamEvaluation.ToJson(sec);
        exam.EvaluationSource = source;
        exam.AiSummary = sec.GenelBasari.Trim();
        exam.AiAction = sec.IyilestirmeOnerileri.Trim();
        exam.AiEdited = source != ExamEvaluation.SourceAi;
        if (source == ExamEvaluation.SourceManual) exam.AiModel = null;
    }

    public async Task<ExamAnalysisDto> SaveAsync(Exam exam, SaveExamAnalysisRequest req)
    {
        var current = ExamEvaluation.Read(exam.EvaluationJson, exam.AiSummary, exam.AiAction);
        var hasCurrent = exam.AiGeneratedAt != null && !current.IsEmpty;
        // Yeni bölümlerden biri verildiyse onlar; yalnızca eski alanlar geldiyse genel başarı + iyileştirme güncellenir, kalanlar korunur
        var anySection = req.GenelBasari != null || req.ZorlanilanKonular != null || req.BasariliCiktilar != null || req.EksikKazanimlar != null || req.IyilestirmeOnerileri != null;
        var next = anySection
            ? new EvaluationSections(req.GenelBasari ?? "", req.ZorlanilanKonular ?? "", req.BasariliCiktilar ?? "", req.EksikKazanimlar ?? "", req.IyilestirmeOnerileri ?? "")
            : current with { GenelBasari = req.Summary ?? current.GenelBasari, IyilestirmeOnerileri = req.Action ?? current.IyilestirmeOnerileri };
        next = ExamEvaluation.Trim(next);
        if (ExamEvaluation.Validate(next) is { } err) throw ApiException.BadRequest(err);

        var before = hasCurrent ? ExamEvaluation.Read(exam.EvaluationJson, exam.AiSummary, exam.AiAction) : null;
        var curSource = hasCurrent ? ExamEvaluation.SourceOf(exam.EvaluationSource, exam.AiEdited, true) : ExamEvaluation.SourceManual;
        var changed = before == null || ExamEvaluation.ToJson(before) != ExamEvaluation.ToJson(next);
        var source = ExamEvaluation.SourceOnSave(curSource, req.Manual == true, changed);
        ApplySections(exam, next, source);
        exam.AiGeneratedAt ??= DateTime.UtcNow;
        if (exam.UpdatedAt > exam.AiGeneratedAt) exam.AiGeneratedAt = DateTime.UtcNow; // elle onaylanan metin güncel sayılır
        if (_audit != null)
            await _audit.LogAsync("ExamEvaluationEdited", "Exam", exam.Id.ToString(),
                before == null ? null : Brief(before), Brief(next), "Sınav değerlendirmesi düzenlendi", exam.Course?.DepartmentId);
        await _db.SaveChangesAsync();
        return ReportService.AnalysisOf(exam)!;
    }

    private static object Brief(EvaluationSections s) => new
    {
        genelBasari = ExamEvaluation.Brief(s.GenelBasari), zorlanilanKonular = ExamEvaluation.Brief(s.ZorlanilanKonular),
        basariliCiktilar = ExamEvaluation.Brief(s.BasariliCiktilar), eksikKazanimlar = ExamEvaluation.Brief(s.EksikKazanimlar),
        iyilestirmeOnerileri = ExamEvaluation.Brief(s.IyilestirmeOnerileri),
    };

    private static string Clip(string s) => s.Length <= MaxChars ? s : s[..MaxChars].TrimEnd();
    private static string F(double v) => v.ToString("0.#", Tr);

    /// <summary>İstem: özet istatistikler + soru bazlı oranlar/çeldiriciler + en düşük sorular ve ilişkili öğrenme çıktıları.</summary>
    /// <summary>Herkese doğru sayılan (anahtarı "*") iptal soru.</summary>
    private static bool IsVoided(QuestionStatDto q) => q.CorrectAnswer is "Tümü" or "*" or "İptal";

    /// <summary>[YZ] Çıktının ana (ilk kitapçık) soru listesine karşılık gelen öncelikler.</summary>
    private static int[]? MainPriorities(OutcomeStatDto o) =>
        o.BookletPriorities == null || o.BookletQuestions == null ? null
        : o.BookletQuestions.Where(kv => kv.Value.SequenceEqual(o.Questions)).Select(kv => o.BookletPriorities.TryGetValue(kv.Key, out var p) ? p : null).FirstOrDefault();

    public static string BuildPrompt(Exam exam, ReportDto r)
    {
        var mc = exam.Method != ExamMethod.OpenEnded; // [SINAV] karma: çoktan seçmeli kısım
        var stats = r.AllBooklets ?? r.Booklets.FirstOrDefault();
        var missing = (r.AllMissing ?? new()).ToHashSet();
        var qs = (stats?.Questions ?? new()).Where(q => !missing.Contains(q.QuestionNo)).ToList();

        // soru → ilgili öğrenme çıktıları (ilk kitapçık numaralarıyla), [YZ] önceliğe göre sıralı (1. öncelik önce)
        var qOutcomes = new Dictionary<int, List<OutcomeStatDto>>();
        var qPri = new Dictionary<(string Code, int Q), int>();
        foreach (var o in r.Outcomes)
        {
            var pri = MainPriorities(o);
            for (int i = 0; i < o.Questions.Length; i++)
            {
                var q = o.Questions[i];
                (qOutcomes.TryGetValue(q, out var l) ? l : qOutcomes[q] = new()).Add(o);
                qPri[(o.Code, q)] = pri != null && i < pri.Length ? pri[i] : 1;
            }
        }
        foreach (var (q, l) in qOutcomes) l.Sort((a, b) => qPri[(a.Code, q)].CompareTo(qPri[(b.Code, q)]));
        string Tag(OutcomeStatDto o, int q) => $"{o.Code} [{qPri[(o.Code, q)]}]";

        var s = r.Summary;
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir üniversitede ölçme-değerlendirme uzmanısın. Aşağıdaki sınav sonuçlarını, dersin öğretim üyesi adına resmi bir sınav analiz formuna yazılacak biçimde yorumla.");
        sb.AppendLine("Aşağıdaki alanları üret, hepsi Türkçe, resmî ve sade dille. Her metin bölümü 1–3 cümle olsun (en fazla 450 karakter) ve SOMUT olsun: " +
                      "soru numaralarını (S numaraları), doğru oranlarını, öğrenme çıktısı kodlarını ve ulaşma yüzdelerini YALNIZCA aşağıdaki verilerden al; olmayan sayı, soru ya da çıktı uydurma.");
        sb.AppendLine("1) genel_basari: Sınavın genel başarı durumu. Ortalama/dağılım düzeyini değerlendir; yanlış bir şıkkın doğru şıktan daha çok seçildiği sorular varsa öğrencilerin çeldiricilere yöneldiğini belirt. Gereksiz sayı yığma, en önemli 1–2 bulguyu söyle.");
        sb.AppendLine("2) zorlanilan_konular: Öğrencilerin zorlandığı konular. \"EN DÜŞÜK ORANDA DOĞRU CEVAPLANAN SORULAR\" bölümündeki soruların numaralarını, doğru oranlarını ve bağlı olduğu öğrenme çıktısı açıklamalarından çıkardığın kısa konu adlarını yaz; konu adını öncelikle sorunun 1. öncelikli çıktısından çıkar. Eşleştirilmiş çıktı yoksa yalnızca soru numaralarını ve oranlarını yaz.");
        sb.AppendLine("3) basarili_ciktilar: Başarılı olunan öğrenme çıktıları. YALNIZCA \"HEDEFİ AŞAN ÖĞRENME ÇIKTILARI\" listesindekileri (kod ve ulaşma yüzdesiyle) yaz; liste boşsa hedefi aşan çıktı bulunmadığını belirt.");
        sb.AppendLine("4) eksik_kazanimlar: Eksik kalan kazanımlar. YALNIZCA \"HEDEFİN ALTINDAKİ VEYA ÖLÇÜLMEYEN ÖĞRENME ÇIKTILARI\" listesindekileri yaz (hedefin altındakileri ulaşma yüzdesiyle, ölçülmeyenleri \"bu sınavda ölçülmedi\" diyerek); liste boşsa eksik kazanım bulunmadığını belirt. Listede olmayan bir çıktıyı ekleme, listedekini başarılı sayma.");
        sb.AppendLine("5) iyilestirme_onerileri: Öğretim sürecine yönelik iyileştirme önerileri. En düşük oranda doğru cevaplanan soruların numaralarını ve ilgili konuları (öğrenme çıktısı açıklamalarından kısa konu adı çıkararak) belirt; " +
                      "bu konuların derste tekrar edileceğini ve ders içi performans çalışmalarına yer verileceğini gelecek zaman, edilgen yapıyla yaz. " +
                      "Örnek kalıp: \"Sınavda en düşük oranda doğru cevaplanan 4., 11. ve 16. soruların yer aldığı ... konuları derste tekrar edilecek ve ders içi performans çalışmalarına yer verilecektir.\"");
        sb.AppendLine("6) oneriler: 2–6 somut iyileştirme önerisi. Her öneri: tur (konu_tekrari | ornek_soru | soru_ifadesi | diger), metin (Türkçe, tek cümle, en fazla 200 karakter), " +
                      "soru_nolari (ilgili soruların numaraları, aşağıdaki S numaraları), oran (bu soruların doğru oranının ortalaması, 0–100, aşağıdaki verilerden), " +
                      "cikti_kodlari (YALNIZCA bu sorulara bağlı ÖÇ kodları; yoksa boş liste). Yalnızca aşağıdaki verilere dayan; olmayan soru, oran ya da çıktı uydurma. " +
                      "soru_ifadesi türünü YALNIZCA \"(doğru şıktan fazla seçilmiş)\" notu olan sorular için kullan (sorunun ifadesinin gözden geçirilmesi önerisi). " +
                      "Sunucu önerileri gerçek istatistikle doğrular; tutarsız olanlar atılır.");
        sb.AppendLine("Çeldirici yorumunu YALNIZCA \"(doğru şıktan fazla seçilmiş)\" notu olan sorular için yap; bu not hiçbir soruda yoksa çeldiriciden söz etme.");
        sb.AppendLine("\"iptal\" olarak işaretlenen sorular tüm öğrencilere doğru sayılmıştır: onların doğru oranını başarı, şık dağılımını çeldirici olarak yorumlama.");
        sb.AppendLine("Çıktı kodlarının yanındaki [1], [2], [3] sorunun o çıktı için önceliğidir: [1] soruyla en çok eşleşen çıktı, [2] en çok uyuşan ikinci çıktı, [3] diğer uyuşan çıktılar. Yorumda 1. öncelikli çıktıları öne al.");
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
            if (qOutcomes.TryGetValue(q.QuestionNo, out var os)) line.Append(" · " + string.Join(", ", os.Select(o => Tag(o, q.QuestionNo))));
            sb.AppendLine(line.ToString());
        }

        var lowest = qs.Where(q => !(mc && IsVoided(q))).OrderBy(q => q.CorrectRate).Take(Math.Min(4, Math.Max(1, qs.Count / 5))).OrderBy(q => q.QuestionNo).ToList();
        sb.AppendLine();
        sb.AppendLine("### EN DÜŞÜK ORANDA DOĞRU CEVAPLANAN SORULAR");
        foreach (var q in lowest)
            sb.AppendLine($"S{q.QuestionNo} (%{F(q.CorrectRate)})" + (qOutcomes.TryGetValue(q.QuestionNo, out var os)
                ? " → " + string.Join("; ", os.Select(o => $"{Tag(o, q.QuestionNo)}: {o.Description}")) : " → (öğrenme çıktısı eşleştirilmemiş)"));

        if (r.Outcomes.Count > 0 || (r.Unmeasured?.Count ?? 0) > 0)
        {
            var th = r.OutcomeThreshold;
            bool NotMeasured(OutcomeStatDto o) => o.Status == "NotMeasured";
            var good = r.Outcomes.Where(o => !NotMeasured(o) && o.SuccessRate >= th).ToList();
            var weak = r.Outcomes.Where(o => !NotMeasured(o) && o.SuccessRate < th).ToList();
            sb.AppendLine();
            sb.AppendLine($"### ÖĞRENME ÇIKTISI BAŞARILARI (başarı hedefi %{F(th)})");
            foreach (var o in r.Outcomes.Where(o => !NotMeasured(o)))
            {
                var firsts = o.Questions.Where(q => qPri.TryGetValue((o.Code, q), out var p) && p == 1).Select(q => $"S{q}").ToList();
                sb.AppendLine($"{o.Code} (%{F(o.SuccessRate)}; 1. öncelikli olduğu sorular: {(firsts.Count == 0 ? "yok" : string.Join(", ", firsts))}): {o.Description}");
            }
            sb.AppendLine();
            sb.AppendLine($"### HEDEFİ AŞAN ÖĞRENME ÇIKTILARI (ulaşma oranı ≥ %{F(th)})");
            if (good.Count == 0) sb.AppendLine("(yok)");
            foreach (var o in good) sb.AppendLine($"{o.Code} (%{F(o.SuccessRate)}): {o.Description}");
            sb.AppendLine();
            sb.AppendLine("### HEDEFİN ALTINDAKİ VEYA ÖLÇÜLMEYEN ÖĞRENME ÇIKTILARI");
            foreach (var o in weak) sb.AppendLine($"{o.Code} (%{F(o.SuccessRate)}, hedefin altında): {o.Description}");
            foreach (var o in r.Outcomes.Where(NotMeasured)) sb.AppendLine($"{o.Code} (bu sınavda ölçülmedi): {o.Description}");
            foreach (var o in r.Unmeasured ?? new()) sb.AppendLine($"{o.Code} (bu sınavda ölçülmedi): {o.Description}");
            if (weak.Count == 0 && !r.Outcomes.Any(NotMeasured) && (r.Unmeasured?.Count ?? 0) == 0) sb.AppendLine("(yok)");
        }
        return sb.ToString();
    }
}
