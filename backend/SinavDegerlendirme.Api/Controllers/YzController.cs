using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [YZ] Yapay zekâ ile ilgili uçlar: durum, yönetim ayarları, YZ cevap anahtarı ayrıştırma, iyileştirme önerisi kararı, öğretim elemanı değerlendirmesi.
/// Yapay zekâ yalnızca öneri üretir; bu uçlar not alanlarını değiştirmez.
/// </summary>
[ApiController]
[Authorize]
[Route("api")]
public class YzController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AiSupport _support;
    private readonly GeminiService _gemini;
    private readonly GeminiOptions _opt;
    private readonly AiKeyStore _keys;
    private readonly AnswerKeyAiService _keyAi;
    private readonly ExamAnalysisService _analysis;
    private readonly AuditService _audit;
    private readonly TermGuard _terms;

    public YzController(AppDbContext db, CourseAccessService access, AiSupport support, GeminiService gemini, GeminiOptions opt,
        AnswerKeyAiService keyAi, ExamAnalysisService analysis, AuditService audit, TermGuard terms, AiKeyStore keys)
    {
        _keys = keys;
        _audit = audit;
        _terms = terms;
        _db = db;
        _access = access;
        _support = support;
        _gemini = gemini;
        _opt = opt;
        _keyAi = keyAi;
        _analysis = analysis;
    }

    private void EnsureAdmin()
    {
        var role = User.Role();
        if (role != UserRole.Dean)
            throw ApiException.Forbidden("Bu ayarlara yalnızca yöneticiler erişebilir.");
    }

    // ------------------------------------------------------------- Durum ve yönetim ayarları
    [HttpGet("ai/status")]
    public async Task<AiStatusDto> Status() => new(await _support.IsEnabledAsync(), await _gemini.IsConfiguredAsync());

    [HttpGet("admin/yz-settings")]
    public async Task<YzSettingsDto> GetSettings()
    {
        EnsureAdmin();
        var s = await _db.SystemSettings.FirstAsync();
        return new YzSettingsDto(s.OutcomeThreshold, s.AiEnabled, await _gemini.IsConfiguredAsync(), _opt.Model, _opt.FallbackModels);
    }

    // ------------------------------------------------------------- Gemini API anahtarları (yalnızca dekanlık)
    [HttpGet("admin/ai-keys")]
    public async Task<List<AiKeyDto>> ListKeys()
    {
        EnsureAdmin();
        var keys = await _keys.ListAsync();
        var active = keys.FirstOrDefault()?.Id;   // en son eklenen kullanılır
        return keys.Select(k => new AiKeyDto(k.Id, k.Label, k.Hint, k.CreatedAt, k.Id == active)).ToList();
    }

    [HttpPost("admin/ai-keys")]
    public async Task<AiKeyDto> AddKey(AddAiKeyRequest req)
    {
        EnsureAdmin();
        if (string.IsNullOrWhiteSpace(req.Key) || req.Key.Trim().Length < 20)
            throw ApiException.BadRequest("Geçerli bir Gemini API anahtarı girin.");
        var row = await _keys.AddAsync(req.Label ?? "", req.Key);
        await _audit.LogAsync("AiKeyAdded", "AiApiKey", row.Id.ToString(), null, new { row.Label, row.Hint }, null);
        return new AiKeyDto(row.Id, row.Label, row.Hint, row.CreatedAt, true);
    }

    [HttpDelete("admin/ai-keys/{id:int}")]
    public async Task<IActionResult> DeleteKey(int id)
    {
        EnsureAdmin();
        var key = (await _keys.ListAsync()).FirstOrDefault(k => k.Id == id) ?? throw ApiException.NotFound("Anahtar bulunamadı.");
        await _keys.DeleteAsync(id);
        await _audit.LogAsync("AiKeyDeleted", "AiApiKey", id.ToString(), new { key.Label, key.Hint }, null, null);
        return NoContent();
    }

    [HttpPut("admin/yz-settings")]
    public async Task<YzSettingsDto> SaveSettings(SaveYzSettingsRequest req)
    {
        EnsureAdmin();
        if (double.IsNaN(req.OutcomeThreshold) || req.OutcomeThreshold < 0 || req.OutcomeThreshold > 100)
            throw ApiException.BadRequest("Başarı eşiği 0 ile 100 arasında olmalıdır.");
        var s = await _db.SystemSettings.FirstAsync();
        s.OutcomeThreshold = req.OutcomeThreshold;
        s.AiEnabled = req.AiEnabled;
        await _audit.LogAsync("AiSettingsChanged", "SystemSettings", "1", null, new { req.OutcomeThreshold, req.AiEnabled }, null);
        await _db.SaveChangesAsync();
        return new YzSettingsDto(s.OutcomeThreshold, s.AiEnabled, await _gemini.IsConfiguredAsync(), _opt.Model, _opt.FallbackModels);
    }

    /// <summary>Son YZ istekleri (model ve sürüm kaydı).</summary>
    [HttpGet("admin/ai-log")]
    public async Task<List<AiLogDto>> Log([FromQuery] int take = 50)
    {
        EnsureAdmin();
        return await _db.AiRequestLogs.OrderByDescending(l => l.Id).Take(Math.Clamp(take, 1, 500))
            .Select(l => new AiLogDto(l.Id, l.At, l.UserId, l.Feature, l.Model, l.ModelVersion, l.PromptChars, l.ResponseChars, l.Success, l.ErrorCode))
            .ToListAsync();
    }

    // ------------------------------------------------------------- YZ cevap anahtarı
    /// <summary>
    /// Soru dosyasından (PDF/Word; kitapçık başına) cevap anahtarı önerisi üretir. Dosya gönderilmezse 1. adımda yüklenenler kullanılır.
    /// Anahtar öğretim elemanı onaylamadan kesinleşmez.
    /// </summary>
    [HttpPost("exams/{id:int}/answer-key/ai-parse")]
    [RequestSizeLimit(64_000_000)]
    public async Task<AiKeyParseResultDto> AiParse(int id, [FromForm] List<IFormFile>? files)
    {
        var exam = await _access.GetExamAsync(User, id, ExamService.IncludeAll);
        await _terms.EnsureWritableAsync(exam.CourseId);
        return await _keyAi.ParseAsync(exam, files);
    }

    // ------------------------------------------------------------- Öneri kararı ve öğretim elemanı değerlendirmesi
    [HttpPut("exams/{id:int}/suggestions/{suggestionId:int}")]
    public async Task<SuggestionDto> Decide(int id, int suggestionId, DecideSuggestionRequest req)
    {
        var exam = await _access.GetExamAsync(User, id);
        await _terms.EnsureWritableAsync(exam.CourseId);
        return await _analysis.DecideAsync(exam, suggestionId, req, User.UserId());
    }

    [HttpPut("exams/{id:int}/evaluation")]
    public async Task<IActionResult> SaveEvaluation(int id, SaveEvaluationRequest req)
    {
        var exam = await _access.GetExamAsync(User, id);
        await _terms.EnsureWritableAsync(exam.CourseId);
        await _analysis.SaveEvaluationAsync(exam, req.Text);
        return NoContent();
    }
}
