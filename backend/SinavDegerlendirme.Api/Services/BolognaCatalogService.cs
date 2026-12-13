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
    /// <summary>
    /// Ayrıntı sayfaları için bütün aktarımların (dekan, bölüm başkanı, yönetim paneli) paylaştığı sınır: aynı anda en fazla 8 istek.
    /// Bologna sunucusu ayrıntı sayfalarını büyük ölçüde sırayla işliyor (ölçüm 13.12.2026: tek istek 1,5–2,8 sn; 8 paralelde
    /// saniyede ~1, 16 paralelde ~1,3 ders); daha fazla eşzamanlı istek hızlandırmıyor, zaman aşımı ve sunucu yükü getiriyor.
    /// </summary>
    public static readonly SemaphoreSlim DetailGate = new(8);

    /// <summary>İkinci aşamada çıktılar bu büyüklükte gruplar hâlinde çekilip veritabanına yazılır.</summary>
    public const int OutcomeBatch = 24;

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
        var (uri, rows) = await FetchCoursesAsync(url, ct);
        var targets = rows.Where(r => r.BolognaId != null).ToList();
        var outcomes = new Dictionary<string, List<CatalogOutcomeRow>>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<string>();
        var done = 0;
        progress?.Invoke(0, targets.Count);
        var results = await Task.WhenAll(targets.Select(async r =>
        {
            var list = await FetchOutcomesAsync(uri, r.BolognaId!, ct);
            progress?.Invoke(Interlocked.Increment(ref done), targets.Count);
            return (r.Code, list);
        }));
        foreach (var (code, list) in results)
        {
            if (list == null) failures.Add(code);
            else outcomes[code] = list;
        }
        failures.AddRange(rows.Where(r => r.BolognaId == null).Select(r => r.Code));
        return new CatalogFetchResult(rows, outcomes, failures.OrderBy(c => c).ToList());
    }

    /// <summary>
    /// 1. aşama: yalnızca Dersler sayfasını okur (tek istek): kod, ad, dönem, AKTS, tür, koordinatör ve ayrıntı kimliği.
    /// Sayfa okunamazsa kullanıcıya gösterilecek Türkçe mesajla <see cref="ApiException"/> fırlatır.
    /// </summary>
    public async Task<(Uri Uri, List<CatalogCourseRow> Rows)> FetchCoursesAsync(string url, CancellationToken ct = default)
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
        return (uri, rows);
    }

    /// <summary>
    /// 2. aşama: bir dersin ayrıntı sayfasındaki öğrenim çıktıları. Okunamazsa null. Bütün aktarımlar <see cref="DetailGate"/>'i paylaşır.
    /// </summary>
    public async Task<List<CatalogOutcomeRow>?> FetchOutcomesAsync(Uri dersler, string bolognaId, CancellationToken ct = default)
    {
        // Yoğunlukta zaman aşımı ya da sunucu hatası olursa 2 ve 5 sn arayla iki kez daha denenir (13.12.2026: eski 36 eşzamanlı
        // istekte Fen Fakültesi'nin bazı bölümlerinde onlarca ders zaman aşımına düştü; sayfaların kendisinde sorun yoktu).
        var uri = BolognaCatalogParser.DetailUri(dersler, bolognaId);
        foreach (var wait in RetryDelays)
        {
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            bool retry;
            await DetailGate.WaitAsync(ct);
            try
            {
                using var resp = await _http.GetAsync(uri, ct);
                if (resp.IsSuccessStatusCode) return BolognaCatalogParser.ParseOutcomes(await resp.Content.ReadAsStringAsync(ct));
                var code = (int)resp.StatusCode;
                retry = code >= 500 || code == 429 || code == 408;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { retry = true; }
            finally { DetailGate.Release(); }
            if (!retry) return null;
        }
        return null;
    }

    /// <summary>
    /// Programın "Program Çıktıları" sayfası (Dersler adresinden türetilir). Okunamazsa ya da tablo boşsa null; çağıran eldeki
    /// listeyi korur.
    /// </summary>
    public async Task<List<ProgramOutcomeRow>?> FetchProgramOutcomesAsync(Uri dersler, CancellationToken ct = default)
    {
        var uri = BolognaCatalogParser.ProgramOutcomesUri(dersler);
        foreach (var wait in RetryDelays)
        {
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            try
            {
                using var resp = await _http.GetAsync(uri, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var list = BolognaCatalogParser.ParseProgramOutcomes(await resp.Content.ReadAsStringAsync(ct));
                    return list.Count == 0 ? null : list;
                }
                var code = (int)resp.StatusCode;
                if (!(code >= 500 || code == 429 || code == 408)) return null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        }
        return null;
    }

    /// <summary>Bölümün program çıktılarını verilen listeyle değiştirir (null ya da boşsa dokunmaz). Kaydetmez.</summary>
    public static async Task WriteProgramOutcomesAsync(AppDbContext db, int departmentId, List<ProgramOutcomeRow>? list, CancellationToken ct = default)
    {
        if (list == null || list.Count == 0) return;
        await db.DepartmentProgramOutcomes.Where(p => p.DepartmentId == departmentId).ExecuteDeleteAsync(ct);
        db.DepartmentProgramOutcomes.AddRange(list.GroupBy(p => p.No).Select(g => g.First()).OrderBy(p => p.No)
            .Select(p => new DepartmentProgramOutcome { DepartmentId = departmentId, No = p.No, Code = p.Code, Description = p.Description }));
    }

    /// <summary>Ayrıntı isteği denemeleri arasındaki bekleme (ilk deneme beklemesiz). Testler kısaltabilir.</summary>
    public static TimeSpan[] RetryDelays = { TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5) };

    /// <summary>
    /// 2. aşamada gelen çıktıları katalog derslerine yazar (elle düzenlenmiş dersler atlanır) ve kaydeder. Dönüş: güncellenen ders sayısı.
    /// </summary>
    public static async Task<int> WriteOutcomesAsync(AppDbContext db, int departmentId, IReadOnlyDictionary<string, List<CatalogOutcomeRow>> outcomes,
        CancellationToken ct = default)
    {
        if (outcomes.Count == 0) return 0;
        var codes = outcomes.Keys.ToList();
        var courses = await db.DepartmentCatalogCourses.Include(c => c.Outcomes)
            .Where(c => c.DepartmentId == departmentId && !c.IsEdited && codes.Contains(c.Code)).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var c in courses)
        {
            if (!outcomes.TryGetValue(c.Code, out var list)) continue;
            db.DepartmentCatalogOutcomes.RemoveRange(c.Outcomes);
            c.Outcomes = list.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i, ProgramOutcomes = o.Pc }).ToList();
            c.SyncedAt = now;
        }
        await db.SaveChangesAsync(ct);
        return courses.Count;
    }

    /// <summary>Sonuç: yazılan ders, çıktı sayısı ve okunamayan ders kodları.</summary>
    public record TwoPhaseResult(int Added, int KeptEdited, int Outcomes, List<string> Failures, string? BeforeUrl, string Url, List<string>? Missing = null);

    /// <summary>
    /// Dekan ve bölüm başkanı aktarımı, iki aşamada. 1) Dersler sayfası okunur, katalog hemen yazılır ve adres kaydedilir
    /// (var olan derslerin eski çıktıları korunur); <paramref name="phase"/> "outcomes" ile bildirilir, katalog bu andan itibaren
    /// görünür. 2) Öğrenim çıktıları <see cref="OutcomeBatch"/>'lik gruplarla çekilip yazılır; en sonda bölümün açılmış derslerine
    /// yansıtılır (<see cref="CourseOutcomeSync"/>). Dersler sayfası okunamazsa hiçbir şey değişmez.
    /// </summary>
    public async Task<TwoPhaseResult> SyncTwoPhaseAsync(int departmentId, string url, bool overwriteEdited, Action<int, int> progress,
        Action<string> phase, CancellationToken ct = default)
    {
        var (uri, rows) = await FetchCoursesAsync(url, ct);
        var d = await _db.Departments.FirstOrDefaultAsync(x => x.Id == departmentId, ct)
                ?? throw ApiException.NotFound("Bölüm aktarım sürerken silinmiş.");
        var before = d.BolognaUrl;
        var (added, kept, missing) = await ReplaceCatalogDetailedAsync(d, url, new CatalogFetchResult(rows, new(), new()), overwriteEdited, ct);
        await WriteProgramOutcomesAsync(_db, departmentId, await FetchProgramOutcomesAsync(uri, ct), ct);
        await _db.SaveChangesAsync(ct);

        var editedCodes = (await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == departmentId && c.IsEdited).Select(c => c.Code).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = rows.Where(r => r.BolognaId != null && !editedCodes.Contains(r.Code)).ToList();
        var failures = rows.Where(r => r.BolognaId == null && !editedCodes.Contains(r.Code)).Select(r => r.Code).ToList();
        phase("outcomes");
        progress(0, targets.Count);
        int done = 0, outcomeCount = 0;
        foreach (var chunk in targets.Chunk(OutcomeBatch))
        {
            var results = await Task.WhenAll(chunk.Select(async r =>
            {
                var list = await FetchOutcomesAsync(uri, r.BolognaId!, ct);
                progress(Interlocked.Increment(ref done), targets.Count);
                return (r.Code, list);
            }));
            var ok = results.Where(x => x.list != null).ToDictionary(x => x.Code, x => x.list!, StringComparer.OrdinalIgnoreCase);
            failures.AddRange(results.Where(x => x.list == null).Select(x => x.Code));
            outcomeCount += ok.Values.Sum(l => l.Count);
            await WriteOutcomesAsync(_db, departmentId, ok, ct);
        }
        await CourseOutcomeSync.ApplyCatalogAsync(_db, departmentId);
        return new TwoPhaseResult(added, kept, outcomeCount, failures.OrderBy(c => c).ToList(), before, d.BolognaUrl!, missing);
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
        var done = 0;
        progress?.Invoke(0, targets.Count);
        var results = await Task.WhenAll(targets.Select(async c =>
        {
            var list = await FetchOutcomesAsync(uri, c.BolognaId!, ct);
            progress?.Invoke(Interlocked.Increment(ref done), targets.Count);
            return (c, list);
        }));
        int fixedCount = 0, outcomeCount = 0;
        var now = DateTime.UtcNow;
        foreach (var (c, list) in results)
        {
            if (list == null) { failures.Add(c.Code); continue; }
            _db.DepartmentCatalogOutcomes.RemoveRange(c.Outcomes);
            c.Outcomes = list.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i, ProgramOutcomes = o.Pc }).ToList();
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
        var r = await ReplaceCatalogDetailedAsync(dept, url, fetched, overwriteEdited, ct);
        return (r.Added, r.KeptEdited);
    }

    /// <summary>
    /// <see cref="ReplaceCatalogAsync"/> + 13.12.2026: katalogda olup Bologna'da bulunamayan dersler SİLİNMEZ; "Bologna'da yok" işaretlenip
    /// olduğu gibi korunur (açık/kapalı durumu dahil). Missing: bunların kodları. Yeniden gelen derslerin açık/kapalı durumu da korunur.
    /// </summary>
    public async Task<(int Added, int KeptEdited, List<string> Missing)> ReplaceCatalogDetailedAsync(Department dept, string url, CatalogFetchResult fetched,
        bool overwriteEdited = false, CancellationToken ct = default)
    {
        var fetchedCodes = fetched.Courses.Select(r => r.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existing = await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id).ToListAsync(ct);
        var activeByCode = existing.GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().IsActive, StringComparer.OrdinalIgnoreCase);
        var missing = existing.Where(c => !fetchedCodes.Contains(c.Code)).ToList();
        foreach (var m in missing) m.MissingFromBologna = true;
        foreach (var c in existing.Where(c => fetchedCodes.Contains(c.Code) && c.IsEdited)) c.MissingFromBologna = false;
        await _db.SaveChangesAsync(ct);
        foreach (var c in existing) _db.Entry(c).State = EntityState.Detached;
        var missingCodes = missing.Select(m => m.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        dept.BolognaUrl = url.Trim();
        var now = DateTime.UtcNow;
        var kept = overwriteEdited
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (await _db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && c.IsEdited).Select(c => c.Code).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Çıktısı bu çekimde gelmeyen derslerin eski çıktıları korunur (iki aşamalı aktarımda çıktılar sonradan gelir;
        // tek tek okunamayan ayrıntı sayfası da eldeki çıktıyı silmesin).
        var oldOutcomes = (await _db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes)
                .Where(c => c.DepartmentId == dept.Id && !kept.Contains(c.Code)).ToListAsync(ct))
            .GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Outcomes.OrderBy(o => o.SortOrder)
                .Select(o => new CatalogOutcomeRow(o.Code, o.Description, o.Contribution, o.ProgramOutcomes)).ToList(), StringComparer.OrdinalIgnoreCase);
        // Bologna'da olmayanlar silinmez (yukarıda işaretlendi); yalnızca yeniden yazılacak dersler silinir
        var toDelete = existing.Where(c => !kept.Contains(c.Code) && !missingCodes.Contains(c.Code)).Select(c => c.Id).ToList();
        await _db.DepartmentCatalogCourses.Where(c => toDelete.Contains(c.Id)).ExecuteDeleteAsync(ct);
        var added = 0;
        foreach (var r in fetched.Courses.Where(r => !kept.Contains(r.Code)))
        {
            var course = new DepartmentCatalogCourse
            {
                DepartmentId = dept.Id, Code = r.Code, Name = r.Name, CurriculumSemester = r.CurriculumSemester,
                Ects = r.Ects, CourseType = r.CourseType, Coordinator = r.Coordinator, SyncedAt = now, BolognaId = r.BolognaId,
                IsActive = activeByCode.GetValueOrDefault(r.Code, true),
            };
            if (fetched.Outcomes.TryGetValue(r.Code, out var outs) || oldOutcomes.TryGetValue(r.Code, out outs))
                course.Outcomes = outs.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i, ProgramOutcomes = o.Pc }).ToList();
            _db.DepartmentCatalogCourses.Add(course);
            added++;
        }
        return (added, kept.Count, missing.OrderBy(m => m.CurriculumSemester).ThenBy(m => m.Code).Select(m => m.Code).ToList());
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
        c.Coordinator, c.IsEdited, c.Outcomes.OrderBy(o => o.SortOrder).Select(o => new CatalogOutcomeDto(o.Code, o.Description, o.Contribution)).ToList(),
        c.IsActive, c.MissingFromBologna);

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
        var pcs = c.Outcomes.GroupBy(o => o.Code.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().ProgramOutcomes, StringComparer.OrdinalIgnoreCase);
        c.Outcomes = outs.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i,
            ProgramOutcomes = pcs.GetValueOrDefault(o.Code) }).ToList();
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
