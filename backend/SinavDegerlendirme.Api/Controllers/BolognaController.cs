using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [YZ] "Bologna'dan Dersleri Getir": karşılaştırma ve seçilenleri uygulama.
/// Dekanlık (Admin / Admin + Öğretim Üyesi) tüm dersleri; Bölüm Başkanı yalnızca kendi bölümündeki derslerin kodlarını aktarır.
/// </summary>
[ApiController]
[Authorize]
[Route("api/admin/bologna")]
public class BolognaController : ControllerBase
{
    private readonly BolognaService _bologna;
    private readonly AppDbContext _db;
    public BolognaController(BolognaService bologna, AppDbContext db) { _bologna = bologna; _db = db; }

    /// <summary>null: tüm ders kodları (dekanlık). Bölüm başkanı için kendi bölümündeki derslerin kodları.</summary>
    private async Task<HashSet<string>?> AllowedCodesAsync()
    {
        var me = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == User.UserId()) ?? throw ApiException.Forbidden("Oturum geçersiz.");
        if (me.Role is UserRole.Admin or UserRole.AdminInstructor) return null;
        if (me.Role != UserRole.DepartmentHead || me.DepartmentId == null)
            throw ApiException.Forbidden("Bologna aktarımını yalnızca dekanlık ve bölüm başkanları yapabilir.");
        var codes = await _db.Courses.Where(c => c.DepartmentId == me.DepartmentId).Select(c => c.Code.ToUpper()).Distinct().ToListAsync();
        return codes.ToHashSet();
    }

    [HttpGet("compare")]
    public async Task<BolognaCompareDto> Compare()
    {
        return await _bologna.CompareAsync(await AllowedCodesAsync());
    }

    [HttpPost("apply")]
    public async Task<BolognaApplyResultDto> Apply(BolognaApplyRequest req)
    {
        var allowed = await AllowedCodesAsync();
        if (req.Keys == null || req.Keys.Count == 0) throw ApiException.BadRequest("Uygulanacak değişiklik seçilmedi.");
        return await _bologna.ApplyAsync(req.Keys, allowed);
    }
}
