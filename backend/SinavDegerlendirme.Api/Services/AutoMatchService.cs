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

    private readonly AnswerKeyAiService _keyAi;

    public AutoMatchService(AppDbContext db, GeminiService gemini, ILogger<AutoMatchService> log, AnswerKeyAiService keyAi)
    {
        _db = db;
        _gemini = gemini;
        _log = log;
        _keyAi = keyAi;
    }

    /// <summary>
    /// 1. adımda yüklenen soru dosyalarıyla (bellekte; veritabanında değil) ayrıştırma: dosya yeniden istenmez.
    /// Word dosyası yerelde okunur; PDF'teki sorular yapay zekâyla okunur.
    /// </summary>
    public async Task<AutoParseResultDto> ParseStoredAsync(Exam exam)
    {
        ExamService.RequireStep(exam, 5);
        var stored = _keyAi.StoredFiles(exam.Id);
        if (stored.Count == 0)
            throw new ApiException(400, "1. adımda yüklenen soru dosyası bulunamadı. Soru dosyaları güvenlik gereği kaydedilmez; sunucu yeniden başladıysa ya da üzerinden 12 saatten fazla geçtiyse Word dosyalarını burada ekleyin.") { Code = "NO_QUESTION_FILES" };
        var examBooklets = ExamService.BookletsOf(exam);
        var parsed = new List<ParsedBooklet>();
        foreach (var f in stored.Where(f => examBooklets.Contains(f.Booklet)))
        {
            if (f.ContentType == "application/pdf")
            {
                var qs = await _keyAi.ExtractQuestionsAsync(exam, f);
                if (qs.Count == 0)
                    throw new ApiException(422, $"\"{f.FileName}\" dosyasında yapay zekâ soru bulamadı.") { Code = "AI_NO_QUESTIONS" };
                parsed.Add(new ParsedBooklet(f.FileName, f.Booklet, "filename", qs,
                    new List<string> { "Sorular PDF'ten yapay zekâyla okundu; eşleşmeleri kontrol edin." }));
                continue;
            }
            try
            {
                var p = DocxQuestionParser.Parse(f.Data, f.FileName);
                parsed.Add(p with { Letter = f.Booklet, LetterSource = "filename" });
            }
            catch (DocxParseException ex)
            {
                throw new ApiException(400, ex.Message.Contains(f.FileName) ? ex.Message : $"{f.FileName}: {ex.Message}") { Code = "DOCX_PARSE", Detail = f.FileName };
            }
        }
        if (parsed.Count == 0)
            throw new ApiException(400, "1. adımdaki soru dosyalarının kitapçıkları bu sınavın cevap anahtarında yok.") { Code = "NO_QUESTION_FILES" };
        return await BuildResultAsync(exam, parsed, examBooklets, parsed.Count);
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

        return await BuildResultAsync(exam, parsed, examBooklets, files.Count);
    }

    private async Task<AutoParseResultDto> BuildResultAsync(Exam exam, List<ParsedBooklet> parsed, List<string> examBooklets, int fileCount)
    {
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
            exam.Id, fileCount, booklets.Count, matched.Count, suggestions.Count);

        return new AutoParseResultDto(
            booklets.Select((b, i) => new AutoBookletDto(i, b.P.FileName, b.Letter, b.Source,
                b.P.Questions.Select(q => new AutoQuestionDto(q.No, q.Stem, q.Options)).ToList(), b.P.Warnings)).ToList(),
            matched, suggestions, examBooklets, exam.QuestionCount, await _gemini.IsConfiguredAsync(), warnings);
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

        var ai = await _gemini.GenerateJsonAsync(sb.ToString(), schema, ExpectArray, feature: "otomatik_eslestirme_soru", studentNames: exam.Results.Select(r => r.FullName));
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
        var outcomes = await _db.LearningOutcomes.Where(o => o.CourseCode == exam.Course.Code && o.IsActive).OrderBy(o => o.Code).ToListAsync(); // [YZ] yalnızca etkin sürümler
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
        var byId = questions.ToDictionary(q => q.Id);
        var byCode = outcomes.ToDictionary(o => o.Code.Trim(), o => o, StringComparer.OrdinalIgnoreCase);
        var schema = OutcomeSchema(codes);

        // Çok soruda tek istek hem yavaşlar (zaman aşımı) hem de modeller listeyi yarıda bırakabilir:
        // sorular parçalara bölünür ve parçalar aynı anda gönderilir. Eksik kalan sorular için bir kez daha istenir.
        var started = DateTime.UtcNow;
        var items = new Dictionary<int, AutoOutcomeItemDto>();
        var badCodes = new List<string>();
        var models = new List<string>();
        var notes = new List<string>();
        var errors = new List<ApiException>();
        int unknownIds = 0, duplicates = 0;

        async Task RunRound(List<MasterQuestionDto> qs, int budgetSeconds, bool fillRound)
        {
            var chunks = qs.Chunk(ChunkSize).ToList();
            var tasks = chunks.Select(async (chunk, ci) =>
            {
                var label = chunks.Count > 1 || fillRound
                    ? $"{(fillRound ? "Eksik sorular" : $"{ci + 1}. bölüm")} ({chunk.Length} soru)"
                    : null;
                var prompt = OutcomePrompt(exam, outcomes, chunk);
                _log.LogInformation("Gemini ÖÇ eşleştirmesi: sınav {Exam}, {Part}, {Q} soru, {O} çıktı, istem {Len} karakter",
                    exam.Id, label ?? "tek istek", chunk.Length, outcomes.Count, prompt.Length);
                try
                {
                    var ids = chunk.Select(q => q.Id).ToHashSet();
                    var ai = await _gemini.GenerateJsonAsync(prompt, schema, node => ExpectCoverage(node, ids), budgetSeconds: budgetSeconds,
                        feature: "otomatik_eslestirme_cikti", studentNames: exam.Results.Select(r => r.FullName));
                    return (Label: label, Ai: ai, Error: (ApiException?)null);
                }
                catch (ApiException ex) { return (Label: label, Ai: (GeminiResult?)null, Error: ex); }
            }).ToList();

            foreach (var (label, ai, error) in await Task.WhenAll(tasks))
            {
                if (error != null)
                {
                    errors.Add(error);
                    _log.LogWarning("Gemini ÖÇ eşleştirmesi {Part} başarısız: {Code} {Message} | {Detail}", label ?? "", error.Code, error.Message, error.Detail);
                    continue;
                }
                models.Add(ai!.ModelName);
                notes.AddRange(ai.Notes.Select(n => label == null ? n : $"{label}: {n}"));
                foreach (var it in (JsonArray)ai.Json)
                {
                    var (id, found, reason, bad) = ReadItem(it, byCode);
                    badCodes.AddRange(bad);
                    if (id == null || !byId.TryGetValue(id.Value, out var q)) { unknownIds++; continue; }
                    if (found.Count == 0) continue;
                    if (items.ContainsKey(id.Value)) { duplicates++; continue; }
                    // [YZ] kod sırası (en güçlü önce) → öncelik: ilk 1, ikinci 2, kalanlar 3; birincil = ilk kod
                    items[id.Value] = new AutoOutcomeItemDto(id.Value, q.Mappings, found.Select(o => o.Code).ToList(), reason, found.Select(o => o.Id).ToList(),
                        found[0].Code, found.Skip(1).Select(o => o.Code).ToList(), reason, found[0].Id, found.Skip(1).Select(o => o.Id).ToList(),
                        found.Select((_, i) => OutcomePriorities.FromOrder(i)).ToList());
                }
            }
        }

        await RunRound(questions, 240, fillRound: false);

        var missing = questions.Where(q => !items.ContainsKey(q.Id)).ToList();
        var elapsed = (DateTime.UtcNow - started).TotalSeconds;
        if (missing.Count > 0 && items.Count > 0 && elapsed < 150)
        {
            _log.LogInformation("Gemini {Missing} soruyu döndürmedi; yalnızca bu sorular için yeniden isteniyor", missing.Count);
            await RunRound(missing, (int)Math.Max(60, 280 - elapsed), fillRound: true);
            missing = questions.Where(q => !items.ContainsKey(q.Id)).ToList();
        }

        if (items.Count == 0)
        {
            var first = errors.FirstOrDefault();
            if (first != null && errors.Count == 1) throw first;
            if (first != null)
                throw new ApiException(first.StatusCode, first.Message) { Code = first.Code, Detail = Clip(string.Join(" || ", errors.Select(e => $"{e.Code}: {e.Detail ?? e.Message}"))) };
            throw new ApiException(502, "Gemini yanıtında kullanılabilir eşleşme yok.")
            {
                Code = "GEMINI_NO_RESULT",
                Detail = Clip($"Geçersiz kodlar: {string.Join(", ", badCodes.Distinct())}; bilinmeyen soru: {unknownIds}."),
            };
        }

        if (missing.Count > 0)
        {
            var nums = missing.Select(q => q.Mappings.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}-{kv.Value}").First());
            warnings.Add($"{missing.Count} soru için Gemini sonuç döndürmedi ({string.Join(", ", nums.Take(12))}{(missing.Count > 12 ? "…" : "")}); bu soruları elle eşleştirin ya da tekrar deneyin.");
            _log.LogWarning("Gemini ÖÇ eşleştirmesi: {Missing}/{Total} soru eksik kaldı", missing.Count, questions.Count);
        }
        if (errors.Count > 0)
            warnings.Add($"Bazı bölümler için Gemini yanıt vermedi: {errors[0].Message}");
        if (badCodes.Count > 0)
            warnings.Add($"Gemini {badCodes.Count} yerde listede olmayan çıktı kodu döndürdü ({string.Join(", ", badCodes.Distinct().Take(5))}); bu kodlar atlandı.");
        if (unknownIds > 0 || duplicates > 0)
            _log.LogWarning("Gemini yanıtında {Unknown} bilinmeyen, {Dup} tekrar eden soru vardı.", unknownIds, duplicates);

        var modelName = string.Join(", ", models.Distinct());
        var result = new AutoOutcomeResultDto(items.Values.OrderBy(i => i.MasterQuestionId).ToList(), warnings, modelName, notes);
        // Yapay zekâ bir kez çalıştı: sonuç hemen saklanır (sayfa kapansa da kaybolmasın). Soru metni yazılmaz.
        ExamService.WriteAutoMatch(exam, new SavedAutoMatchDto(result, req.OptionMaps, DateTime.UtcNow, Applied: false));
        await _db.SaveChangesAsync();
        return result;
    }

    /// <summary>Tek istekte gönderilen en fazla soru sayısı (çok soruda istekler bölünür ve aynı anda gönderilir).</summary>
    public const int ChunkSize = 35;

    private static string OutcomePrompt(Exam exam, List<LearningOutcome> outcomes, IReadOnlyCollection<MasterQuestionDto> questions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir üniversite ölçme-değerlendirme uzmanısın. Görev: her sınav sorusunu, dersin öğrenme çıktılarıyla (ÖÇ) ÖNCELİK SIRASIYLA eşleştir.");
        sb.AppendLine("Kurallar:");
        sb.AppendLine($"- Aşağıdaki {questions.Count} sorunun HER BİRİ için tam olarak bir sonuç döndür (toplam {questions.Count} öğe); hiçbir soruyu atlama. master_question_id değerini aynen kullan.");
        sb.AppendLine("- matched_lo_codes: sorunun ölçtüğü çıktı kodları, EN GÜÇLÜ ÖNCE (en az bir kod). İlk kod 1. öncelik olacak (soruyla en çok eşleşen çıktı), " +
                      "ikinci kod 2. öncelik olacak (en çok uyuşan ikinci çıktı), diğerleri 3. öncelik olacak (diğer uyuşan çıktılar).");
        sb.AppendLine("  Yalnızca uzaktan ilgili çıktıları EKLEME; ilk koddan sonraki her kod, sorunun çözümünde gerçekten kullanılan bir kazanıma karşılık gelmeli. Bir kodu tekrar yazma.");
        sb.AppendLine("- Kodlar yalnızca aşağıdaki listeden olabilir (yazımı birebir aynı).");
        sb.AppendLine("- rationale Türkçe, en fazla 1 kısa cümle (15 kelimeyi geçmesin): neden bu çıktı(lar).");
        sb.AppendLine();
        sb.AppendLine($"### DERS: {exam.Course.Code} — {exam.Course.Name}");
        sb.AppendLine("### ÖĞRENME ÇIKTILARI");
        foreach (var o in outcomes) sb.AppendLine($"{o.Code}: {o.Description}");
        sb.AppendLine();
        sb.AppendLine($"### SORULAR ({questions.Count} adet)");
        foreach (var q in questions) sb.AppendLine($"[master_question_id={q.Id}] {Clip(q.Text)}");
        return sb.ToString();
    }

    private static JsonObject OutcomeSchema(List<string> codes)
    {
        JsonObject CodeEnum() => new() { ["type"] = "STRING", ["enum"] = new JsonArray(codes.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()) };
        return new JsonObject
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["master_question_id"] = new JsonObject { ["type"] = "INTEGER" },
                    ["matched_lo_codes"] = new JsonObject { ["type"] = "ARRAY", ["items"] = CodeEnum() },
                    ["rationale"] = new JsonObject { ["type"] = "STRING" },
                },
                ["required"] = new JsonArray("master_question_id", "matched_lo_codes", "rationale"),
                ["propertyOrdering"] = new JsonArray("master_question_id", "matched_lo_codes", "rationale"),
            },
        };
    }

    /// <summary>
    /// Bir yanıt öğesini okur: soru kimliği, geçerli çıktılar (en güçlü önce: ilki 1., ikincisi 2., kalanlar 3. öncelik), gerekçe,
    /// listede olmayan kodlar. matched_lo_codes (+ rationale / confidence_reason) ve önceki primary_lo + secondary_los biçimi okunur.
    /// </summary>
    private static (int? Id, List<LearningOutcome> Found, string Reason, List<string> Bad) ReadItem(JsonNode? it, Dictionary<string, LearningOutcome> byCode)
    {
        var id = Int(it?["master_question_id"]);
        static string? Str(JsonNode? n) => (n as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : null;
        static List<string?> Strs(JsonNode? n) => n switch
        {
            JsonArray a => a.Select(Str).ToList(),
            JsonValue v when v.TryGetValue<string>(out var s) => new List<string?> { s.Trim() },
            _ => new List<string?>(),
        };

        var rawCodes = new List<string?>();
        var primary = Str(it?["primary_lo"]);
        if (primary != null)
        {
            rawCodes.Add(primary);
            rawCodes.AddRange(Strs(it?["secondary_los"]));
        }
        else
        {
            // matched_lo_codes: en güçlü önce
            rawCodes.AddRange(Strs(it?["matched_lo_codes"]));
            if (rawCodes.Count == 0 && Str(it?["matched_lo_code"]) is { } one) rawCodes.Add(one);
        }
        var reason = Str(it?["rationale"]) ?? Str(it?["confidence_reason"]) ?? "";
        var found = new List<LearningOutcome>();
        var bad = new List<string>();
        foreach (var code in rawCodes)
        {
            if (code == null || !byCode.TryGetValue(code, out var oc)) { bad.Add(code ?? "(boş)"); continue; }
            if (!found.Contains(oc)) found.Add(oc);
        }
        return (id, found, reason, bad);
    }

    /// <summary>
    /// Yanıt liste olmalı ve istenen soruların en az yarısını kapsamalı; değilse (ör. model listeyi yarıda kesti)
    /// GeminiService sıradaki modeli dener. Yarıdan fazlası gelirse eksikler ayrıca istenir.
    /// </summary>
    public static JsonNode ExpectCoverage(JsonNode node, IReadOnlySet<int> ids)
    {
        var arr = ExpectArray(node) as JsonArray;
        var got = arr!.Select(it => Int(it?["master_question_id"])).Where(i => i != null && ids.Contains(i.Value)).Distinct().Count();
        if (got * 2 < ids.Count)
            throw new ApiException(502, $"Gemini {ids.Count} sorudan yalnızca {got} tanesini döndürdü.")
            {
                Code = "GEMINI_INCOMPLETE",
                Detail = Clip($"{got}/{ids.Count} soru döndü. Yanıt: {arr.ToJsonString()}"),
            };
        return arr;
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
