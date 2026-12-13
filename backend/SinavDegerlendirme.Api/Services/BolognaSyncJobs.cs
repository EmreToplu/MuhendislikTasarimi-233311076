using System.Collections.Concurrent;
using SinavDegerlendirme.Api.Dtos;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [ROLLER] Bölüm başına arka planda çalışan Bologna aktarımı. Aktarım her dersin ayrıntı sayfasını okuduğu için uzun sürebilir;
/// istek beklemez, görev sunucuda sürer ve durumu <c>GET api/department/bologna-sync/status</c> ile izlenir. Sayfa değişse ya da
/// kapansa da görev tamamlanır. Durum bellektedir (API yeniden başlarsa sıfırlanır). Bir bölümde aynı anda tek görev çalışır.
/// </summary>
public class BolognaSyncJobs
{
    private sealed class Job
    {
        public string State = "Running";
        public DateTime StartedAt = DateTime.UtcNow;
        public DateTime? FinishedAt;
        public string Kind = "";
        public string? Error;
        public int Done, Total;
        public string? Phase;
        public CatalogSyncResultDto? Result;
    }

    private readonly ConcurrentDictionary<int, Job> _jobs = new();
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BolognaSyncJobs> _log;
    private readonly IHttpContextAccessor _http;

    public BolognaSyncJobs(IServiceScopeFactory scopes, ILogger<BolognaSyncJobs> log, IHttpContextAccessor http)
    {
        _scopes = scopes;
        _log = log;
        _http = http;
    }

    /// <summary>[YONETIM] Bellekteki bütün aktarım işleri (bölüm, durum).</summary>
    public List<(int DepartmentId, BolognaSyncStatusDto Status)> All() =>
        _jobs.Select(kv => (kv.Key, ToDto(kv.Value))).ToList();

    public BolognaSyncStatusDto Status(int departmentId) =>
        _jobs.TryGetValue(departmentId, out var j) ? ToDto(j) : new BolognaSyncStatusDto("Idle", null, null, null, null, 0, 0, null);

    private static BolognaSyncStatusDto ToDto(Job j)
    {
        lock (j) return new BolognaSyncStatusDto(j.State, j.Kind, j.StartedAt, j.FinishedAt, j.Error, j.Done, j.Total, j.Result, j.State == "Running" ? j.Phase : null);
    }

    /// <summary>
    /// Görevi başlatır; bölümde zaten çalışan görev varsa yenisini başlatmaz, onun durumunu döner.
    /// <paramref name="work"/> yeni bir DI kapsamında çalışır ve ilerlemeyi (okunan, toplam) bildirir.
    /// </summary>
    public BolognaSyncStatusDto Start(int departmentId, string kind, Func<IServiceProvider, Action<int, int>, Task<CatalogSyncResultDto>> work) =>
        Start(departmentId, kind, (sp, progress, _) => work(sp, progress));

    /// <summary>Aşama bildiren görev (iki aşamalı aktarım: ders listesi, sonra öğrenim çıktıları).</summary>
    public BolognaSyncStatusDto Start(int departmentId, string kind, Func<IServiceProvider, Action<int, int>, Action<string>, Task<CatalogSyncResultDto>> work)
    {
        var job = new Job { Kind = kind };
        while (true)
        {
            if (_jobs.TryGetValue(departmentId, out var cur))
            {
                lock (cur) if (cur.State == "Running") return ToDto(cur);
                if (!_jobs.TryUpdate(departmentId, job, cur)) continue;
            }
            else if (!_jobs.TryAdd(departmentId, job)) continue;
            break;
        }

        var request = AuditService.Capture(_http.HttpContext);   // işlem kaydı için başlatan isteğin bilgileri
        _ = Task.Run(async () =>
        {
            using var _ = AuditService.Use(request);
            try
            {
                using var scope = _scopes.CreateScope();
                var result = await work(scope.ServiceProvider, (done, total) => { lock (job) { job.Done = done; job.Total = total; } },
                    phase => { lock (job) { job.Phase = phase; job.Done = 0; job.Total = 0; } });
                lock (job) { job.Result = result; job.State = "Succeeded"; job.FinishedAt = DateTime.UtcNow; }
            }
            catch (ApiException ex)
            {
                lock (job) { job.Error = ex.Message; job.State = "Failed"; job.FinishedAt = DateTime.UtcNow; }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Bologna aktarımı başarısız (bölüm {Dept})", departmentId);
                lock (job)
                {
                    job.Error = $"Beklenmeyen bir hata oluştu, aktarım yapılmadı. Ayrıntı: {ex.GetType().Name}: {ex.Message}";
                    job.State = "Failed"; job.FinishedAt = DateTime.UtcNow;
                }
            }
        });
        return ToDto(job);
    }
}
