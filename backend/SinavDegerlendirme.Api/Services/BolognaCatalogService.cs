using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>Bologna'dan çekilen katalog: dersler ve (ayrıntı sayfası okunabilen) derslerin öğrenim çıktıları.</summary>
public record CatalogFetchResult(List<CatalogCourseRow> Courses, Dictionary<string, List<CatalogOutcomeRow>> Outcomes, List<string> OutcomeFailures);

/// <summary>
/// [ROLLER] Bölümün Bologna "Dersler" sayfasını ve her dersin ayrıntı sayfasını çeker; ders kataloğunu (kod, ad, dönem, AKTS, tür,
/// koordinatör, ders öğrenim çıktıları) bölüm kaydına yazar. Dekan bölümü oluştururken ya da adresini değiştirirken, bölüm başkanı
/// "Bologna'dan dersleri getir" dediğinde ya da kaynak adresini değiştirdiğinde çalışır. Mevcut dersler (Courses) değiştirilmez;
/// ders sayfasındaki "Bologna'dan getir" çıktıları bu katalogdan alır.
/// </summary>
public class BolognaCatalogService
{
    /// <summary>Ayrıntı sayfaları için aynı anda en fazla bu kadar istek (Bologna sunucusunu yormamak için).</summary>
    private const int DetailConcurrency = 6;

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

    /// <summary>
    /// Dersler sayfasını ve derslerin ayrıntı sayfalarını indirir. Dersler sayfası okunamazsa kullanıcıya gösterilecek Türkçe
    /// mesajla <see cref="ApiException"/> fırlatır; tek tek ayrıntı sayfası hataları <see cref="CatalogFetchResult.OutcomeFailures"/>'a yazılır.
    /// </summary>
    public async Task<CatalogFetchResult> FetchAsync(string url, CancellationToken ct = default, Action<int, int>? progress = null)
    {
        var err = BolognaCatalogParser.ValidateUrl(url, out var uri);
        if (err != null || uri == null) throw ApiException.BadRequest(err ?? "Adres geçersiz.");

        string html;
        try
        {
            using var resp = await _http.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode) throw ApiException.BadRequest(HttpMessage((int)resp.StatusCode));
            html = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (ApiException) { throw; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw ApiException.BadRequest("Bologna sitesi 40 saniye içinde yanıt vermedi (zaman aşımı). Site yavaş ya da kapalı olabilir; biraz sonra yeniden deneyin.");
        }
        catch (HttpRequestException ex)
        {
            throw ApiException.BadRequest($"Bologna sitesine bağlanılamadı ({ex.Message}). Sunucunun internet bağlantısını kontrol edin; bağlantı varsa site geçici olarak kapalı olabilir.");
        }

        var rows = BolognaCatalogParser.Parse(html);
        if (rows.Count == 0)
            throw ApiException.BadRequest("Sayfa açıldı ama içinde dönem dönem ders tablosu bulunamadı. Adresin bir programın \"Dersler\" sayfası olduğunu kontrol edin; adres doğruysa Bologna sayfasının yapısı değişmiş olabilir.");

        var outcomes = new Dictionary<string, List<CatalogOutcomeRow>>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<string>();
        using var gate = new SemaphoreSlim(DetailConcurrency);
        var total = rows.Count(r => r.BolognaId != null);
        var done = 0;
        progress?.Invoke(0, total);
        var tasks = rows.Where(r => r.BolognaId != null).Select(async r =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var resp = await _http.GetAsync(BolognaCatalogParser.DetailUri(uri, r.BolognaId!), ct);
                if (!resp.IsSuccessStatusCode) return (r.Code, (List<CatalogOutcomeRow>?)null);
                return (r.Code, BolognaCatalogParser.ParseOutcomes(await resp.Content.ReadAsStringAsync(ct)));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (r.Code, null); }
            finally
            {
                gate.Release();
                progress?.Invoke(Interlocked.Increment(ref done), total);
            }
        }).ToList();
        foreach (var (code, list) in await Task.WhenAll(tasks))
        {
            if (list == null) failures.Add(code);
            else outcomes[code] = list;
        }
        failures.AddRange(rows.Where(r => r.BolognaId == null).Select(r => r.Code));
        return new CatalogFetchResult(rows, outcomes, failures.OrderBy(c => c).ToList());
    }

    /// <summary>
    /// Yalnızca verilen katalog derslerinin ayrıntı sayfasını yeniden okur ve öğrenim çıktılarını yeniler (ders listesi ve diğer
    /// dersler değişmez; elle düzenlenmiş dersler atlanır). Dönüş: (çıktısı getirilen ders, toplam çıktı, hâlâ okunamayan kodlar).
    /// </summary>
    public async Task<(int Fixed, int Outcomes, List<string> Failures)> RetryOutcomesAsync(Department dept, IReadOnlyCollection<string> codes,
        Action<int, int>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dept.BolognaUrl)) throw ApiException.BadRequest("Bu bölüm için kayıtlı bir Bologna adresi yok.");
        var err = BolognaCatalogParser.ValidateUrl(dept.BolognaUrl, out var uri);
        if (err != null || uri == null) throw ApiException.BadRequest(err ?? "Adres geçersiz.");
        var set = codes.Select(c => c.Trim()).Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var courses = (await _db.DepartmentCatalogCourses.Include(c => c.Outcomes).Where(c => c.DepartmentId == dept.Id).ToListAsync(ct))
            .Where(c => set.Contains(c.Code) && !c.IsEdited).ToList();
        var failures = courses.Where(c => c.BolognaId == null).Select(c => c.Code).ToList();
        var targets = courses.Where(c => c.BolognaId != null).ToList();
        using var gate = new SemaphoreSlim(DetailConcurrency);
        var done = 0;
        progress?.Invoke(0, targets.Count);
        var results = await Task.WhenAll(targets.Select(async c =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var resp = await _http.GetAsync(BolognaCatalogParser.DetailUri(uri, c.BolognaId!), ct);
                if (!resp.IsSuccessStatusCode) return (c, (List<CatalogOutcomeRow>?)null);
                return (c, BolognaCatalogParser.ParseOutcomes(await resp.Content.ReadAsStringAsync(ct)));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (c, null); }
            finally
            {
                gate.Release();
                progress?.Invoke(Interlocked.Increment(ref done), targets.Count);
            }
        }));
        int fixedCount = 0, outcomeCount = 0;
        var now = DateTime.UtcNow;
        foreach (var (c, list) in results)
        {
            if (list == null) { failures.Add(c.Code); continue; }
            _db.DepartmentCatalogOutcomes.RemoveRange(c.Outcomes);
            c.Outcomes = list.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i }).ToList();
            c.SyncedAt = now;
            fixedCount++;
            outcomeCount += list.Count;
        }
        return (fixedCount, outcomeCount, failures.OrderBy(x => x).ToList());
    }

    /// <summary>HTTP durum koduna göre kullanıcıya gösterilecek açıklama.</summary>
    public static string HttpMessage(int status) => status switch
    {
        404 => "Bologna'da bu adreste bir sayfa yok (HTTP 404). Adresi kontrol edin.",
        403 or 429 => $"Bologna sitesi isteği reddetti (HTTP {status}). Bir süre sonra yeniden deneyin.",
        >= 500 => $"Bologna sitesi şu anda hata veriyor (HTTP {status}). Sorun sitede; biraz sonra yeniden deneyin.",
        _ => $"Bologna sayfası alınamadı (HTTP {status}). Adresi kontrol edin.",
    };

    /// <summary>
    /// Bölümün kataloğunu yeniler ve adresi bölüme kaydeder. Bölüm kaydı önceden kaydedilmiş olmalıdır (Id gerekir).
    /// Elle düzenlenmiş dersler <paramref name="overwriteEdited"/> false ise korunur. Eski satırlar hemen silinir
    /// (benzersiz indeks çakışmasın diye); yeni satırların kaydı çağıran tarafından yapılır. Dönüş: (eklenen, korunan) ders sayısı.
    /// </summary>
    public async Task<(int Added, int KeptEdited)> ReplaceCatalogAsync(Department dept, string url, CatalogFetchResult fetched,
        bool overwriteEdited = false, CancellationToken ct = default)
    {
        dept.BolognaUrl = url.Trim();
        var now = DateTime.UtcNow;
        var kept = overwriteEdited
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && c.IsEdited).Select(c => c.Code).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && !kept.Contains(c.Code)).ExecuteDeleteAsync(ct);
        var added = 0;
        foreach (var r in fetched.Courses.Where(r => !kept.Contains(r.Code)))
        {
            var course = new DepartmentCatalogCourse
            {
                DepartmentId = dept.Id, Code = r.Code, Name = r.Name, CurriculumSemester = r.CurriculumSemester,
                Ects = r.Ects, CourseType = r.CourseType, Coordinator = r.Coordinator, SyncedAt = now, BolognaId = r.BolognaId,
            };
            if (fetched.Outcomes.TryGetValue(r.Code, out var outs))
                course.Outcomes = outs.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i }).ToList();
            _db.DepartmentCatalogCourses.Add(course);
            added++;
        }
        return (added, kept.Count);
    }

    /// <summary>Bölümün veritabanındaki ders kataloğu (dönem, sonra kod sırasıyla), çıktılarıyla.</summary>
    public async Task<DepartmentCatalogResponse> ReadAsync(Department dept)
    {
        var rows = await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).Where(c => c.DepartmentId == dept.Id)
            .OrderBy(c => c.CurriculumSemester).ThenBy(c => c.Code).ToListAsync();
        DateTime? synced = rows.Count == 0 ? null : rows.Max(r => r.SyncedAt);
        return new DepartmentCatalogResponse(dept.Id, dept.Name, dept.BolognaUrl, synced, rows.Select(ToDto).ToList());
    }

    public static DepartmentCatalogDto ToDto(DepartmentCatalogCourse c) => new(c.Id, c.Code, c.Name, c.CurriculumSemester, c.Ects, c.CourseType,
        c.Coordinator, c.IsEdited, c.Outcomes.OrderBy(o => o.SortOrder).Select(o => new CatalogOutcomeDto(o.Code, o.Description, o.Contribution)).ToList());

    /// <summary>Bölüm başkanının bir katalog dersini (çıktılarıyla) elle düzenlemesi. Kaydı çağıran yapar.</summary>
    public async Task<DepartmentCatalogCourse> UpdateCourseAsync(int departmentId, int courseId, SaveCatalogCourseRequest req)
    {
        var c = await _db.DepartmentCatalogCourses.Include(x => x.Outcomes).FirstOrDefaultAsync(x => x.Id == courseId && x.DepartmentId == departmentId)
                ?? throw ApiException.NotFound("Katalogda bu ders bulunamadı.");
        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        var name = (req.Name ?? "").Trim();
        if (code.Length == 0 || code.Length > 20) throw ApiException.BadRequest("Ders kodu zorunludur (en fazla 20 karakter).");
        if (name.Length == 0 || name.Length > 200) throw ApiException.BadRequest("Ders adı zorunludur (en fazla 200 karakter).");
        if (req.CurriculumSemester is < 1 or > 12) throw ApiException.BadRequest("Dönem 1 ile 12 arasında olmalıdır.");
        if (double.IsNaN(req.Ects) || req.Ects < 0 || req.Ects > 60) throw ApiException.BadRequest("AKTS 0 ile 60 arasında olmalıdır.");
        var type = req.CourseType == "Seçmeli" ? "Seçmeli" : req.CourseType == "Zorunlu" ? "Zorunlu" : throw ApiException.BadRequest("Tür Zorunlu ya da Seçmeli olmalıdır.");
        if (await _db.DepartmentCatalogCourses.AnyAsync(x => x.DepartmentId == departmentId && x.Id != courseId && x.Code == code))
            throw new ApiException(409, $"Katalogda {code} kodlu başka bir ders var.");

        var outs = (req.Outcomes ?? new()).Select(o => new CatalogOutcomeDto((o.Code ?? "").Trim(), (o.Description ?? "").Trim(), (o.Contribution ?? "").Trim()))
            .Where(o => o.Code.Length > 0 || o.Description.Length > 0).ToList();
        if (outs.Any(o => o.Code.Length == 0 || o.Description.Length == 0)) throw ApiException.BadRequest("Her çıktının kodu ve açıklaması olmalıdır.");
        if (outs.Any(o => o.Code.Length > 30 || o.Description.Length > 1000 || o.Contribution.Length > 50)) throw ApiException.BadRequest("Çıktı kodu en fazla 30, açıklama 1000, katkı 50 karakter olabilir.");
        var dup = outs.GroupBy(o => o.Code, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw ApiException.BadRequest($"{dup.Key} çıktı kodu birden fazla kez yazılmış.");

        c.Code = code; c.Name = name; c.CurriculumSemester = req.CurriculumSemester; c.Ects = Math.Round(req.Ects, 2);
        c.CourseType = type; c.Coordinator = (req.Coordinator ?? "").Trim(); c.IsEdited = true;
        _db.DepartmentCatalogOutcomes.RemoveRange(c.Outcomes);
        c.Outcomes = outs.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i }).ToList();
        return c;
    }

    /// <summary>
    /// Ders sayfasındaki "Bologna'dan getir" kaynağı: dersin bölüm kataloğundaki çıktıları; bölümde yoksa başka bölüm kataloğunda
    /// aynı koddaki ders; o da yoksa eski CSV listesi (<see cref="BolognaOutcome"/>).
    /// </summary>
    public static async Task<List<(string Code, string Description)>> OutcomesForCourseAsync(AppDbContext db, int? departmentId, string courseCode)
    {
        var code = courseCode.Trim().ToUpperInvariant();
        var candidates = await db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes)
            .Where(c => c.Code == code && c.Outcomes.Any()).ToListAsync();
        var pick = candidates.FirstOrDefault(c => c.DepartmentId == departmentId) ?? candidates.OrderBy(c => c.Id).FirstOrDefault();
        if (pick != null) return pick.Outcomes.OrderBy(o => o.SortOrder).Select(o => (o.Code, o.Description)).ToList();
        return (await db.BolognaOutcomes.AsNoTracking().Where(b => b.CourseCode == courseCode).OrderBy(b => b.Code).ToListAsync())
            .Select(b => (b.Code, b.Description)).ToList();
    }
}
