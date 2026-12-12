using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>Sınav girişi sihirbazı (5 adım). Her uçta ders erişim kontrolü yapılır.</summary>
[ApiController]
[Authorize]
[Route("api/exams/{id:int}")]
public class ExamsController : ControllerBase
{
    private readonly CourseAccessService _access;
    private readonly ExamService _exams;
    private readonly AutoMatchService _auto;
    private readonly TermGuard _terms;   // [ROLLER]
    private readonly AnswerKeyAiService _keyAi; // [YZ]

    public ExamsController(CourseAccessService access, ExamService exams, AutoMatchService auto, TermGuard terms, AnswerKeyAiService keyAi)
    {
        _access = access;
        _exams = exams;
        _auto = auto;
        _terms = terms;
        _keyAi = keyAi;
    }

    private Task<Exam> LoadAsync(int id) => _access.GetExamAsync(User, id, ExamService.IncludeAll);

    // [ROLLER] Yazma uçları: kapalı/arşivli dönemde 409 TERM_CLOSED
    private async Task<Exam> LoadWritableAsync(int id)
    {
        var exam = await LoadAsync(id);
        await _terms.EnsureWritableAsync(exam.CourseId);
        return exam;
    }

    [HttpGet]
    public async Task<ExamDto> Get(int id) => ExamService.ToDto(await _access.GetExamAsync(User, id));

    /// <summary>
    /// Yarım kalan sınav girişini sıfırlar (siler); ders sayfasında aynı sınav için yeni giriş açılabilir
    /// (ör. yöntem yanlış seçildiyse). Tamamlanmış sınav silinmez — rapor ve dönem notları bozulmasın.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Reset(int id)
    {
        var exam = await _access.GetExamAsync(User, id);
        await _terms.EnsureWritableAsync(exam.CourseId);   // [ROLLER]
        if (exam.CompletedStep >= 5)
            throw new ApiException(409, "Tamamlanmış sınav sıfırlanamaz; yalnızca düzenlenebilir.") { Code = "EXAM_COMPLETED" };
        await _exams.DeleteAsync(exam);
        _keyAi.ClearFiles(id);
        return NoContent();
    }

    // 1) Dosya yükleme
    [HttpPost("upload")]
    [RequestSizeLimit(20_000_000)]
    public async Task<UploadResultDto> Upload(int id, IFormFile? optical, IFormFile? classList, [FromForm] List<IFormFile>? questionFiles)
    {
        var exam = await _access.GetExamAsync(User, id);
        await _terms.EnsureWritableAsync(exam.CourseId);   // [ROLLER]
        var result = await _exams.UploadAsync(exam, optical, classList);
        // [YZ] İsteğe bağlı soru dosyaları (PDF/Word, kitapçık başına): dosyalar yeniden yüklenince öncekiler değişir
        await _keyAi.StoreFilesAsync(exam, questionFiles ?? new List<IFormFile>(), replaceAll: true);
        return result;
    }

    // 2) Cevap anahtarı
    [HttpGet("answer-key")]
    public async Task<AnswerKeyDto> GetAnswerKey(int id)
        => _exams.GetAnswerKey(await LoadAsync(id)) with { QuestionFiles = await _keyAi.ListFilesAsync(id) }; // [YZ]

    /// <summary>Optik dosyanın satırları (satır sırasıyla); cevap anahtarı satırını elle seçmek için.</summary>
    [HttpGet("optical-lines")]
    public async Task<List<OpticalLineDto>> OpticalLines(int id)
    {
        var exam = await LoadAsync(id);
        return exam.OpticalRecords.OrderBy(r => r.LineNo)
            .Select(r => new OpticalLineDto(r.LineNo, r.StudentNoRaw, r.NameRaw, r.ExamTypeCode, r.Booklet, r.Answers, r.IsAnswerKey)).ToList();
    }

    [HttpPut("answer-key")]
    public async Task<IActionResult> SaveAnswerKey(int id, SaveAnswerKeyRequest req)
    {
        await _exams.SaveAnswerKeyAsync(await LoadWritableAsync(id), req, User.UserId());
        return NoContent();
    }

    // 3) Veri eşleştirme
    [HttpGet("matching")]
    public async Task<MatchingDto> GetMatching(int id) => _exams.GetMatching(await LoadAsync(id));

    [HttpPut("matching")]
    public async Task<IActionResult> SaveMatching(int id, SaveMatchingRequest req)
    {
        await _exams.SaveMatchingAsync(await LoadWritableAsync(id), req);
        return NoContent();
    }

    // 4) Not düzenleme
    [HttpGet("grades")]
    public async Task<GradesDto> GetGrades(int id) => _exams.GetGrades(await LoadAsync(id));

    [HttpPut("grades")]
    public async Task<IActionResult> SaveGrades(int id, SaveGradesRequest req)
    {
        var exam = await LoadWritableAsync(id);
        await _exams.SaveGradesAsync(exam, req, User); // [SINAV] geçmiş + gerekçe
        return NoContent();
    }

    // Proje notları (birden fazla olabilir)
    [HttpPost("projects")]
    public async Task<ProjectImportResultDto> AddProject(int id, IFormFile? file, [FromForm] string? name,
        [FromForm] ProjectMode mode, [FromForm] double weight, [FromForm] string? reason = null, [FromForm] ExamType? kind = null)
    {
        var exam = await LoadWritableAsync(id);   // [YETKI] yetki ve dönem denetimi dosya işlenmeden önce
        if (file == null || file.Length == 0) throw ApiException.BadRequest("Proje notu Excel dosyası seçilmelidir.");
        return await _exams.AddProjectAsync(exam, file, name, mode, weight, reason, User, kind ?? ExamType.Proje); // [SINAV]
    }

    [HttpPut("projects/{projectId:int}")]
    public async Task<ExamProjectDto> UpdateProject(int id, int projectId, SaveProjectRequest req)
        => await _exams.UpdateProjectAsync(await LoadWritableAsync(id), projectId, req, User); // [SINAV]

    [HttpDelete("projects/{projectId:int}")]
    public async Task<IActionResult> DeleteProject(int id, int projectId, [FromQuery] string? reason = null)
    {
        await _exams.DeleteProjectAsync(await LoadWritableAsync(id), projectId, reason, User); // [SINAV]
        return NoContent();
    }

    // 5) Öğrenme çıktıları
    [HttpGet("outcomes")]
    public async Task<OutcomesDto> GetOutcomes(int id) => await _exams.GetOutcomesAsync(await LoadAsync(id));

    [HttpPut("outcomes")]
    public async Task<IActionResult> SaveOutcomes(int id, SaveOutcomesRequest req)
    {
        var exam = await LoadWritableAsync(id);
        await _exams.SaveOutcomesAsync(exam, req, User.UserId());
        _keyAi.ClearFiles(exam.Id);   // sınav tamamlandı: soru dosyaları bellekten de silinir
        return NoContent();
    }

    // 5b) Sınav ile otomatik eşleştir (Word kitapçıkları + Gemini)
    [HttpPost("auto-match/parse")]
    [RequestSizeLimit(64_000_000)]
    public async Task<AutoParseResultDto> AutoParse(int id, [FromForm] List<IFormFile>? files)
    {
        var exam = await LoadAsync(id);
        // Okunan soru metinleri yalnızca bu yanıtta döner; veritabanına yazılmaz.
        // Dosya gönderilmezse 1. adımda yüklenen (bellekteki) soru dosyaları kullanılır.
        return files is { Count: > 0 } ? await _auto.ParseAsync(exam, files) : await _auto.ParseStoredAsync(exam);
    }

    /// <summary>1. adımda yüklenen soru dosyaları (yalnızca ad ve kitapçık; içerik bellekte).</summary>
    [HttpGet("question-files")]
    public async Task<List<QuestionFileDto>> QuestionFiles(int id)
    {
        await LoadAsync(id);
        return await _keyAi.ListFilesAsync(id);
    }

    [HttpPost("auto-match/ai-pairs")]
    public async Task<AutoAiPairResultDto> AutoAiPairs(int id, AutoAiPairRequest req) =>
        await _auto.AiPairAsync(await LoadAsync(id), req);

    [HttpPost("auto-match/outcomes")]
    public async Task<AutoOutcomeResultDto> AutoOutcomes(int id, AutoOutcomeRequest req) =>
        await _auto.OutcomesAsync(await LoadAsync(id), req);
}
