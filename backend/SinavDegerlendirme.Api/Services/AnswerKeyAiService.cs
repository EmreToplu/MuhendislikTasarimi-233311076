using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YZ] Soru dosyasından (PDF ya da Word) cevap anahtarı çıkarma. Yapay zekâ yalnızca ÖNERİ üretir:
/// cevap ya da puan belgede açıkça yoksa null bırakılır, okunamayanlar uydurulmaz; anahtar öğretim elemanı onaylamadan kesinleşmez
/// (Exam.AnswerKeyApprovedAt). Hiçbir not alanına dokunulmaz.
/// </summary>
public class AnswerKeyAiService
{
    public const long MaxFileBytes = 12_000_000;   // base64 sonrası Gemini istek sınırının altında kalsın
    public const int MaxTextChars = 80_000;
    private static readonly Regex NameRule = new(@"_([A-D])\.(docx|pdf)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public const string FileNameRule = "Soru dosyası adı kitapçık harfiyle bitmelidir: …_A.docx / …_A.pdf, …_B.pdf (tek kitapçıkta da …_A).";

    private readonly AppDbContext _db;
    private readonly GeminiService _gemini;
    private readonly ILogger<AnswerKeyAiService> _log;
    private readonly QuestionFileStore _files;

    public AnswerKeyAiService(AppDbContext db, GeminiService gemini, ILogger<AnswerKeyAiService> log, QuestionFileStore files)
    {
        _db = db;
        _files = files;
        _gemini = gemini;
        _log = log;
    }

    public static string? LetterFromFileName(string fileName)
    {
        var m = NameRule.Match(fileName.Trim());
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
    }

    /// <summary>Sınav tamamlanınca ya da sıfırlanınca bellekteki soru dosyaları silinir.</summary>
    public void ClearFiles(int examId) => _files.Clear(examId);

    public Task<List<QuestionFileDto>> ListFilesAsync(int examId) =>
        Task.FromResult(_files.Get(examId).Select(f => new QuestionFileDto(f.Id, f.Booklet, f.FileName, f.Data.Length)).ToList());

    /// <summary>
    /// Soru dosyalarını doğrular ve kitapçık başına yalnızca bellekte tutar (aynı kitapçığın eski dosyasının yerine geçer).
    /// Sorular veritabanında saklanmaz.
    /// </summary>
    public async Task StoreFilesAsync(Exam exam, IReadOnlyList<IFormFile> files, bool replaceAll)
    {
        var parsed = new List<ExamQuestionFile>();
        foreach (var f in files.Where(f => f.Length > 0))
        {
            var letter = LetterFromFileName(f.FileName)
                ?? throw new ApiException(400, $"\"{f.FileName}\" adı kurala uymuyor. {FileNameRule}") { Code = "QFILE_BAD_NAME" };
            if (exam.CompletedStep >= 1 && letter[0] - 'A' >= Math.Max(1, exam.BookletCount))
                throw new ApiException(400, $"\"{f.FileName}\": sınavda {Math.Max(1, exam.BookletCount)} kitapçık var; {letter} kitapçığı yok.") { Code = "QFILE_UNKNOWN_BOOKLET" };
            if (f.Length > MaxFileBytes)
                throw new ApiException(400, $"\"{f.FileName}\" çok büyük (en fazla 12 MB).") { Code = "QFILE_TOO_LARGE" };
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms);
            var bytes = ms.ToArray();
            var isPdf = f.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            if (isPdf && !(bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F'))
                throw new ApiException(400, $"\"{f.FileName}\" geçerli bir PDF dosyası değil.") { Code = "QFILE_BAD_PDF" };
            parsed.Add(new ExamQuestionFile
            {
                ExamId = exam.Id, Booklet = letter, FileName = f.FileName, Data = bytes,
                ContentType = isPdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            });
        }
        var dup = parsed.GroupBy(p => p.Booklet).FirstOrDefault(g => g.Count() > 1);
        if (dup != null)
            throw new ApiException(400, $"Aynı kitapçık için birden fazla soru dosyası seçildi ({dup.Key}).") { Code = "QFILE_DUPLICATE" };

        _files.Put(exam.Id, parsed, replaceAll);
    }

    public async Task<AiKeyParseResultDto> ParseAsync(Exam exam, IReadOnlyList<IFormFile>? uploaded)
    {
        ExamService.RequireStep(exam, 2);
        if (uploaded is { Count: > 0 }) await StoreFilesAsync(exam, uploaded, replaceAll: false);
        var stored = _files.Get(exam.Id);
        if (stored.Count == 0)
            throw new ApiException(400, "Soru dosyası yok. Soru dosyaları güvenlik gereği kaydedilmez; sunucu yeniden başladıysa ya da üzerinden uzun süre geçtiyse dosyayı burada yeniden ekleyin.") { Code = "NO_QUESTION_FILES" };

        // Çoktan seçmeli (ve karmanın optik kısmı): sorular yapay zekâya çözdürülür. Açık uçluda yalnızca soru/puan okunur.
        if (exam.Method != ExamMethod.OpenEnded) return await SolveAsync(exam, stored);

        var mc = exam.Method == ExamMethod.MultipleChoice;
        var schema = Schema();
        var names = exam.Results.Select(r => r.FullName).ToList();

        var tasks = stored.Select(async f =>
        {
            try
            {
                var (prompt, attachments) = Build(f, exam);
                var ai = await _gemini.GenerateJsonAsync(prompt, schema, ExpectQuestions, feature: "anahtar_ayristirma",
                    studentNames: names, attachments: attachments);
                return (File: f, Ai: ai, Error: (ApiException?)null);
            }
            catch (ApiException ex) { return (File: f, Ai: (GeminiResult?)null, Error: ex); }
        }).ToList();
        var results = await Task.WhenAll(tasks);

        var booklets = new List<AiKeyBookletDto>();
        var notes = new List<string>();
        var models = new List<string>();
        string? version = null;
        ApiException? firstError = null;
        var readTotal = 0; // yapay zekânın gerçekten döndürdüğü soru sayısı (Normalize eksikleri boş satırla tamamlar)
        foreach (var (file, ai, error) in results)
        {
            if (error != null)
            {
                firstError ??= error;
                booklets.Add(new AiKeyBookletDto(file.Booklet, file.FileName, new(), new() { $"Yapay zekâ bu dosyayı ayrıştıramadı: {error.Message}" }));
                continue;
            }
            models.Add(ai!.ModelName);
            version ??= ai.ModelVersion;
            notes.AddRange(ai.Notes.Select(n => $"{file.Booklet} kitapçığı: {n}"));
            var raw = ReadQuestions(ai.Json);
            readTotal += raw.Count;
            var (qs, warnings) = AiAnswerKey.Normalize(raw, exam.QuestionCount > 0 ? exam.QuestionCount : null);
            if (raw.Count == 0) warnings.Insert(0, "Yapay zekâ bu dosyada soru bulamadı.");
            booklets.Add(new AiKeyBookletDto(file.Booklet, file.FileName, qs, warnings));
        }
        if (booklets.All(b => b.Questions.Count == 0) && firstError != null) throw firstError;

        // Sonuç kullanılamıyorsa açıkça başarısız sayılır (boş tabloyla "başarılı" görünmesin)
        var detail = notes.Count > 0 ? string.Join("\n", notes) : null;
        if (readTotal == 0)
            throw new ApiException(422, "Anahtar çıkarılamadı: yapay zekâ soru dosyalarında hiç soru bulamadı. Dosyanın doğru sınava ait olduğunu ve soruların metin olarak okunabildiğini kontrol edin; anahtarı optikten seçebilir ya da elle girebilirsiniz.")
                { Code = "AI_KEY_NO_QUESTIONS", Detail = detail };
        if (mc && booklets.All(b => b.Questions.All(q => string.IsNullOrWhiteSpace(q.Correct))))
            throw new ApiException(422, $"Anahtar çıkarılamadı: yapay zekâ {readTotal} soruyu okudu ama dosyada hiçbir sorunun doğru cevabı belirtilmemiş. Yapay zekâ cevap tahmin etmez; yalnızca dosyada yazan (cevap anahtarı bölümü, işaretli şık) cevapları alır. Anahtarı optikten seçin ya da elle girin.")
                { Code = "AI_KEY_NO_ANSWERS", Detail = detail };

        // Önerilen anahtar onaylanana kadar kesinleşmez: 3. adıma geçiş engellenir
        exam.AnswerKeyAiSourced = true;
        exam.AnswerKeyApprovedAt = null;
        exam.AnswerKeyApprovedBy = null;
        await _db.SaveChangesAsync();
        _log.LogInformation("YZ cevap anahtarı: sınav {Exam}, {Files} dosya, {Models}", exam.Id, stored.Count, string.Join(", ", models.Distinct()));

        return new AiKeyParseResultDto(booklets, string.Join(", ", models.Distinct()), version, notes, exam.QuestionCount, mc);
    }

    // ================================================================== Soruları yapay zekâya çözdürme

    /// <summary>Bir istekte çözdürülen soru sayısı.</summary>
    public const int SolveBatchSize = 10;
    private const int SolveParallel = 3;

    /// <summary>
    /// [YZ] Cevap anahtarını yapay zekâya sorular çözdürülerek önerir:
    /// 1) Her kitapçığın soruları yerelde okunur (Word; PDF'in metni). Okunamazsa o dosyanın soruları yapay zekâyla okunur.
    /// 2) Birden fazla kitapçık varsa diğerleri ilk kitapçığa (A) soru metni benzerliğiyle eşleştirilir (5. adımdaki yöntem).
    /// 3) Yalnızca ilk kitapçığın soruları 10'arlı gruplarla çözdürülür; eşleşmeyen sorular ayrıca çözdürülür.
    /// 4) Diğer kitapçıkların cevabı eşleşen sorunun doğru şıkkının metninden bulunur (şık sırası değişse de).
    /// Sonuç öneridir: öğretim elemanı onaylamadan anahtar kesinleşmez. Soru metinleri veritabanına yazılmaz.
    /// </summary>
    private async Task<AiKeyParseResultDto> SolveAsync(Exam exam, List<ExamQuestionFile> stored)
    {
        var mcCount = exam.Method == ExamMethod.Mixed ? Math.Clamp(exam.McQuestionCount, 0, exam.QuestionCount) : exam.QuestionCount;
        var expected = mcCount > 0 ? mcCount : (int?)null;
        var notes = new List<string>();
        var models = new List<string>();
        string? version = null;
        void Track(GeminiResult r, string prefix)
        {
            models.Add(r.ModelName);
            version ??= r.ModelVersion;
            notes.AddRange(r.Notes.Select(n => $"{prefix}: {n}"));
        }

        // 1) Kitapçıkları oku
        var booklets = new List<(ExamQuestionFile File, List<ParsedQuestion> Qs, List<string> Warnings)>();
        foreach (var f in stored.OrderBy(f => f.Booklet))
        {
            var (qs, warns) = ReadLocally(f);
            if (qs.Count == 0 || (expected is { } e && qs.Count < Math.Max(1, e / 2)))
            {
                var ai = await ExtractQuestionsAsync(exam, f);
                if (ai.Count > qs.Count)
                {
                    qs = ai;
                    warns = new List<string> { "Sorular dosyadan doğrudan okunamadı; yapay zekâyla okundu." };
                }
            }
            if (expected is { } m) qs = qs.Where(q => q.No <= m).ToList(); // karmada yalnızca optik sorular
            booklets.Add((f, qs, warns));
        }
        if (booklets.All(b => b.Qs.Count == 0))
            throw new ApiException(422, "Anahtar çıkarılamadı: soru dosyalarında soru bulunamadı. Soruların başında 1, 2, 3 … biçiminde numara olmalı; resim olarak eklenmiş sorular okunamaz. Anahtarı optikten seçin ya da elle girin.")
                { Code = "AI_KEY_NO_QUESTIONS" };

        var reference = booklets.First(b => b.Qs.Count > 0);
        var refByNo = reference.Qs.ToDictionary(q => q.No);

        // 2) Diğer kitapçıkları ilk kitapçığa eşleştir
        var links = new Dictionary<string, Dictionary<int, (int RefNo, bool Sure)>>(); // kitapçık → (soru no → ilk kitapçıktaki no)
        var toSolve = reference.Qs.Select(q => (Key: $"{reference.File.Booklet}-{q.No}", Q: q)).ToList();
        foreach (var b in booklets.Where(b => b.File.Booklet != reference.File.Booklet && b.Qs.Count > 0))
        {
            var (matched, suggestions) = QuestionMatcher.Match(reference.Qs, b.Qs);
            var map = matched.ToDictionary(p => p.OtherNo, p => (p.RefNo, true));
            foreach (var sgg in suggestions.Where(x => !map.ContainsKey(x.OtherNo) && !map.Values.Any(v => v.RefNo == x.RefNo)))
                map[sgg.OtherNo] = (sgg.RefNo, false);
            links[b.File.Booklet] = map;
            var unmatched = b.Qs.Where(q => !map.ContainsKey(q.No)).ToList();
            toSolve.AddRange(unmatched.Select(q => (Key: $"{b.File.Booklet}-{q.No}", Q: q)));
        }

        // 3) Çöz: 10'arlı gruplar, aynı anda en çok 3 istek
        var names = exam.Results.Select(r => r.FullName).ToList();
        var answers = new Dictionary<string, (string? Answer, bool Sure, string? Reason)>();
        var gate = new SemaphoreSlim(SolveParallel);
        var batches = toSolve.Chunk(SolveBatchSize).ToList();
        var failures = new List<string>();
        var tasks = batches.Select(async (batch, bi) =>
        {
            await gate.WaitAsync();
            try
            {
                var keys = batch.Select(x => x.Key).ToList();
                var ai = await _gemini.GenerateJsonAsync(SolvePrompt(exam, batch), SolveSchema(), n => ExpectAnswers(n, keys),
                    feature: "anahtar_cozme", studentNames: names);
                return (Batch: batch, Ai: ai, Error: (ApiException?)null, Index: bi);
            }
            catch (ApiException ex) { return (Batch: batch, Ai: (GeminiResult?)null, Error: ex, Index: bi); }
            finally { gate.Release(); }
        }).ToList();
        foreach (var r in await Task.WhenAll(tasks))
        {
            var label = $"{r.Index + 1}. grup ({r.Batch.First().Key.Split('-')[1]}–{r.Batch.Last().Key.Split('-')[1]}. sorular)";
            if (r.Error != null) { failures.Add($"{label}: {r.Error.Message}"); continue; }
            Track(r.Ai!, label);
            foreach (var it in (r.Ai!.Json["cevaplar"] as JsonArray) ?? new JsonArray())
            {
                var key = (it?["soru"] as JsonValue)?.TryGetValue<string>(out var k) == true ? k : null;
                if (key == null) continue;
                var ans = (it?["cevap"] as JsonValue)?.TryGetValue<string>(out var a) == true ? a?.Trim().ToUpperInvariant() : null;
                var sure = (it?["emin"] as JsonValue)?.TryGetValue<bool>(out var e) != true || e;
                var reason = (it?["neden"] as JsonValue)?.TryGetValue<string>(out var n) == true ? n : null;
                answers[key] = (string.IsNullOrWhiteSpace(ans) ? null : ans, sure, reason);
            }
        }
        if (answers.Count == 0)
            throw new ApiException(502, "Anahtar çıkarılamadı: yapay zekâ soruları çözemedi. Biraz sonra yeniden deneyin ya da anahtarı optikten seçin.")
                { Code = "AI_KEY_SOLVE_FAILED", Detail = string.Join("\n", failures.Concat(notes)) };
        notes.AddRange(failures.Select(f => $"Çözülemeyen {f}"));

        // 4) Sonuçları kitapçıklara yaz
        AiKeyRawQuestion Raw(ParsedQuestion q, string key, string? letter = null, string? extraWarn = null)
        {
            answers.TryGetValue(key, out var a);
            var ans = letter ?? a.Answer;
            var unreadable = ans == null;
            var reason = ans == null ? (a.Reason ?? "Yapay zekâ bu soruyu çözemedi; elle girin.") : null;
            return new AiKeyRawQuestion(q.No, q.Stem, q.Options, ans, null, unreadable, reason);
        }
        var result = new List<AiKeyBookletDto>();
        foreach (var b in booklets)
        {
            var raws = new List<AiKeyRawQuestion>();
            var unsure = new List<int>();
            var loose = new List<int>();
            foreach (var q in b.Qs)
            {
                if (b.File.Booklet == reference.File.Booklet || !links.TryGetValue(b.File.Booklet, out var map) || !map.TryGetValue(q.No, out var link))
                {
                    var key = $"{b.File.Booklet}-{q.No}";
                    raws.Add(Raw(q, key));
                    if (answers.TryGetValue(key, out var a0) && a0.Answer != null && !a0.Sure) unsure.Add(q.No);
                    continue;
                }
                var refQ = refByNo[link.RefNo];
                var refKey = $"{reference.File.Booklet}-{refQ.No}";
                answers.TryGetValue(refKey, out var ra);
                var letter = ra.Answer == null ? null : MapLetter(ra.Answer, refQ, q);
                raws.Add(Raw(q, refKey, letter));
                if (ra.Answer != null && !ra.Sure) unsure.Add(q.No);
                if (!link.Sure) loose.Add(q.No);
            }
            var (qs, warnings) = AiAnswerKey.Normalize(raws, expected);
            // Kontrol edilmesi gereken sorular satırda da işaretlenir
            qs = qs.Select(q =>
            {
                var w = new List<string>();
                if (q.Warning != null) w.Add(q.Warning);
                if (unsure.Contains(q.No)) w.Add("Yapay zekâ bu cevaptan emin değil; kontrol edin.");
                if (loose.Contains(q.No)) w.Add($"{reference.File.Booklet} kitapçığıyla eşleşmesi kesin değil; kontrol edin.");
                return w.Count == 0 ? q : q with { Warning = string.Join(" ", w) };
            }).ToList();
            warnings.InsertRange(0, b.Warnings);
            if (b.File.Booklet != reference.File.Booklet && links.TryGetValue(b.File.Booklet, out var lm))
            {
                var alone = b.Qs.Where(q => !lm.ContainsKey(q.No)).Select(q => q.No).ToList();
                warnings.Insert(0, $"Cevaplar {reference.File.Booklet} kitapçığıyla soru eşleştirmesinden çıkarıldı."
                    + (alone.Count > 0 ? $" Eşleşmeyen {alone.Count} soru ({string.Join(", ", alone.Take(10))}{(alone.Count > 10 ? "…" : "")}) ayrıca çözdürüldü." : ""));
            }
            if (loose.Count > 0)
                warnings.Add($"Eşleşmesi kesin olmayan sorular: {string.Join(", ", loose)}. Kontrol edin.");
            if (unsure.Count > 0)
                warnings.Add($"Yapay zekânın emin olmadığı sorular: {string.Join(", ", unsure)}. Kontrol edin.");
            result.Add(new AiKeyBookletDto(b.File.Booklet, b.File.FileName, qs, warnings));
        }

        var solved = answers.Count(a => a.Value.Answer != null);
        notes.Insert(0, $"{reference.File.Booklet} kitapçığının {reference.Qs.Count} sorusu {batches.Count} grupta ({SolveBatchSize}'ar soru) yapay zekâya çözdürüldü"
            + (booklets.Count > 1 ? "; diğer kitapçıklar soru eşleştirmesiyle dolduruldu." : "."));
        if (solved == 0)
            throw new ApiException(422, "Anahtar çıkarılamadı: yapay zekâ hiçbir soruya cevap veremedi (sorular okunamamış olabilir). Anahtarı optikten seçin ya da elle girin.")
                { Code = "AI_KEY_NO_ANSWERS", Detail = string.Join("\n", notes) };

        exam.AnswerKeyAiSourced = true;
        exam.AnswerKeyApprovedAt = null;
        exam.AnswerKeyApprovedBy = null;
        await _db.SaveChangesAsync();
        _log.LogInformation("YZ cevap anahtarı (çözme): sınav {Exam}, {Booklets} kitapçık, {Solve} soru çözdürüldü, {Batches} grup, {Models}",
            exam.Id, booklets.Count, toSolve.Count, batches.Count, string.Join(", ", models.Distinct()));
        return new AiKeyParseResultDto(result, string.Join(", ", models.Distinct()), version, notes, exam.QuestionCount, true);
    }

    /// <summary>Dosyadaki soruları yapay zekâsız okur: Word doğrudan, PDF metni satır satır.</summary>
    private static (List<ParsedQuestion> Qs, List<string> Warnings) ReadLocally(ExamQuestionFile f)
    {
        try
        {
            var p = f.ContentType == "application/pdf"
                ? DocxQuestionParser.ParseLines(PdfQuestionText.ReadLines(f.Data), f.FileName, f.Booklet)
                : DocxQuestionParser.Parse(f.Data, f.FileName);
            return (p.Questions, p.Warnings.Where(w => !w.Contains("Dosya adında")).ToList());
        }
        catch (DocxParseException) { return (new(), new()); }
    }

    /// <summary>
    /// İlk kitapçıktaki doğru şıkkın karşılığını diğer kitapçıkta bulur: şık metinleri karşılaştırılır (sıra değişmiş olabilir);
    /// şıklar okunamadıysa ya da bulunamazsa aynı harf kullanılır (kitapçıklarda şık sırası aynı kuralı).
    /// </summary>
    public static string MapLetter(string refAnswer, ParsedQuestion refQ, ParsedQuestion other)
    {
        var letters = new List<char>();
        foreach (var ch in refAnswer)
        {
            var i = ch - 'A';
            if (i < 0 || i >= refQ.Options.Count || other.Options.Count == 0) { letters.Add(ch); continue; }
            var target = QuestionMatcher.Normalize(refQ.Options[i]);
            var j = other.Options.FindIndex(o => QuestionMatcher.Normalize(o) == target);
            letters.Add(j >= 0 && target.Length > 0 ? (char)('A' + j) : ch);
        }
        return new string(letters.Distinct().OrderBy(c => c).ToArray());
    }

    private static string SolvePrompt(Exam exam, IEnumerable<(string Key, ParsedQuestion Q)> batch)
    {
        var sb = new StringBuilder();
        var course = exam.Course is { } c ? $"{c.Code} {c.Name}" : "bu ders";
        sb.AppendLine($"Sen {course} dersinin öğretim elemanısın. Aşağıdaki çoktan seçmeli soruları çöz ve her biri için doğru şıkkın harfini ver.");
        sb.AppendLine("Kurallar:");
        sb.AppendLine("- Her soru için tek harf (A, B, C …). Soruda birden fazla doğru şık açıkça isteniyorsa harfleri birlikte yaz (ör. \"AC\").");
        sb.AppendLine("- Soru eksik, okunamaz ya da [GÖRSEL]/[TABLO] gibi metinde olmayan bir içeriğe dayanıyor ve çözülemiyorsa cevap null, neden kısa.");
        sb.AppendLine("- Emin değilsen en olası şıkkı ver ve emin=false yaz.");
        sb.AppendLine("- neden en fazla 12 kelime. Her soru kimliğini (soru alanı) aynen geri yaz; listedeki her soru için bir öğe döndür.");
        sb.AppendLine();
        foreach (var (key, q) in batch)
        {
            sb.AppendLine($"### Soru {key}");
            sb.AppendLine(string.IsNullOrWhiteSpace(q.Stem) ? "(soru metni okunamadı)" : q.Stem.Trim());
            for (int i = 0; i < q.Options.Count; i++) sb.AppendLine($"{(char)('A' + i)}) {q.Options[i].Trim()}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static JsonObject SolveSchema() => new()
    {
        ["type"] = "OBJECT",
        ["properties"] = new JsonObject
        {
            ["cevaplar"] = new JsonObject
            {
                ["type"] = "ARRAY",
                ["items"] = new JsonObject
                {
                    ["type"] = "OBJECT",
                    ["properties"] = new JsonObject
                    {
                        ["soru"] = new JsonObject { ["type"] = "STRING" },
                        ["cevap"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                        ["emin"] = new JsonObject { ["type"] = "BOOLEAN" },
                        ["neden"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                    },
                    ["required"] = new JsonArray("soru", "cevap", "emin"),
                    ["propertyOrdering"] = new JsonArray("soru", "cevap", "emin", "neden"),
                },
            },
        },
        ["required"] = new JsonArray("cevaplar"),
    };

    /// <summary>Yanıt biçimi ve kapsamı: istenen soruların yarısından azı geldiyse sıradaki model denenir.</summary>
    private static JsonNode ExpectAnswers(JsonNode node, List<string> keys)
    {
        var arr = node is JsonArray a ? a : node["cevaplar"] as JsonArray;
        if (arr == null)
            throw new ApiException(502, "Gemini cevap listesini döndürmedi.") { Code = "GEMINI_BAD_SHAPE", Detail = node.ToJsonString() };
        var got = arr.Select(x => (x?["soru"] as JsonValue)?.TryGetValue<string>(out var k) == true ? k : null).Where(k => k != null && keys.Contains(k)).Distinct().Count();
        if (got * 2 < keys.Count)
            throw new ApiException(502, $"Gemini {keys.Count} sorudan yalnızca {got} tanesini yanıtladı.") { Code = "GEMINI_INCOMPLETE" };
        return new JsonObject { ["cevaplar"] = arr.DeepClone() };
    }

    /// <summary>1. adımda yüklenen (bellekteki) soru dosyaları.</summary>
    public List<ExamQuestionFile> StoredFiles(int examId) => _files.Get(examId);

    /// <summary>
    /// [YZ] PDF soru dosyasındaki soruları (no, kısa metin, şıklar) yapay zekâyla okur; 5. adımdaki kitapçık eşleştirmesi için.
    /// Cevap alanı kullanılmaz. Sonuç veritabanına yazılmaz.
    /// </summary>
    public async Task<List<ParsedQuestion>> ExtractQuestionsAsync(Exam exam, ExamQuestionFile f)
    {
        var (prompt, attachments) = Build(f, exam);
        var ai = await _gemini.GenerateJsonAsync(prompt, Schema(), ExpectQuestions, feature: "soru_okuma",
            studentNames: exam.Results.Select(r => r.FullName).ToList(), attachments: attachments);
        return ReadQuestions(ai.Json)
            .Where(q => q.No is > 0)
            .GroupBy(q => q.No!.Value).Select(g => g.First())
            .OrderBy(q => q.No)
            .Select(q => new ParsedQuestion(q.No!.Value, q.Text ?? "", q.Options ?? new List<string>()))
            .ToList();
    }

    private static (string Prompt, IReadOnlyList<GeminiAttachment>? Attachments) Build(ExamQuestionFile f, Exam exam)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir sınav soru dosyasını okuyan asistansın. Dosyadaki her soru için şu alanları döndür:");
        sb.AppendLine("- no: soru numarası.");
        sb.AppendLine("- text: soru metni, en fazla 200 karakterlik kısa hâli. Görsel, denklem, kod ve tabloları yer tutucuyla koru: [GÖRSEL], [DENKLEM: ...], [KOD], [TABLO]. İçeriklerini uydurma.");
        sb.AppendLine("- options: şık metinleri sırayla (A'dan başlayarak; şık harfini metne yazma). Şık yoksa boş liste.");
        sb.AppendLine("- correct: doğru şık harfi (ör. \"C\"). YALNIZCA belgede açıkça belirtilmişse (cevap anahtarı bölümü, işaretlenmiş/kalın/altı çizili doğru şık vb.). Aksi halde null.");
        sb.AppendLine("- points: sorunun puanı; yalnızca belgede açıkça yazıyorsa (ör. \"(5 puan)\", \"her soru 4 puan\"). Aksi halde null.");
        sb.AppendLine("- unreadable: soru metni/şıkları okunamıyorsa (bozuk görüntü, kesik metin vb.) true; değilse false.");
        sb.AppendLine("- reason: unreadable true ise kısa neden; değilse null.");
        sb.AppendLine("ÖNEMLİ: cevap ya da puan belgede açıkça yoksa null bırak, tahmin etme; soruyu kendin çözüp cevap uydurma. Belgede olmayan soru ekleme.");
        sb.AppendLine($"Sınavda {exam.QuestionCount} soru bekleniyor (bu yalnızca bilgidir; belgede kaç soru varsa onları döndür). Yanıt yalnızca JSON olsun.");
        if (f.ContentType == "application/pdf")
        {
            sb.AppendLine("Soru dosyası ekteki PDF'tir.");
            return (sb.ToString(), new[] { new GeminiAttachment("application/pdf", f.Data) });
        }
        string text;
        try { text = DocxQuestionParser.ExtractText(f.Data); }
        catch (DocxParseException ex) { throw new ApiException(400, $"{f.FileName}: {ex.Message}") { Code = "DOCX_PARSE" }; }
        if (string.IsNullOrWhiteSpace(text))
            throw new ApiException(400, $"\"{f.FileName}\" dosyasında metin bulunamadı (sorular resim olarak eklenmiş olabilir; PDF olarak yüklemeyi deneyin).") { Code = "DOCX_EMPTY_TEXT" };
        if (text.Length > MaxTextChars) text = text[..MaxTextChars];
        sb.AppendLine();
        sb.AppendLine("### BELGE METNİ (görseller, denklemler, kodlar ve tablolar yer tutucuyla gösterilmiştir)");
        sb.AppendLine(text);
        return (sb.ToString(), null);
    }

    private static JsonObject Schema() => new()
    {
        ["type"] = "OBJECT",
        ["properties"] = new JsonObject
        {
            ["sorular"] = new JsonObject
            {
                ["type"] = "ARRAY",
                ["items"] = new JsonObject
                {
                    ["type"] = "OBJECT",
                    ["properties"] = new JsonObject
                    {
                        ["no"] = new JsonObject { ["type"] = "INTEGER" },
                        ["text"] = new JsonObject { ["type"] = "STRING" },
                        ["options"] = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "STRING" } },
                        ["correct"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                        ["points"] = new JsonObject { ["type"] = "NUMBER", ["nullable"] = true },
                        ["unreadable"] = new JsonObject { ["type"] = "BOOLEAN" },
                        ["reason"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                    },
                    ["required"] = new JsonArray("no", "text", "options", "unreadable"),
                    ["propertyOrdering"] = new JsonArray("no", "text", "options", "correct", "points", "unreadable", "reason"),
                },
            },
        },
        ["required"] = new JsonArray("sorular"),
    };

    private static JsonNode ExpectQuestions(JsonNode node)
    {
        var arr = node is JsonArray a ? a : node["sorular"] as JsonArray;
        if (arr == null)
            throw new ApiException(502, "Gemini soru listesini döndürmedi.") { Code = "GEMINI_BAD_SHAPE", Detail = node.ToJsonString() };
        return new JsonObject { ["sorular"] = arr.DeepClone() };
    }

    private static List<AiKeyRawQuestion> ReadQuestions(JsonNode json)
    {
        var res = new List<AiKeyRawQuestion>();
        foreach (var it in (json["sorular"] as JsonArray) ?? new JsonArray())
        {
            static string? Str(JsonNode? n) => (n as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
            static double? Dbl(JsonNode? n)
            {
                if (n is not JsonValue v) return null;
                if (v.TryGetValue<double>(out var d)) return d;
                if (v.TryGetValue<string>(out var s) && double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) return p;
                return null;
            }
            int? no = Dbl(it?["no"]) is { } nd ? (int)nd : null;
            var options = (it?["options"] as JsonArray)?.Select(Str).Where(x => x != null).Select(x => x!).ToList();
            bool unreadable = (it?["unreadable"] as JsonValue)?.TryGetValue<bool>(out var u) == true && u;
            res.Add(new AiKeyRawQuestion(no, Str(it?["text"]), options, Str(it?["correct"]), Dbl(it?["points"]), unreadable, Str(it?["reason"])));
        }
        return res;
    }
}
