using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// "Sınav ile Otomatik Eşleştir" akışı:
///  1) Word kitapçıklarını ayrıştır (<see cref="ParseAsync"/>),
///  2) kitapçıklar arasında aynı soruları metin benzerliğiyle bul (API kullanmadan),
///     isteğe bağlı olarak açıkta kalanları Gemini'ye sor (<see cref="AiPairAsync"/>, tek istek),
///  3) benzersiz soruları ve dersin tüm öğrenme çıktılarını TEK Gemini isteğiyle eşleştir (<see cref="OutcomesAsync"/>).
/// Sonuç veritabanına yazılmaz; arayüz 5. adımdaki seçimleri doldurur, kullanıcı "Kaydet" ile kaydeder.
/// </summary>
public class AutoMatchService
{
    public const long MaxFileBytes = 15_000_000;
    private const int MaxQuestionChars = 1500;

    private readonly AppDbContext _db;
    private readonly GeminiService _gemini;
    private readonly ILogger<AutoMatchService> _log;

    public AutoMatchService(AppDbContext db, GeminiService gemini, ILogger<AutoMatchService> log)
    {
        _db = db;
        _gemini = gemini;
        _log = log;
    }

    // =====================================================================
    // 1) Word dosyalarını ayrıştır + kitapçıklar arası eşleştir
    // =====================================================================
    public async Task<AutoParseResultDto> ParseAsync(Exam exam, IReadOnlyList<IFormFile> files)
    {
        ExamService.RequireStep(exam, 5);
        if (files.Count == 0) throw ApiException.BadRequest("En az bir Word (.docx) dosyası seçin.");

        // Kural: her kitapçık ayrı dosya, adı kitapçık harfiyle biter (…_A.docx). Harf yalnızca dosya adından alınır.
        var examBooklets = ExamService.BookletsOf(exam);
        var letters = new List<string>();
        foreach (var f in files)
        {
            if (!f.FileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
                throw new ApiException(400, $"\"{f.FileName}\" bir Word (.docx) dosyası değil. Yalnızca .docx kabul edilir.") { Code = "DOCX_WRONG_TYPE" };
            var l = DocxQuestionParser.LetterFromFileName(f.FileName)
                ?? throw new ApiException(400, $"\"{f.FileName}\" adı kurala uymuyor. {DocxQuestionParser.FileNameRule}") { Code = "DOCX_BAD_NAME" };
            if (!examBooklets.Contains(l))
                throw new ApiException(400, $"\"{f.FileName}\": {l} kitapçığı bu sınavın cevap anahtarında yok (kitapçıklar: {string.Join(", ", examBooklets)}).") { Code = "DOCX_UNKNOWN_BOOKLET" };
            letters.Add(l);
        }
        var dupes = letters.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
            throw new ApiException(400, $"Aynı kitapçık için birden fazla dosya seçildi ({string.Join(", ", dupes)}). Her kitapçıktan bir dosya yükleyin.") { Code = "DOCX_DUPLICATE_BOOKLET" };

        var parsed = new List<ParsedBooklet>();
        foreach (var f in files)
        {
            if (f.Length == 0) throw new ApiException(400, $"\"{f.FileName}\" boş.") { Code = "DOCX_EMPTY" };
            if (f.Length > MaxFileBytes) throw new ApiException(400, $"\"{f.FileName}\" çok büyük (en fazla 15 MB).") { Code = "DOCX_TOO_LARGE" };

            using var ms = new MemoryStream();
            await f.CopyToAsync(ms);
            try
            {
                parsed.Add(DocxQuestionParser.Parse(ms.ToArray(), f.FileName));
            }
            catch (DocxParseException ex)
            {
                throw new ApiException(400, ex.Message.Contains(f.FileName) ? ex.Message : $"{f.FileName}: {ex.Message}") { Code = "DOCX_PARSE", Detail = f.FileName };
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Word dosyası ayrıştırılamadı: {File}", f.FileName);
                throw new ApiException(400, $"\"{f.FileName}\" okunurken beklenmeyen bir hata oluştu.") { Code = "DOCX_PARSE", Detail = ex.Message };
            }
        }

        var warnings = new List<string>();
        var booklets = parsed.Select(p => (P: p, Letter: p.Letter!, Source: p.LetterSource)).OrderBy(b => b.Letter).ToList();

        foreach (var b in booklets)
        {
            if (b.P.Questions.Count != exam.QuestionCount)
                b.P.Warnings.Add($"{b.P.Questions.Count} soru okundu; cevap anahtarında {exam.QuestionCount} soru var. " +
                                 "Eksik/fazla okunan soru varsa Word dosyasındaki numaraları kontrol edin.");
            var nums = b.P.Questions.Select(q => q.No).ToList();
            if (nums.Distinct().Count() != nums.Count)
                b.P.Warnings.Add("Aynı numaralı birden fazla soru bulundu.");
        }

        var missing = examBooklets.Where(l => booklets.All(b => b.Letter != l)).ToList();
        if (missing.Count > 0 && examBooklets.Count > 1)
            warnings.Add($"Cevap anahtarında {string.Join(", ", examBooklets)} kitapçıkları var; {string.Join(", ", missing)} kitapçığı yüklenmedi. " +
                         "Yüklenmeyen kitapçığın çıktıları otomatik doldurulmaz.");
        // Kitapçıklar arası eşleştirme: başvuru = ilk kitapçık (genellikle A)
        var matched = new List<AutoPairDto>();
        var suggestions = new List<AutoPairDto>();
        for (int k = 1; k < booklets.Count; k++)
        {
            var (m, s) = QuestionMatcher.Match(booklets[0].P.Questions, booklets[k].P.Questions);
            matched.AddRange(m.Select(x => new AutoPairDto(k, x.RefNo, x.OtherNo, x.Score, x.Exact ? "exact" : "similar")));
            suggestions.AddRange(s.Select(x => new AutoPairDto(k, x.RefNo, x.OtherNo, x.Score, "suggested")));
        }

        _log.LogInformation("Otomatik eşleştirme: sınav {Exam}, {Files} dosya, {Booklets} kitapçık, {Matched} otomatik eşleşme, {Sugg} öneri",
            exam.Id, files.Count, booklets.Count, matched.Count, suggestions.Count);

        return new AutoParseResultDto(
            booklets.Select((b, i) => new AutoBookletDto(i, b.P.FileName, b.Letter, b.Source,
                b.P.Questions.Select(q => new AutoQuestionDto(q.No, q.Stem, q.Options)).ToList(), b.P.Warnings)).ToList(),
            matched, suggestions, examBooklets, exam.QuestionCount, _gemini.IsConfigured, warnings);
    }

    // =====================================================================
    // 2b) Açıkta kalan soruları Gemini ile eşleştir (isteğe bağlı, tek istek)
    // =====================================================================
    public async Task<AutoAiPairResultDto> AiPairAsync(Exam exam, AutoAiPairRequest req)
    {
        ExamService.RequireStep(exam, 5);
        var refB = req.Booklets.FirstOrDefault(b => b.Key == 0);
        var others = req.Booklets.Where(b => b.Key != 0 && b.Questions.Count > 0).ToList();
        if (refB == null || refB.Questions.Count == 0 || others.Count == 0)
            throw ApiException.BadRequest("Eşleştirilecek açıkta soru yok.");

        var sb = new StringBuilder();
        sb.AppendLine("Bir sınavın farklı kitapçıklarında soruların sırası (ve bazen şıkların sırası ya da küçük yazım ayrıntıları) değişir.");
        sb.AppendLine("Aşağıda BAŞVURU kitapçığında ve diğer kitapçıklarda eşleşmemiş sorular var. Aynı soruyu (aynı bilgiyi ölçen, içeriği aynı) bul.");
        sb.AppendLine("Kurallar: yalnızca gerçekten aynı olan soruları eşleştir; emin değilsen eşleştirme. Bir soru en fazla bir kez kullanılır.");
        sb.AppendLine();
        sb.AppendLine("### BAŞVURU KİTAPÇIĞI (key=0)");
        foreach (var q in refB.Questions) sb.AppendLine($"[ref_no={q.No}] {Clip(Text(q))}");
        foreach (var b in others)
        {
            sb.AppendLine();
            sb.AppendLine($"### KİTAPÇIK key={b.Key}");
            foreach (var q in b.Questions) sb.AppendLine($"[other_no={q.No}] {Clip(Text(q))}");
        }

        var schema = new JsonObject
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["other_key"] = new JsonObject { ["type"] = "INTEGER" },
                    ["ref_no"] = new JsonObject { ["type"] = "INTEGER" },
                    ["other_no"] = new JsonObject { ["type"] = "INTEGER" },
                },
                ["required"] = new JsonArray("other_key", "ref_no", "other_no"),
                ["propertyOrdering"] = new JsonArray("other_key", "ref_no", "other_no"),
            },
        };

        var ai = await _gemini.GenerateJsonAsync(sb.ToString(), schema, ExpectArray);
        var arr = (JsonArray)ai.Json;

        var refNos = refB.Questions.Select(q => q.No).ToHashSet();
        var otherNos = others.ToDictionary(b => b.Key, b => b.Questions.Select(q => q.No).ToHashSet());
        var usedRef = new HashSet<(int, int)>();
        var usedOther = new HashSet<(int, int)>();
        var pairs = new List<AutoPairDto>();
        foreach (var it in arr)
        {
            int? key = Int(it?["other_key"]), r = Int(it?["ref_no"]), o = Int(it?["other_no"]);
            if (key == null || r == null || o == null) continue;
            if (!otherNos.TryGetValue(key.Value, out var set) || !set.Contains(o.Value) || !refNos.Contains(r.Value)) continue;
            if (!usedRef.Add((key.Value, r.Value)) || !usedOther.Add((key.Value, o.Value))) continue;
            pairs.Add(new AutoPairDto(key.Value, r.Value, o.Value, 0, "ai"));
        }
        return new AutoAiPairResultDto(pairs, ai.ModelName, ai.Notes);
    }

    // =====================================================================
    // 3) Benzersiz sorular ↔ öğrenme çıktıları (TEK Gemini isteği)
    // =====================================================================
    public async Task<AutoOutcomeResultDto> OutcomesAsync(Exam exam, AutoOutcomeRequest req)
    {
        ExamService.RequireStep(exam, 5);
        var outcomes = await _db.LearningOutcomes.Where(o => o.CourseCode == exam.Course.Code).OrderBy(o => o.Code).ToListAsync();
        if (outcomes.Count == 0)
            throw new ApiException(400, "Bu dersin öğrenme çıktısı yok. Önce çıktıları ekleyin ya da Bologna'dan getirin.") { Code = "NO_OUTCOMES" };
        if (req.Questions.Count == 0)
            throw new ApiException(400, "Eşleştirilecek soru yok.") { Code = "NO_QUESTIONS" };
        if (req.Questions.Count > 400)
            throw new ApiException(400, "Tek seferde en fazla 400 soru eşleştirilebilir.") { Code = "TOO_MANY_QUESTIONS" };
        if (req.Questions.Select(q => q.Id).Distinct().Count() != req.Questions.Count)
            throw new ApiException(400, "Soru kimlikleri tekrar ediyor.") { Code = "DUPLICATE_IDS" };

        var warnings = new List<string>();
        var examBooklets = ExamService.BookletsOf(exam);

        // Kitapçık/soru numarası geçerli olmayan eşleşmeleri ayıkla
        var questions = new List<MasterQuestionDto>();
        int dropped = 0;
        foreach (var q in req.Questions)
        {
            var maps = (q.Mappings ?? new()).Where(kv => examBooklets.Contains(kv.Key) && kv.Value >= 1 && kv.Value <= exam.QuestionCount)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            dropped += (q.Mappings?.Count ?? 0) - maps.Count;
            if (maps.Count > 0) questions.Add(q with { Mappings = maps }); // boşuna API'ye gönderme
        }
        if (dropped > 0)
            warnings.Add($"{dropped} soru numarası sınavın kitapçık/soru aralığı dışında kaldığı için doldurulmadı.");
        if (questions.Count == 0)
            throw new ApiException(400, "Soruların hiçbiri bu sınavın kitapçıklarıyla eşleşmiyor. Kitapçık harflerini kontrol edin.") { Code = "NO_VALID_MAPPINGS" };

        var codes = outcomes.Select(o => o.Code).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir üniversite ölçme-değerlendirme uzmanısın. Görev: her sınav sorusunu, dersin öğrenme çıktılarından (ÖÇ) gerçekten ölçtüğü TÜM çıktılarla eşleştir.");
        sb.AppendLine("Kurallar:");
        sb.AppendLine("- Her soru için tam olarak bir sonuç döndür; master_question_id değerini aynen kullan.");
        sb.AppendLine("- matched_lo_codes: sorunun ölçtüğü çıktıların listesi, en güçlü ilişkili olan önce. Soru tek bir konuyu ölçüyorsa tek kod yaz;");
        sb.AppendLine("  çözümü birden fazla çıktının bilgi/becerisini doğrudan gerektiriyorsa hepsini yaz (2, 3 ya da daha fazla olabilir).");
        sb.AppendLine("  Yalnızca uzaktan ilgili çıktıları EKLEME; her kod sorunun çözümünde gerçekten kullanılan bir kazanıma karşılık gelmeli. En az 1 kod zorunlu.");
        sb.AppendLine("- Kodlar yalnızca aşağıdaki listeden olabilir (yazımı birebir aynı), aynı kod bir soruda tekrar etmesin.");
        sb.AppendLine("- confidence_reason Türkçe, en fazla 1 kısa cümle olsun; birden fazla çıktı seçtiysen her birinin neden gerektiğini kısaca belirt.");
        sb.AppendLine();
        sb.AppendLine($"### DERS: {exam.Course.Code} — {exam.Course.Name}");
        sb.AppendLine("### ÖĞRENME ÇIKTILARI");
        foreach (var o in outcomes) sb.AppendLine($"{o.Code}: {o.Description}");
        sb.AppendLine();
        sb.AppendLine($"### SORULAR ({questions.Count} adet)");
        foreach (var q in questions) sb.AppendLine($"[master_question_id={q.Id}] {Clip(q.Text)}");

        var schema = new JsonObject
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["master_question_id"] = new JsonObject { ["type"] = "INTEGER" },
                    ["matched_lo_codes"] = new JsonObject
                    {
                        ["type"] = "ARRAY",
                        ["items"] = new JsonObject { ["type"] = "STRING", ["enum"] = new JsonArray(codes.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()) },
                        ["minItems"] = 1,
                    },
                    ["confidence_reason"] = new JsonObject { ["type"] = "STRING" },
                },
                ["required"] = new JsonArray("master_question_id", "matched_lo_codes", "confidence_reason"),
                ["propertyOrdering"] = new JsonArray("master_question_id", "matched_lo_codes", "confidence_reason"),
            },
        };

        _log.LogInformation("Gemini ÖÇ eşleştirmesi: sınav {Exam}, {Q} soru, {O} çıktı, istem {Len} karakter",
            exam.Id, questions.Count, outcomes.Count, sb.Length);
        var ai = await _gemini.GenerateJsonAsync(sb.ToString(), schema, ExpectArray);
        var arr = (JsonArray)ai.Json;

        var byId = questions.ToDictionary(q => q.Id);
        var byCode = outcomes.ToDictionary(o => o.Code.Trim(), o => o, StringComparer.OrdinalIgnoreCase);
        var items = new Dictionary<int, AutoOutcomeItemDto>();
        var badCodes = new List<string>();
        int unknownIds = 0, duplicates = 0;
        foreach (var it in arr)
        {
            var id = Int(it?["master_question_id"]);
            // Liste beklenir; model tek metin döndürürse de kabul edilir
            var rawCodes = it?["matched_lo_codes"] switch
            {
                JsonArray a => a.Select(x => (x as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : null).ToList(),
                JsonValue v when v.TryGetValue<string>(out var s) => new List<string?> { s.Trim() },
                _ => (it?["matched_lo_code"] as JsonValue)?.TryGetValue<string>(out var s1) == true ? new List<string?> { s1.Trim() } : new List<string?>(),
            };
            var reason = (it?["confidence_reason"] as JsonValue)?.TryGetValue<string>(out var r) == true ? r.Trim() : "";
            if (id == null || !byId.TryGetValue(id.Value, out var q)) { unknownIds++; continue; }
            var found = new List<LearningOutcome>();
            foreach (var code in rawCodes)
            {
                if (code == null || !byCode.TryGetValue(code, out var oc)) { badCodes.Add(code ?? "(boş)"); continue; }
                if (!found.Contains(oc)) found.Add(oc);
            }
            if (found.Count == 0) continue;
            if (items.ContainsKey(id.Value)) { duplicates++; continue; }
            items[id.Value] = new AutoOutcomeItemDto(id.Value, q.Mappings, found.Select(o => o.Code).ToList(), reason, found.Select(o => o.Id).ToList());
        }

        if (items.Count == 0)
            throw new ApiException(502, "Gemini yanıtında kullanılabilir eşleşme yok.")
            {
                Code = "GEMINI_NO_RESULT",
                Detail = Clip($"Geçersiz kodlar: {string.Join(", ", badCodes.Distinct())}; bilinmeyen soru: {unknownIds}. Yanıt: {arr.ToJsonString()}"),
            };

        var missingIds = questions.Where(q => !items.ContainsKey(q.Id)).Select(q => q.Id).ToList();
        if (missingIds.Count > 0)
            warnings.Add($"{missingIds.Count} soru için Gemini sonuç döndürmedi; bu soruları elle eşleştirin.");
        if (badCodes.Count > 0)
            warnings.Add($"Gemini {badCodes.Count} soruda listede olmayan çıktı kodu döndürdü ({string.Join(", ", badCodes.Distinct().Take(5))}); bu kodlar atlandı.");
        if (unknownIds > 0 || duplicates > 0)
            _log.LogWarning("Gemini yanıtında {Unknown} bilinmeyen, {Dup} tekrar eden soru vardı.", unknownIds, duplicates);

        return new AutoOutcomeResultDto(items.Values.OrderBy(i => i.MasterQuestionId).ToList(), warnings, ai.ModelName, ai.Notes);
    }

    /// <summary>Yanıt liste değilse hata; GeminiService bu durumda sıradaki modeli dener.</summary>
    private static JsonNode ExpectArray(JsonNode node) =>
        node as JsonArray ?? throw new ApiException(502, "Gemini beklenen listeyi döndürmedi.") { Code = "GEMINI_BAD_SHAPE", Detail = Clip(node.ToJsonString()) };

    private static string Text(AutoQuestionDto q) =>
        q.Options.Count == 0 ? q.Stem : q.Stem + " | " + string.Join(" | ", q.Options.Select((o, i) => $"{(char)('A' + i)}) {o}"));

    private static string Clip(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length <= MaxQuestionChars ? s : s[..MaxQuestionChars] + "…";
    }

    private static int? Int(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return (int)l;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) return p;
        return null;
    }
}
