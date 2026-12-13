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

        // Çoktan seçmeli (ve karmanın optik kısmı): kitapçıkta belirtilmiş doğru cevaplar ayrıştırılır (sorular ÇÖZDÜRÜLMEZ).
        // Açık uçluda yalnızca soru/puan okunur.
        if (exam.Method != ExamMethod.OpenEnded)
        {
            var key = await ExtractMarkedKeyAsync(exam, stored);
            // Önerilen anahtar onaylanana kadar kesinleşmez: 3. adıma geçiş engellenir
            exam.AnswerKeyAiSourced = true;
            exam.AnswerKeyApprovedAt = null;
            exam.AnswerKeyApprovedBy = null;
            await _db.SaveChangesAsync();
            _log.LogInformation("YZ cevap anahtarı (ayrıştırma): sınav {Exam}, {Files} dosya, {Models}", exam.Id, stored.Count, key.Model);
            return key;
        }

        var mc = exam.Method == ExamMethod.MultipleChoice;
        var schema = Schema();
        var names = exam.Results.Select(r => r.FullName).ToList();

        var requests = new AiRequestBudget();   // [YZ] tüm kitapçıklar tek iş: en fazla 5 istek
        var tasks = stored.Select(async f =>
        {
            try
            {
                var (prompt, attachments) = Build(f, exam);
                var ai = await _gemini.GenerateJsonAsync(prompt, schema, ExpectQuestions, feature: "anahtar_ayristirma",
                    studentNames: names, attachments: attachments, requests: requests);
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

    // ================================================================== Kitapçıkta belirtilmiş cevapları ayrıştırma

    /// <summary>Yapay zekânın bildirebileceği cevap kaynakları (şema enum'u).</summary>
    public static readonly string[] KeySources = { "anahtar_bolumu", "kalin", "alti_cizili", "vurgu", "renk", "isaret", "metin_satiri", "yok" };
    /// <summary>Başka kitapçıktan soru eşleştirmesiyle aktarılan cevabın kaynağı.</summary>
    public const string SourceMatched = "eslestirme";

    public const string NoAnswersMessage = "Anahtar çıkarılamadı: soru dosyasında doğru cevaplar belirtilmemiş (kalın, altı çizili, vurgulu, renkli şık ya da cevap anahtarı bölümü bulunamadı). Yapay zekâ soruları çözmez. Anahtarı optikten seçin ya da elle girin.";

    private sealed record KeyAnswer(string? Letter, string Source, bool Sure, string? Note, string? Warning = null);

    private static ApiException NoAnswers(string? detail = null) => new(422, NoAnswersMessage) { Code = "AI_KEY_NO_ANSWERS", Detail = detail };

    /// <summary>Optik (çoktan seçmeli) soru sayısı: karmada optik kısım, çoktan seçmelide sınavın soru sayısı.</summary>
    public static int McCount(Exam exam) =>
        exam.Method == ExamMethod.Mixed ? Math.Clamp(exam.McQuestionCount, 0, exam.QuestionCount) : exam.QuestionCount;

    /// <summary>
    /// [YZ] Çoktan seçmeli anahtar: soru kitapçığında doğru cevap zaten belirtilmişse (cevap anahtarı bölümü, "Cevap: C" satırı,
    /// kalın / altı çizili / vurgulu / renkli ya da işaretli şık) yapay zekâ bunu OKUR; soru çözmez, tahmin etmez.
    /// 1) Word: biçim etiketli metin çıkarılır; hiçbir iz yoksa yapay zekâya gidilmez (AI_KEY_NO_ANSWERS).
    /// 2) Her kitapçık dosyası ayrı istekte (eşzamanlı) ayrıştırılır; PDF ek olarak gönderilir (görüntü olarak incelenir).
    /// 3) Word'de bildirilen biçim metinde yoksa cevap "emin değil" işaretlenir.
    /// 4) Cevabı bulunamayan kitapçık, cevabı bulunan kitapçığa soru metni benzerliğiyle eşleştirilip doldurulur (şık sırası değişse de).
    /// Veritabanına yazmaz; sonuç öneridir.
    /// </summary>
    public async Task<AiKeyParseResultDto> ExtractMarkedKeyAsync(Exam exam, List<ExamQuestionFile> stored)
    {
        var mcCount = McCount(exam);
        int? expected = mcCount > 0 ? mcCount : null;
        var files = stored.OrderBy(f => f.Booklet).ToList();
        var names = exam.Results.Select(r => r.FullName).ToList();
        var requests = new AiRequestBudget();   // [YZ] bu iş (kitapçıklar + soru okuma + yeniden denemeler) en fazla 5 istek

        // 1) Word: biçim etiketli metin; doğru cevabı belirtebilecek hiçbir iz yoksa yapay zekâya sorulmaz
        var marked = new Dictionary<string, string>();
        var noHints = new HashSet<string>();
        foreach (var f in files.Where(f => !IsPdf(f)))
        {
            string text;
            try { text = DocxQuestionParser.ExtractMarkedText(f.Data); }
            catch (DocxParseException ex) { throw new ApiException(400, $"{f.FileName}: {ex.Message}") { Code = "DOCX_PARSE" }; }
            if (string.IsNullOrWhiteSpace(text))
                throw new ApiException(400, $"\"{f.FileName}\" dosyasında metin bulunamadı (sorular resim olarak eklenmiş olabilir; PDF olarak yüklemeyi deneyin).") { Code = "DOCX_EMPTY_TEXT" };
            if (!DocxQuestionParser.HasAnswerHints(text)) { noHints.Add(f.Booklet); continue; }
            marked[f.Booklet] = text.Length > MaxTextChars ? text[..MaxTextChars] : text;
        }
        if (noHints.Count == files.Count) throw NoAnswers();

        // 2) Ayrıştır: kitapçık başına bir istek, eşzamanlı
        var tasks = files.Where(f => !noHints.Contains(f.Booklet)).Select(async f =>
        {
            try
            {
                var text = marked.GetValueOrDefault(f.Booklet);
                var ai = await _gemini.GenerateJsonAsync(KeyPrompt(mcCount, exam.Method == ExamMethod.Mixed, text), KeySchema(),
                    n => ExpectKey(n, expected), feature: "anahtar_ayristirma", studentNames: names,
                    attachments: IsPdf(f) ? new[] { new GeminiAttachment("application/pdf", f.Data) } : null, requests: requests);
                return (File: f, Ai: ai, Error: (ApiException?)null);
            }
            catch (ApiException ex) { return (File: f, Ai: (GeminiResult?)null, Error: ex); }
        }).ToList();
        var results = await Task.WhenAll(tasks);

        var notes = new List<string>();
        var models = new List<string>();
        string? version = null;
        ApiException? firstError = null;
        var answers = new Dictionary<string, Dictionary<int, KeyAnswer>>();   // kitapçık → soru no → cevap
        var fileWarnings = files.ToDictionary(f => f.Booklet, _ => new List<string>());
        foreach (var b in noHints)
            fileWarnings[b].Add("Bu dosyada doğru cevap işareti (biçim, işaret ya da cevap anahtarı) bulunamadı.");
        foreach (var (file, ai, error) in results)
        {
            if (error != null)
            {
                firstError ??= error;
                fileWarnings[file.Booklet].Add($"Yapay zekâ bu dosyayı ayrıştıramadı: {error.Message}");
                continue;
            }
            models.Add(ai!.ModelName);
            version ??= ai.ModelVersion;
            notes.AddRange(ai.Notes.Select(n => $"{file.Booklet} kitapçığı: {n}"));
            var (map, method) = ReadKey(ai.Json, marked.GetValueOrDefault(file.Booklet), expected, exam.Method == ExamMethod.Mixed);
            if (!string.IsNullOrWhiteSpace(method) && map.Values.Any(a => a.Letter != null))
                notes.Add($"{file.Booklet} kitapçığında cevapların belirtilme biçimi: {method.Trim()}");
            answers[file.Booklet] = map;
        }
        int Found(string booklet) => answers.TryGetValue(booklet, out var m) ? m.Values.Count(a => a.Letter != null) : 0;
        if (files.All(f => Found(f.Booklet) == 0))
        {
            if (firstError != null && results.All(r => r.Error != null)) throw firstError;
            throw NoAnswers(notes.Count > 0 ? string.Join("\n", notes) : null);
        }

        // 3) Kitapçık tamamlama: cevabı bulunamayan kitapçık, en çok cevabı bulunan kitapçığa eşleştirilir
        var local = new Dictionary<string, List<ParsedQuestion>>();
        async Task<List<ParsedQuestion>> Questions(ExamQuestionFile f)
        {
            if (local.TryGetValue(f.Booklet, out var cached)) return cached;
            var (qs, _) = ReadLocally(f);
            if (IsPdf(f) && (qs.Count == 0 || (expected is { } e && qs.Count < Math.Max(1, e / 2))))
            {
                // PDF metni okunamadıysa sorular (yalnızca metin ve şıklar) yapay zekâyla okunur; cevap alanı kullanılmaz
                try { var ai = await ExtractQuestionsAsync(exam, f, requests); if (ai.Count > qs.Count) qs = ai; }
                catch (ApiException) { }
            }
            qs = qs.Select(CleanForMatch).ToList();
            if (expected is { } m) qs = qs.Where(q => q.No <= m).ToList();
            return local[f.Booklet] = qs;
        }
        var reference = files.OrderByDescending(f => Found(f.Booklet)).ThenBy(f => f.Booklet).First();
        foreach (var f in files.Where(f => f.Booklet != reference.Booklet && Found(f.Booklet) == 0))
        {
            var refQs = await Questions(reference);
            var qs = await Questions(f);
            if (refQs.Count == 0 || qs.Count == 0)
            {
                fileWarnings[f.Booklet].Add($"Sorular okunamadığı için {reference.Booklet} kitapçığıyla eşleştirilemedi; anahtarı elle girin.");
                continue;
            }
            var (matched, suggestions) = QuestionMatcher.Match(refQs, qs);
            var links = matched.ToDictionary(p => p.OtherNo, p => (p.RefNo, Sure: true));
            foreach (var sg in suggestions.Where(x => !links.ContainsKey(x.OtherNo) && !links.Values.Any(v => v.RefNo == x.RefNo)))
                links[sg.OtherNo] = (sg.RefNo, false);
            var refByNo = refQs.ToDictionary(q => q.No);
            var refAnswers = answers[reference.Booklet];
            var map = answers.TryGetValue(f.Booklet, out var old) ? old.Where(kv => kv.Value.Letter != null).ToDictionary(kv => kv.Key, kv => kv.Value) : new();
            foreach (var q in qs)
            {
                if (!links.TryGetValue(q.No, out var link) || !refAnswers.TryGetValue(link.RefNo, out var ra) || ra.Letter == null) continue;
                var letter = refByNo.TryGetValue(link.RefNo, out var refQ) ? MapLetter(ra.Letter, refQ, q) : ra.Letter;
                var warn = $"{reference.Booklet} kitapçığından eşleştirildi ({reference.Booklet}{link.RefNo})."
                    + (link.Sure ? "" : " Eşleşmesi kesin değil; kontrol edin.");
                map[q.No] = new KeyAnswer(letter, SourceMatched, link.Sure && ra.Sure, null, warn);
            }
            answers[f.Booklet] = map;
            fileWarnings[f.Booklet].Add($"Bu dosyada doğru cevap bulunamadı; cevaplar {reference.Booklet} kitapçığından soru eşleştirmesiyle aktarıldı. Kontrol edin.");
        }

        // 4) Sonuç: kitapçık başına önizleme satırları
        var result = new List<AiKeyBookletDto>();
        foreach (var f in files)
        {
            var map = answers.GetValueOrDefault(f.Booklet) ?? new();
            var qs = local.TryGetValue(f.Booklet, out var lq) ? lq : ReadLocally(f).Qs;
            var byNo = qs.GroupBy(q => q.No).ToDictionary(g => g.Key, g => g.First());
            var last = expected ?? (map.Count > 0 ? map.Keys.Max() : 0);
            var nos = Enumerable.Range(1, last).Union(map.Keys).OrderBy(n => n).ToList();
            var raws = new List<AiKeyRawQuestion>();
            var rowWarn = new Dictionary<int, string>();
            var sources = new Dictionary<int, string>();
            foreach (var no in nos)
            {
                var stem = byNo.TryGetValue(no, out var pq) ? Short(pq.Stem) : "";
                if (!map.TryGetValue(no, out var a) || a.Letter == null)
                {
                    raws.Add(new AiKeyRawQuestion(no, stem, null, null, null, false, "Cevabı belgede belirtilmemiş; elle girin."));
                    continue;
                }
                raws.Add(new AiKeyRawQuestion(no, stem, null, a.Letter, null, false, null));
                sources[no] = a.Source;
                var w = new List<string>();
                if (a.Warning != null) w.Add(a.Warning);
                if (!a.Sure && a.Source != SourceMatched) w.Add("Yapay zekâ bu cevaptan emin değil; kontrol edin.");
                if (!string.IsNullOrWhiteSpace(a.Note)) w.Add(a.Note.Trim());
                if (w.Count > 0) rowWarn[no] = string.Join(" ", w);
            }
            var (rows, warnings) = AiAnswerKey.Normalize(raws, expected);
            rows = rows.Select(q =>
            {
                var w = string.Join(" ", new[] { q.Warning, rowWarn.GetValueOrDefault(q.No) }.Where(x => !string.IsNullOrWhiteSpace(x)));
                return q with
                {
                    Options = byNo.TryGetValue(q.No, out var pq) ? pq.Options : q.Options,
                    Warning = w.Length == 0 ? null : w,
                    Source = q.Correct != null ? sources.GetValueOrDefault(q.No) : null,
                };
            }).ToList();
            var missing = rows.Where(q => q.Correct == null && (expected == null || q.No <= expected)).Select(q => q.No).ToList();
            if (missing.Count > 0 && missing.Count < rows.Count)
                warnings.Add($"{JoinNos(missing)}. {(missing.Count == 1 ? "sorunun" : "soruların")} cevabı belgede bulunamadı; elle girin.");
            var unsure = rows.Where(q => q.Correct != null && q.Warning != null).Select(q => q.No).ToList();
            if (unsure.Count > 0) warnings.Add($"Kontrol edilmesi gereken sorular: {string.Join(", ", unsure)}.");
            warnings.InsertRange(0, fileWarnings[f.Booklet]);
            result.Add(new AiKeyBookletDto(f.Booklet, f.FileName, rows, warnings));
        }
        notes.Insert(0, "Cevaplar soru dosyasında belirtilen işaretlerden okundu; yapay zekâ soru çözmedi. Kontrol edip onaylayın.");
        return new AiKeyParseResultDto(result, string.Join(", ", models.Distinct()), version, notes, exam.QuestionCount, true);
    }

    private static bool IsPdf(ExamQuestionFile f) => f.ContentType == "application/pdf";

    private static string Short(string s) { s = s.Trim(); return s.Length > 200 ? s[..200] + "…" : s; }

    /// <summary>"5, 12 ve 17"</summary>
    public static string JoinNos(IReadOnlyList<int> nos) =>
        nos.Count == 1 ? nos[0].ToString() : string.Join(", ", nos.Take(nos.Count - 1)) + " ve " + nos[^1];

    // Eşleştirmede şık metnini bozan cevap satırları ("Cevap: C", "Cevap Anahtarı …") atılır
    private static readonly Regex AnswerLine = new(@"\s*(?:(?:doğru\s+)?(?:cevap|yanıt)\s*[:=\-–]|cevap\s+anahtar).*$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static ParsedQuestion CleanForMatch(ParsedQuestion q) =>
        q with { Stem = AnswerLine.Replace(q.Stem, ""), Options = q.Options.Select(o => AnswerLine.Replace(o, "").Trim()).ToList() };

    /// <summary>Cevap anahtarı ayrıştırma istemi. Word'de biçim etiketli metin istemin içindedir; PDF ek olarak gider.</summary>
    public static string KeyPrompt(int mcCount, bool mixed, string? markedText)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sen bir sınav soru kitapçığından CEVAP ANAHTARINI okuyan asistansın. Görevin YALNIZCA belgede doğru cevabın nasıl belirtildiğini bulmak ve her sorunun belgede belirtilmiş cevabını aktarmaktır.");
        sb.AppendLine();
        sb.AppendLine("KESİN KURALLAR:");
        sb.AppendLine("- SORU ÇÖZME. Kendi bilginle, hesap yaparak, mantık yürüterek ya da tahminle cevap VERME. Belgede o soru için cevap belirtilmemişse cevap null, kaynak \"yok\".");
        sb.AppendLine("- Doğru cevap belgede şu yollardan biriyle belirtilmiş olabilir:");
        sb.AppendLine("  * Cevap anahtarı bölümü (kitapçığın sonunda, başında ya da başka bir yerinde): \"Cevap Anahtarı\", \"Cevaplar\", \"1-A 2-C 3-D\", \"1.B\", tablo ya da ızgara → kaynak \"anahtar_bolumu\".");
        sb.AppendLine("  * Sorunun altında ya da yanında \"Cevap: C\", \"Doğru cevap C\", \"Yanıt: C\" gibi satır → \"metin_satiri\".");
        sb.AppendLine("  * Şıklardan biri diğerlerinden farklı biçimlendirilmiş: kalın → \"kalin\", altı çizili → \"alti_cizili\", vurgulu / renkli zeminli (fosforlu kalem) → \"vurgu\", farklı renkte yazılmış → \"renk\".");
        sb.AppendLine("  * Şıklardan biri işaretlenmiş: ✓, ✔, ☑, X, (*), *, daire ya da kutu içine alınmış, çerçeveli → \"isaret\".");
        sb.AppendLine("- Biçim kuralı: bir sorunun şıklarından YALNIZCA BİRİ diğerlerinden farklı biçimlendirilmişse o işarettir. Soru numaraları, başlıklar, soru kökü ya da tüm şıklar aynı biçimdeyse (ör. hepsi kalın) bu işaret DEĞİLDİR. Soru kökünde vurgulanmış sözcükler (\"değildir\", \"yanlıştır\") işaret değildir.");
        sb.AppendLine("- Belgede genellikle tek bir yöntem kullanılır: önce yöntemi belirle (isaretleme_yontemi alanına kısaca yaz), sonra her soruya uygula. Belgede hiç yöntem yoksa isaretleme_yontemi \"yok\" ve tüm cevaplar null.");
        sb.AppendLine("- Cevap anahtarı bölümü ile şık işareti çelişirse anahtar bölümündekini yaz, emin=false ve notta belirt.");
        sb.AppendLine("- cevap: tek büyük harf (A–H). Şıklar harfsizse sırasına göre A, B, C … say. Bir soruda birden fazla şık işaretliyse ya da işaret okunaksızsa cevap null, emin=false, notta belirt.");
        sb.AppendLine("- emin: işaret açık ve tek anlamlıysa true; değilse false. not: yalnızca gerekirse, en fazla 12 kelime.");
        if (mcCount > 0)
            sb.AppendLine(mixed
                ? $"- Sınavın 1–{mcCount} numaralı soruları çoktan seçmelidir; yalnızca bu {mcCount} soru için birer öğe döndür (açık uçlu soruları döndürme). Cevabı bulunamayan için cevap null, kaynak \"yok\"."
                : $"- Sınavda {mcCount} soru var (1–{mcCount}); her biri için bir öğe döndür. Cevabı bulunamayan için cevap null, kaynak \"yok\".");
        sb.AppendLine("- no: sorunun belgedeki numarası. Yanıt yalnızca JSON olsun.");
        sb.AppendLine();
        if (markedText == null)
        {
            sb.AppendLine("Soru kitapçığı ekteki PDF'tir. Sayfaları görüntü olarak incele: kalın, altı çizili, renkli yazılmış, fosforlu kalemle boyanmış, daire içine alınmış ya da yanına işaret konmuş şıkları ve cevap anahtarı bölümlerini ara.");
            return sb.ToString();
        }
        sb.AppendLine("### BELGE METNİ (Word)");
        sb.AppendLine("Biçimler etiketlerle gösterilmiştir: [KALIN]…[/KALIN] kalın, [ALTI_ÇİZİLİ]…[/ALTI_ÇİZİLİ] altı çizili, [VURGU]…[/VURGU] fosforlu ya da renkli zemin, [RENK:#RRGGBB]…[/RENK] siyah dışı yazı rengi, [ÇERÇEVE]…[/ÇERÇEVE] çerçeve içinde. Etiketsiz metin düz siyah yazıdır.");
        sb.AppendLine("Tablolar [TABLO] … [/TABLO] arasında, her satır \"| hücre | hücre |\" biçimindedir. [GÖRSEL] bir resimdir (içi görünmez; resimde işaret olduğunu varsayma). [İŞARET] bir sembol karakteridir. Word'ün otomatik numaraları ve şık harfleri satır başına yazılmıştır.");
        sb.AppendLine();
        sb.AppendLine(markedText);
        return sb.ToString();
    }

    private static JsonObject KeySchema() => new()
    {
        ["type"] = "OBJECT",
        ["properties"] = new JsonObject
        {
            ["isaretleme_yontemi"] = new JsonObject { ["type"] = "STRING" },
            ["sorular"] = new JsonObject
            {
                ["type"] = "ARRAY",
                ["items"] = new JsonObject
                {
                    ["type"] = "OBJECT",
                    ["properties"] = new JsonObject
                    {
                        ["no"] = new JsonObject { ["type"] = "INTEGER" },
                        ["cevap"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                        ["kaynak"] = new JsonObject { ["type"] = "STRING", ["enum"] = new JsonArray(KeySources.Select(s => (JsonNode)s!).ToArray()) },
                        ["emin"] = new JsonObject { ["type"] = "BOOLEAN" },
                        ["not"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                    },
                    ["required"] = new JsonArray("no", "cevap", "kaynak", "emin"),
                    ["propertyOrdering"] = new JsonArray("no", "cevap", "kaynak", "emin", "not"),
                },
            },
        },
        ["required"] = new JsonArray("isaretleme_yontemi", "sorular"),
        ["propertyOrdering"] = new JsonArray("isaretleme_yontemi", "sorular"),
    };

    /// <summary>Yanıt biçimi ve kapsamı: beklenen soruların yarısından azı geldiyse sıradaki model denenir.</summary>
    private static JsonNode ExpectKey(JsonNode node, int? expected)
    {
        var arr = node is JsonArray a ? a : node["sorular"] as JsonArray;
        if (arr == null)
            throw new ApiException(502, "Gemini soru listesini döndürmedi.") { Code = "GEMINI_BAD_SHAPE", Detail = node.ToJsonString() };
        if (expected is { } e)
        {
            var got = arr.Select(x => (x?["no"] as JsonValue)?.TryGetValue<int>(out var n) == true ? n : 0).Where(n => n >= 1 && n <= e).Distinct().Count();
            if (got * 2 < e)
                throw new ApiException(502, $"Gemini {e} sorudan yalnızca {got} tanesini döndürdü.") { Code = "GEMINI_INCOMPLETE" };
        }
        return new JsonObject
        {
            ["isaretleme_yontemi"] = node is JsonObject o && o["isaretleme_yontemi"] is JsonValue m ? m.DeepClone() : null,
            ["sorular"] = arr.DeepClone(),
        };
    }

    /// <summary>
    /// Yanıtı okur. kaynak "yok" ya da cevabı boş olanlar boş kalır. Word'de bildirilen biçim/işaret metinde hiç yoksa
    /// cevap "emin değil" olarak işaretlenir (uydurulmuş olabilir).
    /// </summary>
    private static (Dictionary<int, KeyAnswer> Map, string? Method) ReadKey(JsonNode json, string? markedText, int? expected, bool mixed)
    {
        static string? Str(JsonNode? n) => (n as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
        var map = new Dictionary<int, KeyAnswer>();
        foreach (var it in (json["sorular"] as JsonArray) ?? new JsonArray())
        {
            int no;
            if ((it?["no"] as JsonValue) is not { } nv) continue;
            if (nv.TryGetValue<int>(out var ni)) no = ni;
            else if (nv.TryGetValue<double>(out var nd)) no = (int)nd;
            else if (int.TryParse(Str(nv), out var ns)) no = ns;
            else continue;
            if (no < 1 || map.ContainsKey(no) || (mixed && expected is { } m && no > m)) continue;
            var source = (Str(it?["kaynak"]) ?? "yok").Trim().ToLowerInvariant();
            var letter = Str(it?["cevap"])?.Trim().ToUpperInvariant();
            var sure = (it?["emin"] as JsonValue)?.TryGetValue<bool>(out var e) != true || e;
            var note = Str(it?["not"]);
            if (source == "yok" || string.IsNullOrWhiteSpace(letter) || letter is "NULL" or "-")
            {
                map[no] = new KeyAnswer(null, "yok", false, note);
                continue;
            }
            string? warn = null;
            if (markedText != null && !Evidence(source, markedText))
            {
                sure = false;
                warn = $"Bildirilen işaret ({SourceLabel(source)}) belgede bulunamadı; kontrol edin.";
            }
            map[no] = new KeyAnswer(letter, KeySources.Contains(source) ? source : "isaret", sure, note, warn);
        }
        return (map, Str(json["isaretleme_yontemi"]));
    }

    private static readonly Regex AnswerWords = new(@"CEVAP|YANIT|ANAHTAR", RegexOptions.CultureInvariant);

    /// <summary>Bildirilen kaynağın Word metninde kaba izi var mı?</summary>
    private static bool Evidence(string source, string marked) => source switch
    {
        "kalin" => marked.Contains($"[{DocxQuestionParser.TagBold}]"),
        "alti_cizili" => marked.Contains($"[{DocxQuestionParser.TagUnderline}]"),
        "vurgu" => marked.Contains($"[{DocxQuestionParser.TagHighlight}]"),
        "renk" => marked.Contains($"[{DocxQuestionParser.TagColor}:"),
        "isaret" => DocxQuestionParser.MarkChars.IsMatch(marked) || marked.Contains($"[{DocxQuestionParser.TagBorder}]")
                    || Regex.IsMatch(marked, @"(?<![\w\[/])[xX*](?![\w\]])"),
        "anahtar_bolumu" or "metin_satiri" => AnswerWords.IsMatch(DocxQuestionParser.Fold(marked)) || DocxQuestionParser.KeyGridItem.Matches(marked).Count >= 3,
        _ => false,
    };

    public static string SourceLabel(string source) => source switch
    {
        "anahtar_bolumu" => "cevap anahtarı bölümü",
        "kalin" => "kalın",
        "alti_cizili" => "altı çizili",
        "vurgu" => "vurgulu",
        "renk" => "renkli",
        "isaret" => "işaret",
        "metin_satiri" => "cevap satırı",
        SourceMatched => "kitapçık eşleştirmesi",
        _ => source,
    };

    /// <summary>
    /// [YZ] PDF kitapçığın soruları: önce yapay zekâsız (PdfPig metni). Sınavın bütün soruları (1..<paramref name="expected"/>)
    /// bulunduysa yapay zekâya gidilmez. Eksikse (taranmış PDF, bozuk metin) sorular yapay zekâyla okunur; yapay zekâ başarısız olur
    /// ya da daha az soru dönerse yerelde okunanlar kullanılır. ByAi: sonuç yapay zekâdan mı geldi.
    /// </summary>
    public async Task<(List<ParsedQuestion> Qs, bool ByAi)> ReadPdfQuestionsAsync(Exam exam, ExamQuestionFile f, int expected, AiRequestBudget? requests = null)
    {
        var (local, _) = ReadLocally(f);
        var nums = local.Select(q => q.No).ToHashSet();
        if (expected > 0 && Enumerable.Range(1, expected).All(nums.Contains))
            return (local.Where(q => q.No <= expected).ToList(), false);
        _log.LogInformation("PDF yerelde eksik okundu ({Found}/{Expected} soru): {File}; yapay zekâyla okunuyor", nums.Count, expected, f.FileName);
        try
        {
            var ai = await ExtractQuestionsAsync(exam, f, requests);
            if (ai.Count >= local.Count) return (ai, true);
        }
        catch (ApiException) when (local.Count > 0) { /* yerelde okunanlarla devam */ }
        return (local, false);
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
    /// şıklar okunamadıysa ya da bulunamazsa aynı harf kullanılır.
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


    /// <summary>1. adımda yüklenen (bellekteki) soru dosyaları.</summary>
    public List<ExamQuestionFile> StoredFiles(int examId) => _files.Get(examId);

    /// <summary>
    /// [YZ] PDF soru dosyasındaki soruları (no, kısa metin, şıklar) yapay zekâyla okur; 5. adımdaki kitapçık eşleştirmesi için.
    /// Cevap alanı kullanılmaz. Sonuç veritabanına yazılmaz.
    /// </summary>
    public async Task<List<ParsedQuestion>> ExtractQuestionsAsync(Exam exam, ExamQuestionFile f, AiRequestBudget? requests = null)
    {
        // [YZ] Bu dosya daha önce okunduysa yapay zekâya yeniden gidilmez (istek hakkı da harcanmaz)
        if (_files.CachedQuestions(exam.Id, f) is { } cached) return cached;
        var (prompt, attachments) = Build(f, exam);
        var ai = await _gemini.GenerateJsonAsync(prompt, Schema(), ExpectQuestions, feature: "soru_okuma",
            studentNames: exam.Results.Select(r => r.FullName).ToList(), attachments: attachments, requests: requests);
        var list = ReadQuestions(ai.Json)
            .Where(q => q.No is > 0)
            .GroupBy(q => q.No!.Value).Select(g => g.First())
            .OrderBy(q => q.No)
            .Select(q => new ParsedQuestion(q.No!.Value, q.Text ?? "", q.Options ?? new List<string>()))
            .ToList();
        if (list.Count > 0) _files.PutQuestions(exam.Id, f, list);
        return list;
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
