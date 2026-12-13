using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Google Gemini ayarları. Anahtar kodda tutulmaz:
///   • Docker ile çalışırken proje klasöründeki <c>.env</c> dosyasına <c>GEMINI_API_KEY=...</c> yazılır.
///   • Docker'sız çalışırken <c>appsettings.json → Gemini:ApiKey</c> ya da <c>Gemini__ApiKey</c> ortam değişkeni.
/// </summary>
public class GeminiOptions
{
    public string ApiKey { get; set; } = "";
    /// <summary>Ana model (sıranın ilki).</summary>
    public string Model { get; set; } = "gemini-3.8-flash";
    /// <summary>Yedek modeller, sırasıyla, virgülle ayrılmış (.env → GEMINI_FALLBACK_MODELS).</summary>
    public string FallbackModels { get; set; } = "gemini-3.6-flash,gemini-3.5-flash-lite";
    /// <summary>Tek bir denemenin en uzun süresi.</summary>
    public int TimeoutSeconds { get; set; } = 90;
    /// <summary>Yoğunluk / zaman aşımında aynı modeli yeniden denemeden önce bekleme.</summary>
    public int RetryDelaySeconds { get; set; } = 8;
    /// <summary>Tüm denemelerin toplam süre sınırı (Nginx 300 sn'de keser).</summary>
    public int TotalBudgetSeconds { get; set; } = 240;
    /// <summary>
    /// [YZ] Anahtar başına dakikadaki en fazla istek (Google'ın RPM sınırı). Sınır dolunca istek, yer açılana kadar bekletilir; böylece 429
    /// almadan sırayla gönderilir. 0 = sınırsız (birim testleri). appsettings.json → 5; .env → GEMINI_RPM.
    /// </summary>
    public int RequestsPerMinute { get; set; } = 0;
    public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
}

/// <summary>Gemini yanıtı: JSON, yanıtı veren model ve kullanıcıya gösterilecek deneme notları.</summary>
/// <param name="ApiKey">Yanıtı veren anahtar ("Ana anahtar …abcd").</param>
public record GeminiResult(JsonNode Json, string Model, string ModelName, List<string> Notes, string? ModelVersion = null, string? ApiKey = null);

/// <summary>
/// [YZ] İsteğe eklenen dosya (ör. PDF ya da soru şekli) — Gemini'ye inline_data olarak gönderilir. Label verilirse görselin hemen önüne
/// metin olarak yazılır ("Şekil 3: master_question_id=12"), böylece model hangi görselin hangi soruya ait olduğunu bilir.
/// </summary>
public record GeminiAttachment(string MimeType, byte[] Data, string? Label = null);

/// <summary>
/// [YZ] 13.12.2026: Bir işin (ör. öğrenme çıktısı eşleştirmesi) gönderebileceği en fazla istek. Parçalar, yeniden denemeler, yedek modeller
/// ve Google'ın biçim reddinden sonraki sade denemeler dahil her HTTP isteği sayılır. Aynı işin eşzamanlı çağrıları aynı bütçeyi paylaşır.
/// </summary>
public sealed class AiRequestBudget
{
    /// <summary>Kullanılan anahtarın dakikalık sınırı 5 olduğundan bir iş en fazla 5 istekte bitmelidir.</summary>
    public const int DefaultMax = 5;
    private int _used;
    public AiRequestBudget(int max = DefaultMax) => Max = Math.Max(1, max);
    public int Max { get; }
    public int Used => Volatile.Read(ref _used);
    public int Remaining => Math.Max(0, Max - Used);
    /// <summary>Bir istek hakkı alır; hak kalmadıysa false.</summary>
    public bool TryTake()
    {
        while (true)
        {
            var u = Volatile.Read(ref _used);
            if (u >= Max) return false;
            if (Interlocked.CompareExchange(ref _used, u + 1, u) == u) return true;
        }
    }
}

/// <summary>
/// [YZ] Anahtar başına dakikalık istek sınırı (kayan 60 sn pencere). Süreç içinde ortaktır: aynı anahtarla aynı anda çalışan işler de sıraya girer.
/// Anahtarın kendisi saklanmaz; SHA-256 özetinin başı kullanılır.
/// </summary>
public static class AiRateGate
{
    private static readonly Dictionary<string, Queue<DateTime>> Windows = new();
    private static readonly object Sync = new();

    public static string KeyId(string apiKey)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(apiKey.Trim())))[..16];

    /// <summary>Yer açılana kadar bekler ve bir yer ayırır. Bekleme <paramref name="maxWait"/>'i aşacaksa false (yer ayrılmaz).</summary>
    public static async Task<bool> ReserveAsync(string keyId, int perMinute, TimeSpan maxWait, CancellationToken ct = default, TimeSpan? window = null)
    {
        if (perMinute <= 0) return true;
        var win = window ?? TimeSpan.FromMinutes(1);
        var deadline = DateTime.UtcNow + maxWait;
        while (true)
        {
            TimeSpan wait;
            lock (Sync)
            {
                var now = DateTime.UtcNow;
                if (!Windows.TryGetValue(keyId, out var q)) Windows[keyId] = q = new Queue<DateTime>();
                while (q.Count > 0 && now - q.Peek() >= win) q.Dequeue();
                if (q.Count < perMinute) { q.Enqueue(now); return true; }
                wait = q.Peek() + win - now + TimeSpan.FromMilliseconds(50);
            }
            if (DateTime.UtcNow + wait > deadline) return false;
            await Task.Delay(wait, ct);
        }
    }

    /// <summary>Testler için: pencereyi temizler.</summary>
    public static void Reset() { lock (Sync) Windows.Clear(); }
}

/// <summary>
/// Gemini'ye yapılandırılmış (JSON) istek gönderen istemci. Model sırası: ana model → yedekler.
///  • Kota (429) ya da model kullanılamıyor (404 vb.) → beklemeden sıradaki modele geçilir.
///  • Yoğunluk (5xx), zaman aşımı, bağlantı hatası → RetryDelaySeconds bekleyip aynı model 1 kez daha denenir;
///    yine olmazsa sıradaki modele geçilir.
///  • Anahtarlar sırayla denenir (yönetim panelindeki sıra; en sonda .env anahtarı): bir anahtar geçersizse hemen, yetkisiz (403)
///    ya da kotası dolmuşsa (429) bütün modeller denendikten sonra sıradaki (yedek) anahtara geçilir. Hiçbir anahtar olmazsa hata.
/// </summary>
public class GeminiService
{
    private readonly HttpClient _http;
    private readonly GeminiOptions _opt;
    private readonly ILogger<GeminiService> _log;
    private readonly AiSupport? _support;   // [YZ] yapay zekâ açık/kapalı denetimi ve istek kaydı (testlerde null)
    private readonly IAiKeySource? _keys;   // [YZ] veritabanındaki anahtarlar, sıralı (testlerde null: yalnızca .env/appsettings anahtarı)
    private readonly IAiModelSource? _models;  // [YZ] Yönetim panelindeki model sırası (testlerde null: options sırası)
    // [YZ] Anahtar ve model kaynakları isteğin tek DbContext'ini kullanır; bir iş birden çok isteği eşzamanlı başlattığında
    // (ör. kitapçık başına bir istek) veritabanı okumaları bu kilitle sıraya girer. DbContext eşzamanlı sorguyu kabul etmez.
    private readonly SemaphoreSlim _dbGate = new(1, 1);
    private static readonly TimeZoneInfo Istanbul = FindTz("Europe/Istanbul", "Turkey Standard Time");

    public GeminiService(HttpClient http, GeminiOptions opt, ILogger<GeminiService> log, AiSupport? support = null, IAiKeySource? keys = null, IAiModelSource? models = null)
    {
        _http = http;
        _opt = opt;
        _log = log;
        _support = support;
        _keys = keys;
        _models = models;
        _http.Timeout = TimeSpan.FromSeconds(Math.Max(5, opt.TimeoutSeconds) + 10); // asıl sınır deneme başına CancelAfter ile
    }

    /// <summary>Kullanılabilir bir anahtar var mı: önce veritabanındaki (en son eklenen), yoksa .env/appsettings anahtarı.</summary>
    public async Task<bool> IsConfiguredAsync() => await ResolveKeyAsync() != null;

    private async Task<string?> ResolveKeyAsync() => (await ResolveKeysAsync()).FirstOrDefault()?.Key;

    /// <summary>Denenecek anahtarlar sırasıyla: panelde eklenenler (birincil önce), en sonda .env/appsettings anahtarı.</summary>
    private async Task<List<AiKeyEntry>> ResolveKeysAsync()
    {
        var list = new List<AiKeyEntry>();
        if (_keys != null)
            list.AddRange((await GatedAsync(_keys.GetKeysAsync)).Where(k => !string.IsNullOrWhiteSpace(k.Key)).Select(k => k with { Key = k.Key.Trim() }));
        if (!string.IsNullOrWhiteSpace(_opt.ApiKey) && list.All(k => k.Key != _opt.ApiKey.Trim()))
            list.Add(new AiKeyEntry(_opt.ApiKey.Trim(), ".env anahtarı", _opt.ApiKey.Trim().Length > 4 ? _opt.ApiKey.Trim()[^4..] : ""));
        return list;
    }

    /// <summary>Veritabanından okuyan kaynak çağrısı: aynı anda yalnızca biri çalışır (bkz. <see cref="_dbGate"/>).</summary>
    private async Task<T> GatedAsync<T>(Func<Task<T>> read)
    {
        await _dbGate.WaitAsync();
        try { return await read(); }
        finally { _dbGate.Release(); }
    }

    /// <summary>[YZ] Bu çağrıda denenen anahtar ve kayıtlarda görünen adı. Eşzamanlı çağrılar birbirinin anahtarını ezmesin diye alan değil, parametredir.</summary>
    private sealed record ActiveKey(string Key, string Name);

    /// <summary>Anahtarı değiştirmeyi gerektiren hata: anahtar geçersiz, yetkisiz ya da kota dolu.</summary>
    private static bool IsKeyLevel(string? code) => code is "GEMINI_KEY_INVALID" or "GEMINI_FORBIDDEN" or "GEMINI_QUOTA";

    public string Model => _opt.Model;

    /// <summary>Denenecek modeller sırasıyla (tekrarlar çıkarılır).</summary>
    public IReadOnlyList<string> Models =>
        new[] { _opt.Model }.Concat((_opt.FallbackModels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"gemini-3.6-flash" → "Gemini 3.6 Flash".</summary>
    public static string DisplayName(string model) =>
        string.Join(' ', model.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));

    private static ApiException Fail(int status, string code, string message, string? detail = null, int? retryAfter = null) =>
        new(status, message) { Code = code, Detail = detail, RetryAfterSeconds = retryAfter };

    private enum Next { Retry, NextModel, Stop }

    private static Next Classify(string? code) => code switch
    {
        // Zaman aşımında aynı model yine yavaş kalacağından beklemeden sıradaki modele geçilir
        "GEMINI_SERVER" or "GEMINI_NETWORK" or "GEMINI_EMPTY" => Next.Retry,
        "GEMINI_KEY_INVALID" or "GEMINI_KEY_MISSING" or "AI_REQUEST_LIMIT" or "AI_RATE_WAIT" => Next.Stop,
        _ => Next.NextModel,   // kota, model yok, geçersiz istek, yarım/bozuk yanıt, filtre…
    };

    private static string Reason(ApiException ex) => ex.Code switch
    {
        "GEMINI_QUOTA" when ex.Detail?.Contains("PerDay", StringComparison.OrdinalIgnoreCase) == true
                         || ex.Detail?.Contains("per day", StringComparison.OrdinalIgnoreCase) == true
                         || (ex.RetryAfterSeconds ?? 0) > 120 => "günlük ücretsiz hakkı dolmuş",
        "GEMINI_QUOTA" => "dakikalık istek sınırına takıldı",
        "GEMINI_SERVER" => "yoğun (Google geçici olarak yanıt vermedi)",
        "GEMINI_TIMEOUT" => "zamanında yanıt vermedi",
        "GEMINI_NETWORK" => "bağlantı kurulamadı",
        "GEMINI_MODEL_NOT_FOUND" => "bu model kullanılamıyor",
        "GEMINI_TRUNCATED" => "yanıtı yarım kaldı",
        "GEMINI_BAD_JSON" or "GEMINI_BAD_RESPONSE" or "GEMINI_BAD_SHAPE" => "geçersiz yanıt verdi",
        "GEMINI_INCOMPLETE" => "soruların çoğunu döndürmedi",
        "GEMINI_EMPTY" => "boş yanıt verdi",
        "GEMINI_BLOCKED" => "isteği filtreye takıldı",
        _ => ex.Message,
    };

    /// <summary>
    /// <paramref name="prompt"/> + JSON şeması → JSON yanıt. Model sırasını ve yeniden deneme kuralını uygular.
    /// Hiçbir model yanıt veremezse tüm denemeleri özetleyen <see cref="ApiException"/> fırlatılır.
    /// <paramref name="validate"/> verilirse yanıt ona da uymalıdır (uymazsa sıradaki model denenir).
    /// </summary>
    public async Task<GeminiResult> GenerateJsonAsync(string prompt, JsonObject responseSchema,
        Func<JsonNode, JsonNode>? validate = null, CancellationToken ct = default, int? budgetSeconds = null,
        string feature = "genel", IEnumerable<string>? studentNames = null, IReadOnlyList<GeminiAttachment>? attachments = null,
        AiRequestBudget? requests = null)
    {
        // [YZ] İstek bütçesi: verilmezse bu çağrı tek başına bir iştir (en fazla AiRequestBudget.DefaultMax istek)
        requests ??= new AiRequestBudget();
        // [YZ] Yönetici YZ'yi kapattıysa hiçbir istek gitmez
        if (_support != null) await _support.EnsureEnabledAsync();
        // [YZ] Gizlilik: istemden öğrenci numarası ve (verilirse) sınıf listesindeki adlar temizlenir
        prompt = Anonymizer.Clean(prompt, studentNames);

        var keys = await ResolveKeysAsync();
        if (keys.Count == 0)
            throw Fail(503, "GEMINI_KEY_MISSING",
                "Gemini API anahtarı tanımlı değil. Yapay Zekâ sekmesinden bir anahtar ekleyin (ya da proje klasöründeki .env dosyasına GEMINI_API_KEY=... yazın).");

        // [YZ] Sıra ve bekleme süresi her istekte veritabanından çözülür; ayar yoksa options kullanılır
        IReadOnlyList<string> models = (_models == null ? null : await GatedAsync(_models.GetModelOrderAsync)) ?? Models;
        var retryDelay = Math.Clamp((_models == null ? null : await GatedAsync(_models.GetRetryDelayAsync)) ?? _opt.RetryDelaySeconds, 0, 60);
        if (models.Count == 0)
            throw Fail(503, "GEMINI_NO_MODEL",
                "Etkin yapay zekâ modeli yok. Sistem yöneticisi yönetim panelindeki Yapay zekâ > Anahtarlar ve model sırası sayfasından en az bir model açmalıdır.");
        var started = DateTime.UtcNow;
        var notes = new List<string>();
        var failures = new List<(string Model, ApiException Ex)>();
        var budget = Math.Min(budgetSeconds ?? _opt.TotalBudgetSeconds, _opt.TotalBudgetSeconds);
        double Left() => budget - (DateTime.UtcNow - started).TotalSeconds;

        for (var k = 0; k < keys.Count; k++)
        {
        var active = new ActiveKey(keys[k].Key,
            keys.Count > 1 ? (k == 0 ? "Birincil anahtar" : $"{k}. yedek anahtar") + $" ({keys[k].Display})" : keys[k].Display);
        var keyFailures = new List<ApiException>();
        var keyDead = false;   // anahtar geçersiz: diğer modelleri bu anahtarla denemeye gerek yok
        foreach (var model in models)
        {
            if (keyDead) break;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (Left() < 10) break;
                try
                {
                    // Deneme süresi, kalan toplam süreyi aşmasın
                    var limit = TimeSpan.FromSeconds(Math.Max(10, Math.Min(_opt.TimeoutSeconds, Left())));
                    var (json, version) = await TryModelAsync(model, prompt, responseSchema, limit, ct, feature, attachments, requests, Left, active);
                    if (validate != null) json = validate(json);
                    if (failures.Count > 0)
                        _log.LogInformation("Gemini: {Model} ile yanıt alındı ({Count} başarısız denemeden sonra)", model, failures.Count);
                    return new GeminiResult(json, model, DisplayName(model), notes, version, keys[k].Display);
                }
                catch (ApiException ex)
                {
                    failures.Add((model, ex));
                    keyFailures.Add(ex);
                    var next = Classify(ex.Code);
                    var name = DisplayName(model);
                    // [YZ] İstek bütçesi ya da dakikalık sınır bitti: başka model/anahtar denenmez (yeni istek demektir)
                    if (ex.Code is "AI_REQUEST_LIMIT" or "AI_RATE_WAIT")
                    {
                        var prev = failures.Count > 1 ? failures[^2].Ex : null;
                        throw new ApiException(ex.StatusCode, prev == null ? ex.Message : $"{ex.Message} Son hata: {prev.Message}")
                            { Code = ex.Code, Detail = string.Join("\n", notes), RetryAfterSeconds = ex.RetryAfterSeconds };
                    }
                    // [YZ] Dakikalık sınır (429, kısa bekleme): yedek modele geçmek yerine söylenen süre kadar bekleyip aynı model bir kez daha denenir
                    if (ex.Code == "GEMINI_QUOTA" && attempt == 0 && ex.RetryAfterSeconds is int ra && ra <= 65 && Left() > ra + 20)
                    {
                        notes.Add($"{name} dakikalık istek sınırına takıldı; {ra} sn beklenip yeniden denendi.");
                        _log.LogWarning("Gemini {Model}: dakikalık sınır; {Delay} sn sonra yeniden deneniyor", model, ra);
                        await Task.Delay(TimeSpan.FromSeconds(ra), ct);
                        continue;
                    }
                    if (next == Next.Stop)
                    {
                        if (k == keys.Count - 1) throw ex;
                        keyDead = true;
                        break;
                    }
                    if (next == Next.Retry && attempt == 0 && Left() > retryDelay + 15)
                    {
                        notes.Add($"{name} {Reason(ex)}; {retryDelay} sn sonra yeniden denendi.");
                        _log.LogWarning("Gemini {Model}: {Code}; {Delay} sn sonra yeniden deneniyor", model, ex.Code, retryDelay);
                        await Task.Delay(TimeSpan.FromSeconds(retryDelay), ct);
                        continue;
                    }
                    var isLast = model == models[^1];
                    var why = attempt == 1 && next == Next.Retry ? "yeniden denemede de yanıt vermedi" : Reason(ex);
                    notes.Add($"{name} {why}" + (isLast ? "." : attempt == 1 ? "; yedek modele geçildi." : "; sıradaki modele geçildi."));
                    _log.LogWarning("Gemini {Model}: {Code}; sıradaki modele geçiliyor | {Detail}", model, ex.Code, Trim(ex.Detail ?? ex.Message));
                    break;
                }
            }
            if (Left() < 10) break;
        }
        // Bu anahtarla hiçbir model yanıt vermedi. Sorun anahtardaysa (geçersiz, yetkisiz, kota) sıradaki anahtar denenir.
        var hasNext = k < keys.Count - 1 && Left() >= 10;
        if (!hasNext || !keyFailures.Any(e => IsKeyLevel(e.Code))) break;
        var keyWhy = keyFailures.Any(e => e.Code == "GEMINI_KEY_INVALID") ? "geçersiz"
            : keyFailures.Any(e => e.Code == "GEMINI_FORBIDDEN") ? "yetkisiz (izin ya da faturalandırma sorunu)"
            : "kotası dolmuş";
        notes.Add($"{active.Name} {keyWhy}; {keys[k + 1].Display} yedek anahtarına geçildi.");
        _log.LogWarning("Gemini: {Key} {Why}; yedek anahtara geçiliyor", keys[k].Display, keyWhy);
        }

        throw AllFailed(failures, notes, Left() < 10);
    }

    private ApiException AllFailed(List<(string Model, ApiException Ex)> failures, List<string> notes, bool outOfTime)
    {
        var detail = Trim(string.Join("\n", failures.Select(f => $"{f.Model}: {f.Ex.Code} — {f.Ex.Detail ?? f.Ex.Message}")));
        if (failures.Count == 0)
            return Fail(504, "GEMINI_TIMEOUT", "Gemini'den süre sınırı içinde yanıt alınamadı.", detail);

        var tried = string.Join(", ", failures.Select(f => DisplayName(f.Model)).Distinct());
        if (failures.All(f => f.Ex.Code == "GEMINI_QUOTA"))
        {
            var wait = failures.Select(f => f.Ex.RetryAfterSeconds).Where(x => x > 0).DefaultIfEmpty(null).Min();
            string when = "";
            if (wait is int w)
            {
                var at = ToIstanbul(DateTime.UtcNow.AddSeconds(w));
                var day = at.Date == ToIstanbul(DateTime.UtcNow).Date ? "bugün" : "yarın";
                when = $" En erken yaklaşık {Duration(w)} sonra ({day} saat {at:HH:mm} civarı) yenilenecek.";
            }
            return Fail(429, "GEMINI_QUOTA", $"Tüm modellerin ({tried}) ücretsiz kullanım hakkı doldu.{when}", detail,
                wait);
        }
        var last = failures[^1].Ex;
        var msg = outOfTime
            ? $"Gemini'den süre sınırı içinde yanıt alınamadı ({tried} denendi). Biraz sonra tekrar deneyin."
            : $"Hiçbir modelden yanıt alınamadı ({tried} denendi). Son hata: {last.Message}";
        return new ApiException(last.StatusCode, msg) { Code = last.Code, Detail = string.Join("\n", notes) + "\n\n" + detail };
    }

    private static string Duration(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours} saat {t.Minutes} dakika";
        if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes} dakika";
        return $"{Math.Max(1, t.Seconds)} saniye";
    }

    private static DateTime ToIstanbul(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Istanbul);

    private static TimeZoneInfo FindTz(params string[] ids)
    {
        foreach (var id in ids)
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* sonraki */ }
        return TimeZoneInfo.CreateCustomTimeZone("TR", TimeSpan.FromHours(3), "TR", "TR");
    }

    /// <summary>Tek modelle istek; Google bir alanı reddederse (400) daha sade biçimlerle en fazla 2 kez yeniden dener.</summary>
    /// <summary>[YZ] Her deneme (model başına) AiRequestLog'a yazılır: model, yanıttaki modelVersion, boyutlar, sonuç.</summary>
    private async Task<(JsonNode Json, string? Version)> TryModelAsync(string model, string prompt, JsonObject schema, TimeSpan limit,
        CancellationToken ct, string feature, IReadOnlyList<GeminiAttachment>? attachments, AiRequestBudget requests, Func<double> left, ActiveKey key)
    {
        HttpResponseMessage? res = null;
        string raw = "";
        string? version = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            for (int variant = 0; variant < 3; variant++)
            {
                res?.Dispose();
                (res, raw) = await SendAsync(model, prompt, schema, variant, limit, ct, attachments, requests, left, key.Key);
                if ((int)res.StatusCode != 400 || IsKeyError(raw) || variant == 2) break;
                _log.LogWarning("Gemini {Model} isteği biçim {Variant} ile reddedildi, sade biçimle yeniden deneniyor: {Raw}", model, variant, Trim(raw));
            }

            using (res!)
            {
                version = ModelVersionOf(raw);
                if (!res!.IsSuccessStatusCode)
                    throw HttpFailure(model, res.StatusCode, raw);
                JsonNode json;
                try
                {
                    json = ParseSuccess(raw);
                }
                catch (ApiException) { throw; }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Gemini yanıtı işlenemedi");
                    throw Fail(502, "GEMINI_BAD_RESPONSE", "Gemini'den beklenmeyen biçimde bir yanıt geldi.", Trim(ex.Message + " | " + raw));
                }
                await LogCallAsync(feature, model, version, prompt.Length, raw.Length, true, null, sw.ElapsedMilliseconds, null, key.Name);
                return (json, version);
            }
        }
        catch (ApiException ex)
        {
            await LogCallAsync(feature, model, version, prompt.Length, raw.Length, false, ex.Code, sw.ElapsedMilliseconds, ex.Message + (ex.Detail != null ? " | " + ex.Detail : ""), key.Name);
            throw;
        }
    }

    private Task LogCallAsync(string feature, string model, string? version, int promptChars, int responseChars, bool ok, string? code,
        long durationMs, string? errorMessage, string keyName) =>
        _support?.LogAsync(feature, model, version, promptChars, responseChars, ok, code, durationMs, errorMessage, keyName) ?? Task.CompletedTask;

    /// <summary>Yanıttaki "modelVersion" alanı (ör. "gemini-3.8-flash-001").</summary>
    private static string? ModelVersionOf(string raw)
    {
        try { return (JsonNode.Parse(raw)?["modelVersion"] as JsonValue)?.GetValue<string>(); }
        catch (Exception) { return null; }
    }

    private static JsonNode ParseSuccess(string raw)
    {
        {
            JsonNode? root;
            try { root = JsonNode.Parse(raw); }
            catch (JsonException ex) { throw Fail(502, "GEMINI_BAD_RESPONSE", "Gemini'den okunamayan bir yanıt geldi.", Trim(ex.Message + " | " + raw)); }

            var block = root?["promptFeedback"]?["blockReason"]?.GetValue<string>();
            if (block != null)
                throw Fail(422, "GEMINI_BLOCKED", $"Gemini isteği güvenlik filtresi nedeniyle reddetti ({block}).", Trim(raw));

            var cands = root?["candidates"] as JsonArray;
            var cand = cands is { Count: > 0 } ? cands[0] : null;
            if (cand == null)
                throw Fail(502, "GEMINI_EMPTY", "Gemini boş yanıt döndürdü. Tekrar deneyin.", Trim(raw));

            var finish = cand["finishReason"]?.GetValue<string>();
            var text = string.Concat((cand["content"]?["parts"]?.AsArray() ?? new JsonArray())
                .Select(p => (p?["thought"] as JsonValue)?.TryGetValue<bool>(out var th) == true && th ? "" : (p?["text"] as JsonValue)?.TryGetValue<string>(out var tx) == true ? tx : ""));

            if (finish is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "SPII" or "RECITATION")
                throw Fail(422, "GEMINI_BLOCKED", $"Gemini yanıtı filtreye takıldı ({finish}).", Trim(raw));
            if (finish == "MAX_TOKENS")
                throw Fail(502, "GEMINI_TRUNCATED",
                    "Gemini yanıtı uzunluk sınırına takılıp yarım kaldı. Soru sayısı çok fazlaysa dosyayı bölerek deneyin.", Trim(text));
            if (string.IsNullOrWhiteSpace(text))
                throw Fail(502, "GEMINI_EMPTY", $"Gemini boş yanıt döndürdü (finishReason: {finish ?? "yok"}).", Trim(raw));

            try
            {
                return JsonNode.Parse(text) ?? throw new JsonException("null");
            }
            catch (JsonException ex)
            {
                throw Fail(502, "GEMINI_BAD_JSON", "Gemini'nin yanıtı geçerli JSON değil.", Trim(ex.Message + " | " + text));
            }
        }
    }

    private static bool IsGemini3OrNewer(string model) =>
        Regex.Match(model, @"gemini-(\d+)") is { Success: true } m && int.Parse(m.Groups[1].Value) >= 3;

    private static bool IsKeyError(string raw) =>
        raw.Contains("API_KEY_INVALID", StringComparison.Ordinal) || raw.Contains("API key not valid", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// İstek gövdesi. variant 0: modele uygun tam ayarlar; 1: yalnızca JSON + responseSchema;
    /// 2: JSON Şeması (responseJsonSchema, küçük harfli türler).
    /// </summary>
    private static JsonObject BuildBody(string model, string prompt, JsonObject schema, int variant, IReadOnlyList<GeminiAttachment>? attachments = null)
    {
        var cfg = new JsonObject { ["responseMimeType"] = "application/json" };
        if (variant == 2) cfg["responseJsonSchema"] = ToJsonSchema(schema.DeepClone());
        else cfg["responseSchema"] = schema.DeepClone();
        if (variant == 0)
        {
            cfg["maxOutputTokens"] = 32768;
            if (IsGemini3OrNewer(model)) cfg["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
            else
            {
                cfg["temperature"] = 0.2;
                cfg["thinkingConfig"] = new JsonObject { ["thinkingBudget"] = 2048 };
            }
        }
        var parts = new JsonArray();
        // [YZ] Ekler (ör. PDF) önce, istem metni sonra
        foreach (var a in attachments ?? Array.Empty<GeminiAttachment>())
        {
            if (!string.IsNullOrWhiteSpace(a.Label)) parts.Add(new JsonObject { ["text"] = a.Label });
            parts.Add(new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = a.MimeType, ["data"] = Convert.ToBase64String(a.Data) } });
        }
        parts.Add(new JsonObject { ["text"] = prompt });
        return new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = parts,
            }),
            ["generationConfig"] = cfg,
        };
    }

    /// <summary>OpenAPI biçimli şemayı (ARRAY/OBJECT…) standart JSON Şemasına (array/object…) çevirir.</summary>
    private static JsonNode? ToJsonSchema(JsonNode? n)
    {
        if (n is JsonObject o)
        {
            foreach (var key in o.Select(kv => kv.Key).ToList())
            {
                if (key == "propertyOrdering") { o.Remove(key); continue; }
                if (key == "type" && o[key] is JsonValue v && v.TryGetValue<string>(out var t))
                {
                    // [YZ] nullable: true → type: [tür, "null"]
                    if (o["nullable"] is JsonValue nv && nv.TryGetValue<bool>(out var nb) && nb)
                        o[key] = new JsonArray(t.ToLowerInvariant(), "null");
                    else o[key] = t.ToLowerInvariant();
                }
                else if (key == "nullable") o.Remove(key);
                else ToJsonSchema(o[key]);
            }
        }
        else if (n is JsonArray a) foreach (var x in a) ToJsonSchema(x);
        return n;
    }

    private async Task<(HttpResponseMessage Res, string Raw)> SendAsync(string model, string prompt, JsonObject schema, int variant, TimeSpan limit,
        CancellationToken ct, IReadOnlyList<GeminiAttachment>? attachments, AiRequestBudget requests, Func<double> left, string apiKey)
    {
        // [YZ] Bu işin istek hakkı ve anahtarın dakikalık sınırı (istek gönderilmeden önce)
        if (!requests.TryTake())
            throw Fail(429, "AI_REQUEST_LIMIT",
                $"Bu işlem için yapay zekâya en fazla {requests.Max} istek gönderilebilir ve sınıra ulaşıldı. Bir dakika bekleyip tekrar deneyin.");
        var rpm = _opt.RequestsPerMinute;
        var maxWait = TimeSpan.FromSeconds(Math.Max(0, left() - 20));
        if (!await AiRateGate.ReserveAsync(AiRateGate.KeyId(apiKey), rpm, maxWait, ct))
            throw Fail(429, "AI_RATE_WAIT",
                $"Anahtarın dakikalık istek sınırı ({rpm}) dolu ve süre sınırı içinde yer açılmadı. Bir dakika sonra tekrar deneyin.", retryAfter: 60);
        var url = $"{_opt.Endpoint.TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:generateContent";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(BuildBody(model, prompt, schema, variant, attachments).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", apiKey.Trim());

        HttpResponseMessage res;
        string raw;
        var started = DateTime.UtcNow;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        try
        {
            res = await _http.SendAsync(req, cts.Token);
            raw = await res.Content.ReadAsStringAsync(cts.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Fail(504, "GEMINI_TIMEOUT",
                $"Gemini {(int)limit.TotalSeconds} saniye içinde yanıt vermedi. Biraz sonra tekrar deneyin.", ex.Message);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(502, "GEMINI_NETWORK",
                "Gemini sunucusuna bağlanılamadı. İnternet bağlantısını ve güvenlik duvarını kontrol edin.", ex.Message);
        }
        _log.LogInformation("Gemini yanıtı {Status} (model {Model}, biçim {Variant}, {Ms} ms, {Len} karakter)", (int)res.StatusCode,
            model, variant, (int)(DateTime.UtcNow - started).TotalMilliseconds, raw.Length);
        return (res, raw);
    }

    private ApiException HttpFailure(string model, HttpStatusCode status, string raw)
    {
        string? apiMsg = null, apiStatus = null, reason = null;
        int? retryAfter = null;
        try
        {
            var err = JsonNode.Parse(raw)?["error"];
            apiMsg = err?["message"]?.GetValue<string>();
            apiStatus = err?["status"]?.GetValue<string>();
            var details = err?["details"] as JsonArray;
            reason = details?.Select(d => d?["reason"]?.GetValue<string>()).FirstOrDefault(r => r != null);
            // RetryInfo: "retryDelay": "71034s"
            var delay = details?.Select(d => (d?["retryDelay"] as JsonValue)?.GetValue<string>()).FirstOrDefault(x => x != null);
            if (delay != null && double.TryParse(delay.TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
                retryAfter = (int)Math.Ceiling(sec);
        }
        catch (Exception) { /* ham metin ayrıntıya yazılır */ }
        if (retryAfter == null && apiMsg != null)
        {
            // "Please retry in 19h43m54.8s" / "retry in 34.5s"
            var m = Regex.Match(apiMsg, @"retry in (?:(\d+)h)?(?:(\d+)m)?(?:([\d.]+)s)?", RegexOptions.IgnoreCase);
            if (m.Success && m.Length > 9)
            {
                double s = (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0)
                         + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) * 60 : 0)
                         + (m.Groups[3].Success ? double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
                if (s > 0) retryAfter = (int)Math.Ceiling(s);
            }
        }

        var detail = Trim($"HTTP {(int)status} {apiStatus} {reason} — {apiMsg ?? raw}");
        _log.LogWarning("Gemini hatası ({Model}): {Detail}", model, detail);

        if (reason == "API_KEY_INVALID" || (apiMsg?.Contains("API key not valid", StringComparison.OrdinalIgnoreCase) ?? false))
            return Fail(401, "GEMINI_KEY_INVALID", "Gemini API anahtarı geçersiz. .env dosyasındaki GEMINI_API_KEY değerini kontrol edin.", detail);

        return (int)status switch
        {
            400 => Fail(400, "GEMINI_BAD_REQUEST", "Gemini isteği reddetti (geçersiz istek).", detail),
            401 or 403 => Fail(403, "GEMINI_FORBIDDEN",
                "Gemini erişimi reddedildi. Anahtarın Generative Language API için yetkili olduğundan emin olun.", detail),
            404 => Fail(502, "GEMINI_MODEL_NOT_FOUND",
                $"Gemini modeli bulunamadı ya da artık kullanılamıyor ({model}). Sistem yöneticisi yönetim panelindeki Yapay zekâ > Anahtarlar ve model sırası sayfasından modeli kapatmalı ya da kaldırmalıdır.", detail),
            429 => Fail(429, "GEMINI_QUOTA", "Gemini kotası doldu ya da çok sık istek gönderildi. Bir süre bekleyip tekrar deneyin.", detail, retryAfter),
            >= 500 => Fail(502, "GEMINI_SERVER", "Gemini sunucusunda geçici bir hata oluştu (yoğunluk). Biraz sonra tekrar deneyin.", detail),
            _ => Fail(502, "GEMINI_ERROR", $"Gemini isteği başarısız oldu (HTTP {(int)status}).", detail),
        };
    }

    private static string Trim(string s) => s.Length <= 3000 ? s : s[..3000] + " …";
}
