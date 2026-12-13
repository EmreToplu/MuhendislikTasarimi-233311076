using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

// [YONETIM] Bologna "Birimler" sayfasından toplu aktarım: birim (fakülte) → bölüm (program) → ders → öğrenme çıktısı.
// Akış: tara (birim adları) → 1. aşama: seçilen birimlerin programlarının yalnızca Dersler sayfaları (program başına tek istek)
// → önizleme hemen hazır (yeni/değişen/aynı, Bologna'da olmayanlar, hatalar) → 2. aşama: öğrenim çıktıları arkada çekilir;
// kullanıcı beklemeden onaylayabilir, onaydan sonra gelen çıktılar işlenmiş bölümlere yazılır ve açılmış derslere yansıtılır.
// Aynı anda tek aktarım; durum bellektedir.

public record BiUnitScanDto(string Name, int ProgramCount, bool InSystem, int? FacultyId, DateTime? LastSyncedAt);
public record BiScanDto(string Url, List<BiUnitScanDto> Units, int SkippedInstitutes);
public record BiStartRequest(string? Url, List<string>? Units);

/// <param name="OutcomeCount">null: öğrenim çıktıları henüz çekilmedi (2. aşama sürüyor).</param>
public record BiCourseDto(string Code, string Name, int Semester, double Ects, string Type, string Coordinator, int? OutcomeCount,
    string Status, string? Changes);
public record BiMissingCourseDto(string Code, string Name, bool Edited);
public record BiDepartmentDto(string Key, string Name, string ProgramType, string BolognaDepartment, int? DepartmentId, bool IsNew,
    string? Error, int NewCount, int ChangedCount, int SameCount, int MissingCount, int EditedCount, List<string> OutcomeFailures);
public record BiSystemDepartmentDto(int DepartmentId, string Name, int CatalogCourseCount, bool IsActive);
public record BiUnitDto(string Name, int? FacultyId, bool IsNew, List<BiDepartmentDto> Departments, List<BiSystemDepartmentDto> MissingDepartments);
public record BiTotalsDto(int Units, int NewFaculties, int Departments, int NewDepartments, int NewCourses, int ChangedCourses,
    int SameCourses, int MissingCourses, int MissingDepartments, int Errors, int Outcomes);
public record BiPreviewDto(List<BiUnitDto> Units, BiTotalsDto Totals);
public record BiDepartmentDetailDto(string Key, List<BiCourseDto> Courses, List<BiMissingCourseDto> Missing);
/// <param name="OutcomesState">2. aşama: null (başlamadı), Running, Done, Cancelled.</param>
public record BiStatusDto(string State, DateTime? StartedAt, DateTime? FinishedAt, string? StartedBy, List<string> Units,
    int ProgramsDone, int ProgramsTotal, int CoursesDone, int CoursesTotal, string? Error, string? Message, BiTotalsDto? Totals,
    BiAppliedDto? Applied, string? OutcomesState = null, int OutcomesDone = 0, int OutcomesTotal = 0, int OutcomeFailures = 0);
public record BiApplyRequest(List<string>? ExcludedPrograms, Dictionary<string, Dictionary<string, string>>? MissingCourses,
    Dictionary<int, string>? MissingDepartments);
public record BiAppliedDto(int NewFaculties, int NewDepartments, int UpdatedDepartments, int Courses, int DeletedCourses,
    int KeptCourses, int PassiveDepartments, int SkippedPrograms);

public class BolognaImportJobs
{
    /// <summary>1. aşamada aynı anda okunan Dersler sayfası sayısı (2. aşamanın sınırı <see cref="BolognaCatalogService.DetailGate"/>).</summary>
    public const int ProgramConcurrency = 6;

    private static readonly CultureInfo Tr = new("tr-TR");
    private static string K(string s) => s.Trim().ToLower(Tr);

    private sealed class ProgramData
    {
        public BolognaProgram Program = null!;
        public string Name = "";
        public List<ProgramOutcomeRow>? ProgramOutcomes;   // 1. aşama: "Program Çıktıları" sayfası (okunamazsa null)
        public CatalogFetchResult? Fetched;          // 1. aşama: Courses dolu; Outcomes/OutcomeFailures 2. aşamada dolar (job kilidiyle)
        public string? Error;
        public int? DepartmentId;
        public int? AppliedDepartmentId;             // onaylanınca yazıldığı bölüm; 2. aşamanın sonraki çıktıları buraya yazılır
        public bool Excluded;                         // onayda çıkarıldı: kalan çıktıları çekilmez
        public List<BiCourseDto> Courses = new();
        public List<BiMissingCourseDto> Missing = new();
    }

    private sealed class Job
    {
        public string State = "Running";            // Running | Ready | Failed | Applying | Applied
        public DateTime StartedAt = DateTime.UtcNow;
        public DateTime? FinishedAt;
        public string StartedBy = "";
        public List<string> Units = new();
        public int ProgramsDone, ProgramsTotal, CoursesDone, CoursesTotal;
        public string? Error, Message;
        public List<(BolognaUnit Unit, List<ProgramData> Programs)> Data = new();
        public BiPreviewDto? Preview;
        public BiAppliedDto? Applied;
        public string? OutcomesState;                 // null | Running | Done | Cancelled
        public int OutcomesDone, OutcomesTotal;
        public CancellationTokenSource Cts = new();
        public AuditService.RequestSnapshot? ApplyRequest;   // onay isteğinin bilgileri (arka planda yazılan işlem kayıtları için)
        public string ApplyBy = "";
        public int OutcomesWritten, OutcomeCoursesWritten;
    }

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BolognaImportJobs> _log;
    private readonly IHttpContextAccessor _http;
    private readonly object _gate = new();
    private Job? _job;

    public BolognaImportJobs(IServiceScopeFactory scopes, ILogger<BolognaImportJobs> log, IHttpContextAccessor http)
    {
        _scopes = scopes;
        _log = log;
        _http = http;
    }

    public BiStatusDto Status()
    {
        var j = _job;
        if (j == null) return new BiStatusDto("Idle", null, null, null, new(), 0, 0, 0, 0, null, null, null, null);
        lock (j)
        {
            var programs = j.Data.SelectMany(d => d.Programs).Where(p => p.Fetched != null).ToList();
            var totals = j.Preview?.Totals is { } t ? t with { Outcomes = programs.Sum(p => p.Fetched!.Outcomes.Values.Sum(o => o.Count)) } : null;
            return new BiStatusDto(j.State, j.StartedAt, j.FinishedAt, j.StartedBy, j.Units.ToList(), j.ProgramsDone, j.ProgramsTotal,
                j.CoursesDone, j.CoursesTotal, j.Error, j.Message, totals, j.Applied, j.OutcomesState, j.OutcomesDone, j.OutcomesTotal,
                programs.Sum(p => p.Fetched!.OutcomeFailures.Count));
        }
    }

    /// <summary>Önizleme; okunamayan çıktı listeleri 2. aşama sürdükçe güncel hâliyle döner.</summary>
    public BiPreviewDto? Preview()
    {
        var j = _job;
        if (j?.Preview == null) return null;
        lock (j)
        {
            var failures = j.Data.SelectMany(d => d.Programs).Where(p => p.Fetched != null)
                .ToDictionary(p => p.Program.DerslerUrl, p => p.Fetched!.OutcomeFailures.OrderBy(c => c).ToList());
            var units = j.Preview.Units.Select(u => u with
            {
                Departments = u.Departments.Select(d => failures.TryGetValue(d.Key, out var f) ? d with { OutcomeFailures = f } : d).ToList(),
            }).ToList();
            return j.Preview with { Units = units };
        }
    }

    public BiDepartmentDetailDto? Department(string key)
    {
        var j = _job;
        if (j == null) return null;
        var p = j.Data.SelectMany(d => d.Programs).FirstOrDefault(x => x.Program.DerslerUrl == key);
        if (p == null) return null;
        lock (j)
        {
            var outs = p.Fetched?.Outcomes;
            var courses = p.Courses.Select(c => c with { OutcomeCount = outs != null && outs.TryGetValue(c.Code, out var o) ? o.Count : null }).ToList();
            return new BiDepartmentDetailDto(key, courses, p.Missing);
        }
    }

    /// <summary>Birimler sayfasını indirip birim listesini döndürür (hızlı; ders çekilmez).</summary>
    public static async Task<(Uri Uri, List<BolognaUnit> Units, int Institutes)> FetchUnitsAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        var err = BolognaUnitsParser.ValidateUrl(url, out var uri);
        if (err != null || uri == null) throw ApiException.BadRequest(err ?? "Adres geçersiz.");
        var html = await GetHtmlAsync(http, uri, ct);
        var units = BolognaUnitsParser.Parse(html, uri);
        // Gerçek sayfada liste sonradan yüklenir (partialBirimListele); iskelette liste yoksa oradan çekilir.
        if (units.Count == 0 && BolognaUnitsParser.PartialListUri(html, uri) is { } partial)
        {
            html = await GetHtmlAsync(http, partial, ct);
            units = BolognaUnitsParser.Parse(html, uri);
        }
        var institutes = CountInstitutes(html);
        if (units.Count == 0)
            throw ApiException.BadRequest("Sayfa açıldı ama içinde birim listesi bulunamadı. Adresin Bologna \"Birimler\" sayfası olduğunu kontrol edin.");
        return (uri, units, institutes);
    }

    private static async Task<string> GetHtmlAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode) throw ApiException.BadRequest(BolognaCatalogService.HttpMessage((int)resp.StatusCode));
            return await resp.Content.ReadAsStringAsync(ct);
        }
        catch (ApiException) { throw; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw ApiException.BadRequest("Bologna sitesi zamanında yanıt vermedi. Biraz sonra yeniden deneyin.");
        }
        catch (HttpRequestException ex)
        {
            throw ApiException.BadRequest($"Bologna sitesine bağlanılamadı ({ex.Message}). Sunucunun internet bağlantısını kontrol edin.");
        }
    }

    private static int CountInstitutes(string html)
    {
        var doc = new HtmlAgilityPack.HtmlDocument();
        doc.LoadHtml(html);
        return doc.DocumentNode.Descendants("text").Count(t => BolognaUnitsParser.IsInstitute(t.InnerText) && t.InnerText.Trim().EndsWith("Enstitüsü"));
    }

    /// <summary>Seçilen birimlerin çekimini başlatır; çalışan ya da uygulanmakta olan aktarım varsa 409.</summary>
    public BiStatusDto Start(string url, List<string> unitNames, string startedBy)
    {
        var job = new Job { StartedBy = startedBy, Units = unitNames.ToList() };
        lock (_gate)
        {
            if (_job != null)
                lock (_job)
                {
                    if (_job.State is "Running" or "Applying")
                        throw new ApiException(409, "Bir Bologna aktarımı zaten sürüyor. Bitmesini bekleyin.") { Code = "BOLOGNA_IMPORT_RUNNING" };
                    if (_job.OutcomesState == "Running" && _job.State == "Applied")
                        throw new ApiException(409, "Önceki aktarımın öğrenim çıktıları hâlâ çekiliyor. Bitmesini bekleyin.") { Code = "BOLOGNA_IMPORT_RUNNING" };
                }
            if (_job != null) _job.Cts.Cancel();   // onaylanmamış önizlemenin arkadaki çıktı çekimi durur
            _job = job;
        }
        _ = Task.Run(() => RunAsync(job, url));
        return Status();
    }

    /// <summary>Ön izlemeyi bırakır (pencere "Vazgeç").</summary>
    public void Discard()
    {
        lock (_gate)
        {
            if (_job == null) return;
            lock (_job)
            {
                if (_job.State is "Running" or "Applying")
                    throw new ApiException(409, "Aktarım sürerken vazgeçilemez; bitmesini bekleyin.");
                // Onaylanmış aktarımın çıktıları işlenmiş bölümlere yazılmaya devam etmeli
                if (_job.State == "Applied" && _job.OutcomesState == "Running")
                    throw new ApiException(409, "Öğrenim çıktıları hâlâ çekiliyor; bitince kapatabilirsiniz.");
                _job.Cts.Cancel();
            }
            _job = null;
        }
    }

    private async Task RunAsync(Job job, string url)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var catalog = scope.ServiceProvider.GetRequiredService<BolognaCatalogService>();
            var http = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("bologna");
            var (_, units, _) = await FetchUnitsAsync(http, url);
            var wanted = job.Units.Select(K).ToHashSet();
            var selected = units.Where(u => wanted.Contains(K(u.Name))).ToList();
            if (selected.Count == 0) throw ApiException.BadRequest("Seçilen birimler Bologna sayfasında bulunamadı.");

            var all = new List<ProgramData>();
            foreach (var u in selected)
            {
                var list = u.Programs.Select(p => new ProgramData { Program = p, Name = BolognaUnitsParser.DepartmentNameFor(p, u.Programs) }).ToList();
                job.Data.Add((u, list));
                all.AddRange(list);
            }
            lock (job) job.ProgramsTotal = all.Count;

            // 1. aşama: yalnızca Dersler sayfaları
            using var gate = new SemaphoreSlim(ProgramConcurrency);
            await Task.WhenAll(all.Select(async p =>
            {
                await gate.WaitAsync();
                try
                {
                    var (pu, rows) = await catalog.FetchCoursesAsync(p.Program.DerslerUrl);
                    p.ProgramOutcomes = await catalog.FetchProgramOutcomesAsync(pu);
                    p.Fetched = new CatalogFetchResult(rows, new(StringComparer.OrdinalIgnoreCase), new());
                    lock (job) job.CoursesTotal += rows.Count;
                }
                catch (ApiException ex) { p.Error = ex.Message; }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Bologna programı çekilemedi: {Url}", p.Program.DerslerUrl);
                    p.Error = "Program sayfası okunamadı: " + ex.Message;
                }
                finally
                {
                    gate.Release();
                    lock (job) job.ProgramsDone++;
                }
            }));

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var preview = await BuildPreviewAsync(db, job);
            lock (job)
            {
                job.Preview = preview;
                job.State = "Ready";
                job.FinishedAt = DateTime.UtcNow;
                job.OutcomesState = "Running";
                job.OutcomesTotal = all.Where(p => p.Fetched != null).Sum(p => p.Fetched!.Courses.Count(r => r.BolognaId != null));
            }
            _ = Task.Run(() => OutcomesAsync(job));
        }
        catch (ApiException ex)
        {
            lock (job) { job.State = "Failed"; job.Error = ex.Message; job.FinishedAt = DateTime.UtcNow; }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Bologna toplu aktarımı başarısız");
            lock (job) { job.State = "Failed"; job.Error = "Beklenmeyen hata: " + ex.Message; job.FinishedAt = DateTime.UtcNow; }
        }
    }

    /// <summary>
    /// 2. aşama: bütün programların öğrenim çıktıları, gruplar hâlinde (ortak sınır <see cref="BolognaCatalogService.DetailGate"/>).
    /// Onaylanmış programın grubu gelince doğrudan bölümüne yazılır; en sonda işlenmiş bölümlerin açılmış derslerine yansıtılır.
    /// </summary>
    private async Task OutcomesAsync(Job job)
    {
        var ct = job.Cts.Token;
        try
        {
            using var scope = _scopes.CreateScope();
            var catalog = scope.ServiceProvider.GetRequiredService<BolognaCatalogService>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var items = job.Data.SelectMany(d => d.Programs).Where(p => p.Fetched != null && p.Error == null)
                .SelectMany(p => p.Fetched!.Courses.Select(r => (P: p, Row: r))).ToList();
            lock (job)
                foreach (var (p, r) in items.Where(x => x.Row.BolognaId == null))
                    p.Fetched!.OutcomeFailures.Add(r.Code);

            foreach (var chunk in items.Where(x => x.Row.BolognaId != null).Chunk(BolognaCatalogService.OutcomeBatch))
            {
                ct.ThrowIfCancellationRequested();
                var results = await Task.WhenAll(chunk.Select(async x =>
                {
                    List<CatalogOutcomeRow>? list = null;
                    bool skipped;
                    lock (job) skipped = x.P.Excluded;
                    if (!skipped)
                        list = await catalog.FetchOutcomesAsync(new Uri(x.P.Program.DerslerUrl), x.Row.BolognaId!, ct);
                    lock (job) job.OutcomesDone++;
                    return (x.P, x.Row.Code, List: list, Skipped: skipped);
                }));
                ct.ThrowIfCancellationRequested();
                var toWrite = new List<(int DeptId, Dictionary<string, List<CatalogOutcomeRow>> Outs)>();
                lock (job)
                {
                    foreach (var g in results.Where(r => !r.Skipped).GroupBy(r => r.P))
                    {
                        var p = g.Key;
                        var ok = new Dictionary<string, List<CatalogOutcomeRow>>(StringComparer.OrdinalIgnoreCase);
                        foreach (var r in g)
                        {
                            if (r.List == null) p.Fetched!.OutcomeFailures.Add(r.Code);
                            else { p.Fetched!.Outcomes[r.Code] = r.List; ok[r.Code] = r.List; }
                        }
                        if (p.AppliedDepartmentId is int id && ok.Count > 0) toWrite.Add((id, ok));
                    }
                }
                foreach (var (deptId, outs) in toWrite)
                {
                    var n = await BolognaCatalogService.WriteOutcomesAsync(db, deptId, outs);
                    lock (job) { job.OutcomeCoursesWritten += n; job.OutcomesWritten += outs.Values.Sum(o => o.Count); }
                }
            }

            List<int> applied;
            lock (job)
            {
                job.OutcomesState = "Done";
                applied = job.Data.SelectMany(d => d.Programs).Where(p => p.AppliedDepartmentId != null).Select(p => p.AppliedDepartmentId!.Value).ToList();
            }
            foreach (var deptId in applied)
                await CourseOutcomeSync.ApplyCatalogAsync(db, deptId);
            if (applied.Count > 0) await LogOutcomesAsync(scope.ServiceProvider, job, db);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (job) job.OutcomesState = "Cancelled";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Bologna öğrenim çıktıları çekilemedi");
            List<int> applied;
            lock (job)
            {
                job.OutcomesState = "Done";
                job.Error = "Öğrenim çıktıları çekilirken hata oluştu: " + ex.Message;
                applied = job.Data.SelectMany(d => d.Programs).Where(p => p.AppliedDepartmentId != null).Select(p => p.AppliedDepartmentId!.Value).ToList();
            }
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                foreach (var deptId in applied) await CourseOutcomeSync.ApplyCatalogAsync(db, deptId);
            }
            catch (Exception ex2) { _log.LogError(ex2, "Bologna çıktıları derslere yansıtılamadı"); }
        }
    }

    /// <summary>Onaydan sonra arkada gelen çıktılar bitince işlem kaydı (onay isteğinin kullanıcısı ve bilgileriyle).</summary>
    private static async Task LogOutcomesAsync(IServiceProvider sp, Job job, AppDbContext db)
    {
        int courses, outcomes, failures;
        lock (job)
        {
            courses = job.OutcomeCoursesWritten;
            outcomes = job.OutcomesWritten;
            failures = job.Data.SelectMany(d => d.Programs).Where(p => p.AppliedDepartmentId != null).Sum(p => p.Fetched!.OutcomeFailures.Count);
        }
        using var _ = AuditService.Use(job.ApplyRequest);
        await sp.GetRequiredService<AuditService>().LogAsync("BolognaOutcomesApplied", "Faculty", await SingleFacultyIdAsync(db, job), null,
            new { Birimler = string.Join(", ", job.Units), OnaydanSonraYazilanDersler = courses, OnaydanSonraYazilanCiktilar = outcomes, OutcomeFailures = failures },
            "Bologna'dan toplu aktarım: öğrenim çıktıları", null, job.ApplyBy, null);
    }

    private static string NormUrl(string? u) => (u ?? "").Trim().TrimEnd('/').Replace("http://", "https://").ToLowerInvariant();

    private static async Task<BiPreviewDto> BuildPreviewAsync(AppDbContext db, Job job)
    {
        var faculties = await db.Faculties.AsNoTracking().ToListAsync();
        var depts = await db.Departments.AsNoTracking().ToListAsync();
        var catalogs = await db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes).ToListAsync();
        var byDept = catalogs.GroupBy(c => c.DepartmentId).ToDictionary(g => g.Key, g => g.ToList());

        var units = new List<BiUnitDto>();
        int newFac = 0, newDept = 0, nNew = 0, nChanged = 0, nSame = 0, nMissing = 0, nMissDept = 0, nErr = 0, nOut = 0, nDept = 0;
        foreach (var (unit, programs) in job.Data)
        {
            var fac = faculties.FirstOrDefault(f => K(f.Name) == K(unit.Name));
            if (fac == null) newFac++;
            var facDepts = fac == null ? new List<Department>() : depts.Where(d => d.FacultyId == fac.Id).ToList();
            var matched = new HashSet<int>();
            var deptDtos = new List<BiDepartmentDto>();
            foreach (var p in programs)
            {
                nDept++;
                var dept = depts.FirstOrDefault(d => d.BolognaUrl != null && NormUrl(d.BolognaUrl) == NormUrl(p.Program.DerslerUrl))
                           ?? facDepts.FirstOrDefault(d => !matched.Contains(d.Id) && K(d.Name) == K(p.Name));
                if (dept != null) matched.Add(dept.Id);
                else newDept++;
                p.DepartmentId = dept?.Id;
                p.Courses.Clear();
                p.Missing.Clear();
                if (p.Error != null || p.Fetched == null)
                {
                    nErr++;
                    deptDtos.Add(new BiDepartmentDto(p.Program.DerslerUrl, p.Name, p.Program.ProgramType, p.Program.DepartmentName, dept?.Id,
                        dept == null, p.Error ?? "Çekilemedi", 0, 0, 0, 0, 0, new()));
                    continue;
                }
                var existing = dept != null && byDept.TryGetValue(dept.Id, out var ex) ? ex : new List<DepartmentCatalogCourse>();
                var exMap = existing.ToDictionary(c => c.Code.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);
                int n = 0, ch = 0, same = 0, edited = 0;
                foreach (var r in p.Fetched.Courses.OrderBy(r => r.CurriculumSemester).ThenBy(r => r.Code))
                {
                    // Çıktılar 2. aşamada gelir; önizlemede çıktı karşılaştırması yapılmaz (değişen çıktılar onayla yazılır).
                    var outs = p.Fetched.Outcomes.TryGetValue(r.Code, out var o) ? o : new List<CatalogOutcomeRow>();
                    nOut += outs.Count;
                    string status; string? changes = null;
                    if (!exMap.TryGetValue(r.Code, out var cur)) { status = "new"; n++; }
                    else if (cur.IsEdited) { status = "edited"; edited++; }
                    else
                    {
                        var diff = new List<string>();
                        if (cur.Name != r.Name) diff.Add("ad");
                        if (cur.CurriculumSemester != r.CurriculumSemester) diff.Add("yarıyıl");
                        if (Math.Abs(cur.Ects - r.Ects) > 0.001) diff.Add("AKTS");
                        if (cur.CourseType != r.CourseType) diff.Add("tür");
                        if (cur.Coordinator != r.Coordinator) diff.Add("öğretim elemanı");
                        var oldOuts = string.Join("|", cur.Outcomes.OrderBy(x => x.SortOrder).Select(x => x.Code + ":" + x.Description));
                        var newOuts = string.Join("|", outs.Select(x => x.Code + ":" + x.Description));
                        if (p.Fetched.Outcomes.ContainsKey(r.Code) && oldOuts != newOuts) diff.Add("öğrenme çıktıları");
                        if (diff.Count == 0) { status = "same"; same++; }
                        else { status = "changed"; ch++; changes = string.Join(", ", diff); }
                    }
                    p.Courses.Add(new BiCourseDto(r.Code, r.Name, r.CurriculumSemester, r.Ects, r.CourseType, r.Coordinator, null, status, changes));
                }
                var fetchedCodes = p.Fetched.Courses.Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var c in existing.Where(c => !fetchedCodes.Contains(c.Code)).OrderBy(c => c.Code))
                    p.Missing.Add(new BiMissingCourseDto(c.Code, c.Name, c.IsEdited));
                nNew += n; nChanged += ch; nSame += same; nMissing += p.Missing.Count;
                deptDtos.Add(new BiDepartmentDto(p.Program.DerslerUrl, p.Name, p.Program.ProgramType, p.Program.DepartmentName, dept?.Id,
                    dept == null, null, n, ch, same, p.Missing.Count, edited, p.Fetched.OutcomeFailures));
            }
            var missingDepts = facDepts.Where(d => !matched.Contains(d.Id))
                .Select(d => new BiSystemDepartmentDto(d.Id, d.Name, byDept.TryGetValue(d.Id, out var c) ? c.Count : 0, d.IsActive)).ToList();
            nMissDept += missingDepts.Count;
            units.Add(new BiUnitDto(unit.Name, fac?.Id, fac == null, deptDtos, missingDepts));
        }
        return new BiPreviewDto(units, new BiTotalsDto(units.Count, newFac, nDept, newDept, nNew, nChanged, nSame, nMissing, nMissDept, nErr, nOut));
    }

    /// <summary>Kararlarla uygular (arka planda). Hazır önizleme yoksa 409.</summary>
    public BiStatusDto Apply(BiApplyRequest req, string who)
    {
        var job = _job ?? throw new ApiException(409, "Uygulanacak önizleme yok. Önce verileri çekin.");
        lock (job)
        {
            if (job.State != "Ready") throw new ApiException(409, "Önizleme hazır değil ya da zaten uygulandı.");
            var undecided = job.Data.SelectMany(d => d.Programs)
                .Where(p => !(req.ExcludedPrograms ?? new()).Contains(p.Program.DerslerUrl))
                .Sum(p => p.Missing.Count(m => !(req.MissingCourses?.TryGetValue(p.Program.DerslerUrl, out var dec) == true && dec.ContainsKey(m.Code))));
            if (undecided > 0)
                throw ApiException.BadRequest($"Bologna'da olmayan {undecided} ders için karar verilmedi (Sakla ya da Sil).");
            job.State = "Applying";
            job.Message = null;
            var ex = (req.ExcludedPrograms ?? new()).ToHashSet();
            foreach (var p in job.Data.SelectMany(d => d.Programs)) p.Excluded = ex.Contains(p.Program.DerslerUrl);
            job.ApplyRequest = AuditService.Capture(_http.HttpContext);
            job.ApplyBy = who;
        }
        _ = Task.Run(async () => { using var _ = AuditService.Use(job.ApplyRequest); await ApplyAsync(job, req, who); });
        return Status();
    }

    private async Task ApplyAsync(Job job, BiApplyRequest req, string who)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
            var excluded = (req.ExcludedPrograms ?? new()).ToHashSet();
            var now = DateTime.UtcNow;
            int newFac = 0, newDept = 0, updDept = 0, courses = 0, deleted = 0, kept = 0, passive = 0, skipped = 0;

            foreach (var (unit, programs) in job.Data)
            {
                var fac = await db.Faculties.FirstOrDefaultAsync(f => f.Name.ToLower() == unit.Name.ToLower())
                          ?? (await db.Faculties.ToListAsync()).FirstOrDefault(f => K(f.Name) == K(unit.Name));
                var active = programs.Where(p => !excluded.Contains(p.Program.DerslerUrl) && p.Fetched != null && p.Error == null).ToList();
                skipped += programs.Count - active.Count;
                if (fac == null)
                {
                    if (active.Count == 0) continue;
                    fac = new Faculty { Name = unit.Name, Code = Initials(unit.Name) };
                    db.Faculties.Add(fac);
                    await db.SaveChangesAsync();
                    newFac++;
                }
                fac.BolognaSyncedAt = now;

                foreach (var p in active)
                {
                    var dept = p.DepartmentId != null ? await db.Departments.FindAsync(p.DepartmentId.Value) : null;
                    if (dept == null)
                    {
                        dept = new Department { FacultyId = fac.Id, Name = p.Name, Code = "" };
                        db.Departments.Add(dept);
                        newDept++;
                    }
                    else updDept++;
                    dept.BolognaUrl = p.Program.DerslerUrl;
                    dept.ProgramType = p.Program.ProgramType;
                    dept.BolognaSyncedAt = now;
                    await db.SaveChangesAsync();
                    await BolognaCatalogService.WriteProgramOutcomesAsync(db, dept.Id, p.ProgramOutcomes);
                    await db.SaveChangesAsync();

                    var decisions = req.MissingCourses != null && req.MissingCourses.TryGetValue(p.Program.DerslerUrl, out var d) ? d : new();
                    var keepMissing = p.Missing.Where(m => !decisions.TryGetValue(m.Code, out var v) || v != "delete").Select(m => m.Code).ToList();
                    var edited = await db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && c.IsEdited).Select(c => c.Code).ToListAsync();
                    var keep = edited.Concat(keepMissing).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    deleted += p.Missing.Count - keepMissing.Count;
                    kept += keepMissing.Count;
                    // Eldeki çıktılar (2. aşamada gelmiş olanlar); gelmemiş derslerin eski çıktıları korunur
                    Dictionary<string, List<CatalogOutcomeRow>> snapshot;
                    lock (job) snapshot = new(p.Fetched!.Outcomes, StringComparer.OrdinalIgnoreCase);
                    var oldOutcomes = (await db.DepartmentCatalogCourses.AsNoTracking().Include(c => c.Outcomes)
                            .Where(c => c.DepartmentId == dept.Id && !keep.Contains(c.Code)).ToListAsync())
                        .GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First().Outcomes.OrderBy(o => o.SortOrder)
                            .Select(o => new CatalogOutcomeRow(o.Code, o.Description, o.Contribution, o.ProgramOutcomes)).ToList(), StringComparer.OrdinalIgnoreCase);
                    // Yeniden yazılan derslerin açık/kapalı durumu korunur; korunan "Bologna'da yok" dersleri işaretlenir
                    var activeByCode = (await db.DepartmentCatalogCourses.AsNoTracking().Where(c => c.DepartmentId == dept.Id)
                            .Select(c => new { c.Code, c.IsActive }).ToListAsync())
                        .GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().IsActive, StringComparer.OrdinalIgnoreCase);
                    await db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && keepMissing.Contains(c.Code))
                        .ExecuteUpdateAsync(s => s.SetProperty(c => c.MissingFromBologna, true));
                    await db.DepartmentCatalogCourses.Where(c => c.DepartmentId == dept.Id && !keep.Contains(c.Code)).ExecuteDeleteAsync();
                    foreach (var r in p.Fetched!.Courses.Where(r => !keep.Contains(r.Code)))
                    {
                        var course = new DepartmentCatalogCourse
                        {
                            DepartmentId = dept.Id, Code = r.Code, Name = r.Name, CurriculumSemester = r.CurriculumSemester, Ects = r.Ects,
                            CourseType = r.CourseType, Coordinator = r.Coordinator, SyncedAt = now, BolognaId = r.BolognaId,
                            IsActive = activeByCode.GetValueOrDefault(r.Code, true),
                        };
                        if (snapshot.TryGetValue(r.Code, out var outs) || oldOutcomes.TryGetValue(r.Code, out outs))
                            course.Outcomes = outs.Select((o, i) => new DepartmentCatalogOutcome { Code = o.Code, Description = o.Description, Contribution = o.Contribution, SortOrder = i, ProgramOutcomes = o.Pc }).ToList();
                        db.DepartmentCatalogCourses.Add(course);
                        courses++;
                    }
                    await db.SaveChangesAsync();

                    // Bu andan sonra gelen çıktılar 2. aşama tarafından bu bölüme yazılır; arada gelmiş olanlar burada yazılır.
                    Dictionary<string, List<CatalogOutcomeRow>> extra;
                    bool outcomesDone;
                    lock (job)
                    {
                        p.AppliedDepartmentId = dept.Id;
                        extra = p.Fetched.Outcomes.Where(kv => !snapshot.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                        outcomesDone = job.OutcomesState is "Done" or "Cancelled" or null;
                    }
                    await BolognaCatalogService.WriteOutcomesAsync(db, dept.Id, extra);
                    if (outcomesDone) await CourseOutcomeSync.ApplyCatalogAsync(db, dept.Id);
                    lock (job) job.Message = $"{fac.Name} · {dept.Name} işlendi";
                }
                await db.SaveChangesAsync();
            }

            foreach (var (deptId, decision) in req.MissingDepartments ?? new())
            {
                if (decision != "passive") continue;
                var d = await db.Departments.FindAsync(deptId);
                if (d == null || !d.IsActive) continue;
                d.IsActive = false;
                passive++;
            }
            await db.SaveChangesAsync();
            await OpticalLayoutService.EnsurePerFacultyAsync(db);

            var result = new BiAppliedDto(newFac, newDept, updDept, courses, deleted, kept, passive, skipped);
            await audit.LogAsync("BolognaImportApplied", "Faculty", await SingleFacultyIdAsync(db, job), null,
                new { Birimler = string.Join(", ", job.Units), result.NewFaculties, result.NewDepartments, result.UpdatedDepartments, Dersler = result.Courses,
                    SilinenDersler = result.DeletedCourses, SaklananDersler = result.KeptCourses, PasifBolumler = result.PassiveDepartments,
                    AktarilmayanBolumler = result.SkippedPrograms },
                "Bologna'dan toplu aktarım", null, who, null);
            lock (job) { job.Applied = result; job.State = "Applied"; job.FinishedAt = DateTime.UtcNow; job.Message = null; }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Bologna aktarımı uygulanamadı");
            lock (job) { job.State = "Ready"; job.Error = "Uygulanırken hata oluştu: " + ex.Message; }
        }
    }

    /// <summary>Tek birim aktarıldıysa onun fakülte kimliği (işlem kaydının "Kayıt" sütunu); birden fazlaysa null.</summary>
    private static async Task<string?> SingleFacultyIdAsync(AppDbContext db, Job job)
    {
        if (job.Units.Count != 1) return null;
        var name = K(job.Units[0]);
        var f = (await db.Faculties.AsNoTracking().ToListAsync()).FirstOrDefault(x => K(x.Name) == name);
        return f?.Id.ToString();
    }

    private static string Initials(string name)
    {
        var skip = new[] { "ve", "fakültesi", "meslek", "yüksekokulu" };
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !skip.Contains(w.ToLower(Tr))).Select(w => char.ToUpper(w[0], Tr));
        return new string(letters.Take(6).ToArray());
    }
}
