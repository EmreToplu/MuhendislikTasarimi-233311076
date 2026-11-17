using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [YZ] "Bologna'dan Dersleri Getir": karşılaştırma ve seçilenleri uygulama.
/// Yetki şimdilik Admin / Admin + Öğretim Üyesi ile sınırlı.
/// TODO-ROL: DepartmentHead (kendi bölümü) — bölüm başkanı yalnızca kendi bölümünün derslerini aktarabilecek.
/// </summary>
[ApiController]
[Authorize]
[Route("api/admin/bologna")]
public class BolognaController : ControllerBase
{
    private readonly BolognaService _bologna;
    public BolognaController(BolognaService bologna) => _bologna = bologna;

    private void EnsureAllowed()
    {
        var role = User.Role();
        if (role != UserRole.Admin && role != UserRole.AdminInstructor)
            throw ApiException.Forbidden("Bologna aktarımı yalnızca yöneticiler tarafından yapılabilir.");
    }

    [HttpGet("compare")]
    public async Task<BolognaCompareDto> Compare()
    {
        EnsureAllowed();
        return await _bologna.CompareAsync();
    }

    [HttpPost("apply")]
    public async Task<BolognaApplyResultDto> Apply(BolognaApplyRequest req)
    {
        EnsureAllowed();
        if (req.Keys == null || req.Keys.Count == 0) throw ApiException.BadRequest("Uygulanacak değişiklik seçilmedi.");
        return await _bologna.ApplyAsync(req.Keys);
    }
}
