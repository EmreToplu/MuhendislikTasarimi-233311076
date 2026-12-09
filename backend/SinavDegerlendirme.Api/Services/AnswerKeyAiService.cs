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
