using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Controllers;

/// <summary>
/// [KAYIT] İşlem kayıtları. Görme kapsamı (<see cref="AuditScope"/>): Dekanlık fakültedeki hepsini, Bölüm Başkanı kendi bölümünün
/// kullanıcı ve derslerini, Öğretim Elemanı kendisi + sorumlu olduğu derslerdeki asistanları, Asistan yalnızca kendisini görür.
/// Süzgeçler her zaman kapsamın içine uygulanır. Eski adres api/admin/audit aynı işi yapar.
/// </summary>
[ApiController]
[Authorize]
[Route("api/audit")]
[Route("api/admin/audit")]
public class AuditController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CourseAccessService _access;
    private readonly AuditPresenter _presenter;
    private readonly AuditService _audit;

    public AuditController(AppDbContext db, CourseAccessService access, AuditPresenter presenter, AuditService audit)
    {
        _db = db;
        _access = access;
        _presenter = presenter;
        _audit = audit;
    }

    private async Task<(Subject S, AuditScopeFacts Facts)> LoadScopeAsync()
    {
        var s = await _access.GetSubjectAsync(User) ?? throw ApiException.Forbidden("Oturum geçersiz ya da hesap pasif.");
        var facts = new AuditScopeFacts(s.Role, s.UserId, s.DepartmentId);
        switch (s.Role)
        {
            case UserRole.Dean:
                if (s.FacultyId != null)
                    facts = facts with
                    {
                        FacultyId = s.FacultyId,
                        FacultyDepartmentIds = await _db.Departments.AsNoTracking().Where(d => d.FacultyId == s.FacultyId).Select(d => d.Id).ToListAsync(),
                    };
                break;
            case UserRole.DepartmentHead:
                if (s.DepartmentId != null)
                    facts = facts with
                    {
                        DepartmentUserIds = await _db.Users.AsNoTracking().Where(u => u.DepartmentId == s.DepartmentId).Select(u => u.Id).ToListAsync(),
                        DepartmentCourseIds = await _db.Courses.AsNoTracking().Where(c => c.DepartmentId == s.DepartmentId).Select(c => c.Id).ToListAsync(),
                    };
                break;
            case UserRole.Assistant:
                throw ApiException.Forbidden("Asistanlar işlem kayıtlarını görüntüleyemez.");
            default:
            {
                var mine = await _db.CourseInstructors.AsNoTracking()
                    .Where(ci => ci.UserId == s.UserId && ci.Role == CourseRole.Responsible).Select(ci => ci.CourseId).ToListAsync();
                var pairs = await _db.CourseInstructors.AsNoTracking()
                    .Where(ci => mine.Contains(ci.CourseId) && ci.Role == CourseRole.Assistant).Select(ci => new { ci.CourseId, ci.UserId }).ToListAsync();
                facts = facts with
                {
                    AssistantsByCourse = pairs.GroupBy(p => p.CourseId)
                        .ToDictionary(g => g.Key, g => (IReadOnlyCollection<int>)g.Select(p => p.UserId).ToList()),
                };
                break;
            }
        }
        return (s, facts);
    }

    private IQueryable<AuditLog> Scoped(AuditScopeFacts facts) => _db.AuditLogs.AsNoTracking().Where(AuditScope.Build(facts));

    private static IQueryable<AuditLog> Apply(IQueryable<AuditLog> q, Subject s, DateTime? from, DateTime? to, string? user, string? action,
        string? entity, int? courseId, int? departmentId)
    {
        if (from != null) q = q.Where(a => a.At >= DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc));
        if (to != null) q = q.Where(a => a.At < DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc));
        if (!string.IsNullOrWhiteSpace(user))
        {
            var u = user.Trim().ToLower();
            q = q.Where(a => a.UserName.ToLower().Contains(u));
        }
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(entity)) q = q.Where(a => a.Entity == entity);
        if (courseId != null) q = q.Where(a => a.CourseId == courseId);
        if (departmentId != null && AuditScope.CanFilterByDepartment(s.Role)) q = q.Where(a => a.DepartmentId == departmentId);
        return q;
    }

    /// <summary>from/to: tarih (dahil), user: ad içinde arama, action/entity/courseId: tam eşleşme, departmentId yalnızca dekanlıkta. Yeniden eskiye sıralı.</summary>
    [HttpGet]
    public async Task<PagedDto<AuditLogDto>> List([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? user,
        [FromQuery] string? action, [FromQuery] string? entity, [FromQuery] int? courseId, [FromQuery] int? departmentId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var (s, facts) = await LoadScopeAsync();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 100);
        var q = Apply(Scoped(facts), s, from, to, user, action, entity, courseId, departmentId);
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var items = await _presenter.PresentAsync(rows); // numaralar yerine adlar, JSON yerine Türkçe satırlar
        return new PagedDto<AuditLogDto>(items, total, page, pageSize);
    }

    /// <summary>Açılır listeler: kullanıcının kapsamında görebileceği işlem türleri, dersler ve (dekanlıkta) bölümler.</summary>
    [HttpGet("filters")]
    public async Task<AuditFiltersDto> Filters()
    {
        var (s, facts) = await LoadScopeAsync();
        var scoped = Scoped(facts);
        var actions = (await scoped.Select(a => a.Action).Distinct().ToListAsync())
            .Select(a => new AuditOptionDto(a, AuditPresenter.ActionLabel(a))).OrderBy(a => a.Label, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true)).ToList();
        var courseIds = await scoped.Where(a => a.CourseId != null).Select(a => a.CourseId!.Value).Distinct().ToListAsync();
        var courses = (await _db.Courses.AsNoTracking().Where(c => courseIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Code, c.Name, c.AcademicYear, c.Semester }).ToListAsync())
            .OrderBy(c => c.Code).ThenBy(c => c.AcademicYear)
            .Select(c => new AuditCourseOptionDto(c.Id, $"{c.Code} {c.Name}, {c.AcademicYear} {TermGuard.Label(c.Semester)}")).ToList();
        var departments = new List<AuditCourseOptionDto>();
        if (AuditScope.CanFilterByDepartment(s.Role))
            departments = await _db.Departments.AsNoTracking()
                .Where(d => facts.FacultyDepartmentIds == null || facts.FacultyDepartmentIds.Contains(d.Id))
                .OrderBy(d => d.Name).Select(d => new AuditCourseOptionDto(d.Id, d.Name)).ToListAsync();
        return new AuditFiltersDto(actions, courses, departments);
    }

    /// <summary>CSV (UTF-8 BOM, ";" ayraç) ya da Excel; aynı süzgeçler, en çok 50.000 satır. İndirme de kayda yazılır.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] string format = "csv", [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null,
        [FromQuery] string? user = null, [FromQuery] string? action = null, [FromQuery] string? entity = null,
        [FromQuery] int? courseId = null, [FromQuery] int? departmentId = null)
    {
        format = (format ?? "csv").ToLowerInvariant();
        if (format is not ("csv" or "xlsx")) throw ApiException.BadRequest("Biçim csv ya da xlsx olmalıdır.");
        var (s, facts) = await LoadScopeAsync();
        var q = Apply(Scoped(facts), s, from, to, user, action, entity, courseId, departmentId);
        var logs = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(AuditExportFormat.MaxRows).ToListAsync();

        var items = new List<AuditLogDto>();
        foreach (var chunk in logs.Chunk(2000)) items.AddRange(await _presenter.PresentAsync(chunk.ToList()));
        var table = items.Select(i => new[]
        {
            AuditExportFormat.DateText(i.At), i.UserName, AuditPresenter.ActionLabel(i.Action), AuditPresenter.EntityLabel(i.Entity),
            i.EntityName ?? "", i.CourseName ?? "",
            AuditExportFormat.DetailText((i.Details ?? new()).Select(d => (d.Label, d.Old, d.New))),
            i.Reason ?? "", i.Ip ?? "",
        }).ToList();

        var info = new Dictionary<string, object?> { ["Format"] = format, ["Rows"] = table.Count };
        if (from != null) info["FromDate"] = from.Value.ToString("dd.MM.yyyy");
        if (to != null) info["ToDate"] = to.Value.ToString("dd.MM.yyyy");
        if (!string.IsNullOrWhiteSpace(user)) info["UserFilter"] = user.Trim();
        if (!string.IsNullOrWhiteSpace(action)) info["ActionFilter"] = AuditPresenter.ActionLabel(action);
        if (courseId != null) info["CourseId"] = courseId;
        if (departmentId != null && AuditScope.CanFilterByDepartment(s.Role)) info["DepartmentId"] = departmentId;
        await _audit.LogAsync(AuditActions.AuditExported, "AuditLog", null, null, info, null);

        var name = AuditExportFormat.FileName(format, DateTime.UtcNow);
        if (format == "csv") return File(AuditExportFormat.Csv(table), "text/csv; charset=utf-8", name);

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("İşlem kayıtları");
        for (int c = 0; c < AuditExportFormat.Headers.Length; c++) ws.Cell(1, c + 1).Value = AuditExportFormat.Headers[c];
        ws.Row(1).Style.Font.Bold = true;
        for (int r = 0; r < table.Count; r++)
            for (int c = 0; c < table[r].Length; c++) ws.Cell(r + 2, c + 1).SetValue(table[r][c]);
        ws.Columns().AdjustToContents(1, Math.Min(table.Count + 1, 200));
        ws.Column(7).Width = 60;
        ws.Column(7).Style.Alignment.WrapText = true;
        ws.Column(7).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }
}
