using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [KABUL] Veritabanı yedekleri: pg_dump ile yedek alma, yüklenen dosyayı doğrulama ve pg_restore ile geri yükleme.
/// Geri yükleme güvenli sırayla yapılır: (1) mevcut hâlin yedeği alınır, (2) yedek geçici bir veritabanına yüklenir
/// (hata olursa hiçbir şey değişmez), (3) bağlantılar kapatılıp veritabanları yer değiştirir, (4) şema bu sürüme yükseltilir,
/// (5) eski oturumlar geçersiz sayılır (herkes yeniden giriş yapar). Aynı anda tek yedek işlemi çalışır.
/// </summary>
public class BackupService
{
    private readonly IConfiguration _config;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BackupService> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public BackupService(IConfiguration config, IServiceScopeFactory scopes, ILogger<BackupService> log)
    {
        _config = config;
        _scopes = scopes;
        _log = log;
        LoadSessionGate();
    }

    public string Directory => _config["Backup:Directory"] ?? "/backups";

    private NpgsqlConnectionStringBuilder Conn => new(_config.GetConnectionString("Default"));

    /// <summary>Yedek klasörü yazılabilir ve pg_dump bulunuyor mu; değilse kısa açıklama.</summary>
    public async Task<string?> UnavailableReasonAsync()
    {
        if (!System.IO.Directory.Exists(Directory)) return "Yedek klasörü bu ortamda bağlı değil.";
        try
        {
            var probe = Path.Combine(Directory, ".yazma-denemesi");
            await File.WriteAllTextAsync(probe, "1");
            File.Delete(probe);
        }
        catch { return "Yedek klasörüne yazılamıyor."; }
        var (code, _) = await RunAsync("pg_dump", new[] { "--version" }, TimeSpan.FromSeconds(10), withConnection: false);
        return code == 0 ? null : "Sunucuda pg_dump bulunamadı (uygulamayı guncelle.bat ile güncelleyin).";
    }

    /// <summary>Yedek alır; kind: oto | elle | oncesi. Dosya adını döner.</summary>
    public async Task<string> CreateAsync(string kind, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await CreateCoreAsync(kind, ct); }
        finally { _gate.Release(); }
    }

    private async Task<string> CreateCoreAsync(string kind, CancellationToken ct)
    {
        var (name, path) = UniqueName(kind);
        var (code, err) = await RunAsync("pg_dump", new[] { "-Fc", "-f", path + ".tmp", Conn.Database! }, TimeSpan.FromMinutes(10), ct: ct);
        if (code != 0)
        {
            TryDelete(path + ".tmp");
            throw new ApiException(500, "Yedek alınamadı.") { Code = "BACKUP_FAILED", Detail = Short(err) };
        }
        File.Move(path + ".tmp", path);
        _log.LogInformation("Yedek alındı: {File}", name);
        return name;
    }

    /// <summary>Yüklenen dosyayı doğrular ve yedek klasörüne "_yuklenen" olarak kaydeder.</summary>
    public async Task<string> SaveUploadAsync(Stream content, CancellationToken ct = default)
    {
        var (name, path) = UniqueName("yuklenen");
        await using (var f = File.Create(path + ".tmp")) await content.CopyToAsync(f, ct);
        var (code, list) = await RunAsync("pg_restore", new[] { "--list", path + ".tmp" }, TimeSpan.FromMinutes(2), withConnection: false, ct: ct);
        // Bu sistemin yedeği mi: kullanıcı ve sınav tabloları bulunmalı
        if (code != 0 || !list.Contains(" TABLE public Users ") || !list.Contains(" TABLE public Exams "))
        {
            TryDelete(path + ".tmp");
            throw new ApiException(400, "Bu dosya Sınav Değerlendirme Sistemi'nin bir yedeği değil.") { Code = "BACKUP_INVALID", Detail = code != 0 ? Short(list) : null };
        }
        File.Move(path + ".tmp", path);
        return name;
    }

    /// <summary>Yedeği geri yükler (bkz. sınıf açıklaması). Önceki hâlin yedeğinin adını döner.</summary>
    public async Task<string> RestoreAsync(string fileName, CancellationToken ct = default)
    {
        var path = Path.Combine(Directory, fileName);
        if (!File.Exists(path)) throw ApiException.NotFound("Yedek dosyası bulunamadı.");
        await _gate.WaitAsync(ct);
        try
        {
            var before = await CreateCoreAsync("oncesi", ct);
            var db = Conn.Database!;
            var temp = $"{db}_geri_yukleme";
            var old = $"{db}_eski";

            await AdminSqlAsync($"DROP DATABASE IF EXISTS \"{temp}\" WITH (FORCE)", ct);
            await AdminSqlAsync($"CREATE DATABASE \"{temp}\"", ct);
            var (code, err) = await RunAsync("pg_restore",
                new[] { "--no-owner", "--no-privileges", "--single-transaction", "--exit-on-error", "-d", temp, path }, TimeSpan.FromMinutes(15), ct: ct);
            if (code != 0)
            {
                await AdminSqlAsync($"DROP DATABASE IF EXISTS \"{temp}\" WITH (FORCE)", CancellationToken.None);
                throw new ApiException(400, "Yedek geri yüklenemedi; mevcut veriler değişmedi.") { Code = "RESTORE_FAILED", Detail = Short(err) };
            }

            // Yer değiştirme: yeni bağlantılar kapatılır, açık olanlar sonlandırılır, sonra adlar değişir
            await AdminSqlAsync($"DROP DATABASE IF EXISTS \"{old}\" WITH (FORCE)", ct);
            await AdminSqlAsync($"ALTER DATABASE \"{db}\" WITH ALLOW_CONNECTIONS false", ct);
            try
            {
                NpgsqlConnection.ClearAllPools();
                await AdminSqlAsync(
                    $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{db}' AND pid <> pg_backend_pid()", CancellationToken.None);
                await AdminSqlAsync($"ALTER DATABASE \"{db}\" RENAME TO \"{old}\"", CancellationToken.None);
            }
            catch
            {
                await AdminSqlAsync($"ALTER DATABASE \"{db}\" WITH ALLOW_CONNECTIONS true", CancellationToken.None);
                await AdminSqlAsync($"DROP DATABASE IF EXISTS \"{temp}\" WITH (FORCE)", CancellationToken.None);
                throw new ApiException(503, "Veritabanı şu an kullanımda olduğu için geri yükleme yapılamadı; mevcut veriler değişmedi.") { Code = "RESTORE_BUSY" };
            }
            await AdminSqlAsync($"ALTER DATABASE \"{temp}\" RENAME TO \"{db}\"", CancellationToken.None);
            await AdminSqlAsync($"DROP DATABASE IF EXISTS \"{old}\" WITH (FORCE)", CancellationToken.None);
            NpgsqlConnection.ClearAllPools();

            // Eski bir sürümün yedeği olabilir: şemayı bu sürüme getir, eksik varsayılanları kur
            using (var scope = _scopes.CreateScope())
            {
                var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await SchemaUpgrade.RunAsync(ctx, _log);
                await Seed.RunAsync(ctx, _log);
            }
            InvalidateSessions();
            _log.LogWarning("Veritabanı {File} yedeğinden geri yüklendi (önceki hâl: {Before})", fileName, before);
            return before;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Saklama süresini aşan otomatik yedekleri siler (elle alınanlar, yüklenenler ve geri yükleme öncesi yedekler kalır).</summary>
    public void Cleanup(int retentionDays)
    {
        if (!System.IO.Directory.Exists(Directory)) return;
        var limit = DateTime.UtcNow.AddDays(-Math.Max(1, retentionDays));
        foreach (var f in new DirectoryInfo(Directory).EnumerateFiles("sinav_*.dump"))
            if (BackupLogic.IsBackupName(f.Name) && BackupLogic.KindOf(f.Name) == "Otomatik" && f.LastWriteTimeUtc < limit)
                TryDelete(f.FullName);
    }

    public DateTime? LastAutoBackupUtc() =>
        !System.IO.Directory.Exists(Directory) ? null
            : new DirectoryInfo(Directory).EnumerateFiles("sinav_*.dump")
                .Where(f => BackupLogic.IsBackupName(f.Name) && BackupLogic.KindOf(f.Name) == "Otomatik")
                .Select(f => (DateTime?)f.LastWriteTimeUtc).Max();

    // ---- Oturumlar: geri yüklemeden önce verilen oturum anahtarları geçersizdir (kullanıcı numaraları değişmiş olabilir)

    private DateTime? _sessionsValidAfter;
    private string GateFile => Path.Combine(Directory, ".oturum-gecerlilik");

    /// <param name="iat">Oturum anahtarının "iat" değeri (Unix saniye); yoksa null.</param>
    public bool IsTokenValid(string? iat)
    {
        if (_sessionsValidAfter == null) return true;
        if (!long.TryParse(iat, out var seconds)) return false;
        return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime >= _sessionsValidAfter.Value.AddSeconds(-1);
    }

    private void InvalidateSessions()
    {
        _sessionsValidAfter = DateTime.UtcNow;
        try { File.WriteAllText(GateFile, _sessionsValidAfter.Value.ToString("O")); } catch { /* yalnızca bellekte */ }
    }

    private void LoadSessionGate()
    {
        try { if (File.Exists(GateFile)) _sessionsValidAfter = DateTime.Parse(File.ReadAllText(GateFile).Trim(), null, System.Globalization.DateTimeStyles.RoundtripKind); }
        catch { _sessionsValidAfter = null; }
    }

    // ---- Yardımcılar

    /// <summary>"postgres" bakım veritabanında komut çalıştırır (veritabanı oluşturma/silme/ad değiştirme).</summary>
    private async Task AdminSqlAsync(string sql, CancellationToken ct)
    {
        var b = Conn;
        b.Database = "postgres";
        b.Pooling = false;
        await using var c = new NpgsqlConnection(b.ConnectionString);
        await c.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, c) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<(int Code, string Output)> RunAsync(string tool, string[] args, TimeSpan timeout, bool withConnection = true, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (withConnection)
        {
            var b = Conn;
            psi.Environment["PGHOST"] = b.Host;
            psi.Environment["PGPORT"] = b.Port.ToString();
            psi.Environment["PGUSER"] = b.Username;
            psi.Environment["PGPASSWORD"] = b.Password ?? "";
        }
        Process p;
        try { p = Process.Start(psi)!; }
        catch (Exception ex) { return (-1, $"{tool} çalıştırılamadı: {ex.Message}"); }
        using var _ = p;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { /* yoksay */ }
            return (-1, $"{tool} zaman aşımına uğradı.");
        }
        var output = await outTask + await errTask;
        return (p.ExitCode, output);
    }

    /// <summary>Aynı saniyede iki yedek alınırsa ad çakışmasın diye bir sonraki boş saniye kullanılır.</summary>
    private (string Name, string Path) UniqueName(string kind)
    {
        var t = DateTime.UtcNow;
        for (var i = 0; ; i++)
        {
            var name = BackupLogic.NewName(t.AddSeconds(i), kind);
            var path = Path.Combine(Directory, name);
            if (!File.Exists(path) && !File.Exists(path + ".tmp")) return (name, path);
        }
    }

    private static string Short(string s) => s.Length > 4000 ? s[..4000] : s;

    private static void TryDelete(string path) { try { File.Delete(path); } catch { /* yoksay */ } }
}

/// <summary>[KABUL] Otomatik yedek zamanlayıcısı: dakikada bir ayarlara bakar, zamanı gelmişse yedek alır ve eskileri temizler.</summary>
public class BackupScheduler : BackgroundService
{
    private readonly BackupService _backups;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BackupScheduler> _log;

    public BackupScheduler(BackupService backups, IServiceScopeFactory scopes, ILogger<BackupScheduler> log)
    {
        _backups = backups;
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);   // açılışta veritabanı hazırlığı bitsin
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await _backups.UnavailableReasonAsync() == null)
                {
                    int interval, retention; string time;
                    using (var scope = _scopes.CreateScope())
                    {
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        var s = await db.SystemSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(stoppingToken);
                        interval = s?.BackupIntervalHours ?? 24; time = s?.BackupTime ?? "02:30"; retention = s?.BackupRetentionDays ?? 14;
                    }
                    if (BackupLogic.IsDue(DateTime.UtcNow, interval, time, _backups.LastAutoBackupUtc()))
                    {
                        await _backups.CreateAsync("oto", stoppingToken);
                        _backups.Cleanup(retention);
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log.LogError(ex, "Otomatik yedek alınamadı"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
