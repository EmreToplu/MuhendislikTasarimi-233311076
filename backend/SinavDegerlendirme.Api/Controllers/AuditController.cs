using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>[ROLLER] İşlem kayıtları. Dekanlık hepsini, bölüm başkanı yalnızca kendi bölümüyle ilgili kayıtları görür.</summary>
[ApiController]
[Authorize]
[Route("api/admin/audit")]
public class AuditController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditPresenter _presenter;

    public AuditController(AppDbContext db, CourseAccessService access, AuditPresenter presenter)
    {
        _db = db;
        _access = access;
        _presenter = presenter;
    }

    /// <summary>from/to: tarih (dahil), user: ad içinde arama, action/entity: tam eşleşme. Yeniden eskiye sıralı.</summary>
    [HttpGet]
    public async Task<PagedDto<AuditLogDto>> List([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? user,
        [FromQuery] string? action, [FromQuery] string? entity, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var s = await _access.GetSubjectAsync(User);
        if (s == null || !AccessRules.IsDean(s.Value.Role))
            throw ApiException.Forbidden("İşlem kayıtlarını yalnızca dekanlık yönetimi görebilir.");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 100);

        IQueryable<AuditLog> q = _db.AuditLogs.AsNoTracking();
        if (s.Value.Role == UserRole.DepartmentHead)
        {
            var dept = s.Value.DepartmentId;
            q = q.Where(a => dept != null && a.DepartmentId == dept);
        }
        if (from != null) q = q.Where(a => a.At >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
        if (to != null) q = q.Where(a => a.At < DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc));
        if (!string.IsNullOrWhiteSpace(user))
        {
            var u = user.Trim().ToLower();
            q = q.Where(a => a.UserName.ToLower().Contains(u));
        }
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(entity)) q = q.Where(a => a.Entity == entity);

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var items = await _presenter.PresentAsync(rows); // numaralar yerine adlar, JSON yerine Türkçe satırlar
        return new PagedDto<AuditLogDto>(items, total, page, pageSize);
    }
}
