using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [ROLLER] Bölümün Bologna "Dersler" sayfasını çeker, ders kataloğunu (kod, ad, dönem, AKTS, tür, koordinatör) bölüm kaydına yazar.
/// Dekan bölümü oluştururken ya da adresini değiştirirken, bölüm başkanı "Bologna'dan dersleri getir" dediğinde çalışır. Mevcut dersler (Courses) değiştirilmez.
/// </summary>
public class BolognaCatalogService
{
    private readonly HttpClient _http;
    private readonly AppDbContext _db;

    public BolognaCatalogService(HttpClient http, AppDbContext db)
    {
        _http = http;
        _db = db;
        _http.Timeout = TimeSpan.FromSeconds(40);
        if (!_http.DefaultRequestHeaders.Contains("User-Agent"))
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (SinavDegerlendirme; Bologna katalog)");
    }

    /// <summary>Sayfayı indirir ve ayrıştırır. Hata varsa kullanıcıya gösterilecek Türkçe mesajla <see cref="ApiException"/> fırlatır.</summary>
    public async Task<List<CatalogCourseRow>> FetchAsync(string url, CancellationToken ct = default)
    {
        var err = BolognaCatalogParser.ValidateUrl(url, out var uri);
        if (err != null || uri == null) throw ApiException.BadRequest(err ?? "Adres geçersiz.");

        string html;
        try
        {
            using var resp = await _http.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode)
                throw ApiException.BadRequest($"Bologna sayfası alınamadı (HTTP {(int)resp.StatusCode}). Adresi kontrol edin.");
            html = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (ApiException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw ApiException.BadRequest("Bologna sayfasına ulaşılamadı. Adresi ve sunucunun internet bağlantısını kontrol edin.");
        }

        var rows = BolognaCatalogParser.Parse(html);
        if (rows.Count == 0)
            throw ApiException.BadRequest("Sayfada ders tablosu bulunamadı. \"Dersler\" sayfasının adresini kontrol edin.");
        return rows;
    }

    /// <summary>
    /// Bölümün kataloğunu yeniler ve adresi bölüme kaydeder. Bölüm kaydı önceden kaydedilmiş olmalıdır (Id gerekir).
    /// Eski satırlar hemen silinir (benzersiz indeks çakışmasın diye); yeni satırların kaydı çağıran tarafından yapılır.
    /// </summary>
    public async Task ReplaceCatalogAsync(Department dept, string url, List<CatalogCourseRow> rows, CancellationToken ct = default)
    {
        dept.BolognaUrl = url.Trim();
        var now = DateTime.UtcNow;
        await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id).ExecuteDeleteAsync(ct);
        foreach (var r in rows)
            _db.DepartmentCatalogCourses.Add(new DepartmentCatalogCourse
            {
                DepartmentId = dept.Id, Code = r.Code, Name = r.Name, CurriculumSemester = r.CurriculumSemester,
                Ects = r.Ects, CourseType = r.CourseType, Coordinator = r.Coordinator, SyncedAt = now
            });
    }

    /// <summary>Bölümün veritabanındaki ders kataloğu (dönem, sonra kod sırasıyla).</summary>
    public async Task<DepartmentCatalogResponse> ReadAsync(Department dept)
    {
        var rows = await _db.DepartmentCatalogCourses.AsNoTracking().Where(c => c.DepartmentId == dept.Id)
            .OrderBy(c => c.CurriculumSemester).ThenBy(c => c.Code).ToListAsync();
        DateTime? synced = rows.Count == 0 ? null : rows.Max(r => r.SyncedAt);
        return new DepartmentCatalogResponse(dept.Id, dept.Name, dept.BolognaUrl, synced,
            rows.Select(c => new DepartmentCatalogDto(c.Code, c.Name, c.CurriculumSemester, c.Ects, c.CourseType, c.Coordinator)).ToList());
    }
}
