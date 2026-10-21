using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Google Gemini ayarları. Anahtar kodda tutulmaz:
///   • Docker ile çalışırken proje klasöründeki <c>.env</c> dosyasına <c>GEMINI_API_KEY=...</c> yazılır.
///   • Docker'sız çalışırken <c>appsettings.json → Gemini:ApiKey</c> ya da <c>Gemini__ApiKey</c> ortam değişkeni.
/// </summary>
public class GeminiOptions
{
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gemini-3.8-flash";
    public int TimeoutSeconds { get; set; } = 120;
    public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
}

/// <summary>Gemini'ye tek istek gönderip yapılandırılmış (JSON) yanıt alan küçük istemci.</summary>
public class GeminiService
{
    private readonly HttpClient _http;
    private readonly GeminiOptions _opt;
    private readonly ILogger<GeminiService> _log;

    public GeminiService(HttpClient http, GeminiOptions opt, ILogger<GeminiService> log)
    {
        _http = http;
        _opt = opt;
        _log = log;
        _http.Timeout = TimeSpan.FromSeconds(Math.Max(10, opt.TimeoutSeconds));
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_opt.ApiKey);
    public string Model => _opt.Model;

    private static ApiException Fail(int status, string code, string message, string? detail = null) =>
        new(status, message) { Code = code, Detail = detail };

    /// <summary>
    /// Tek istek: <paramref name="prompt"/> + JSON şeması → modelin döndürdüğü JSON (ayrıştırılmış).
    /// Tüm hata durumları kullanıcıya gösterilecek Türkçe mesajla <see cref="ApiException"/> olarak fırlatılır.
    /// </summary>
    public async Task<JsonNode> GenerateJsonAsync(string prompt, JsonObject responseSchema, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw Fail(503, "GEMINI_KEY_MISSING",
                "Gemini API anahtarı tanımlı değil. Proje klasöründeki .env dosyasına GEMINI_API_KEY=... satırını ekleyip guncelle.bat ile sistemi yeniden başlatın.");

        // Gemini 3+ modellerinde temperature kaldırıldı, thinkingBudget yerine thinkingLevel geldi.
        // Google bir alanı reddederse (HTTP 400) daha sade biçimlerle en fazla 2 kez yeniden denenir.
        HttpResponseMessage? res = null;
        string raw = "";
        for (int variant = 0; variant < 3; variant++)
        {
            res?.Dispose();
            (res, raw) = await SendAsync(prompt, responseSchema, variant, ct);
            if ((int)res.StatusCode != 400 || IsKeyError(raw) || variant == 2) break;
            _log.LogWarning("Gemini isteği biçim {Variant} ile reddedildi, sade biçimle yeniden deneniyor: {Raw}", variant, Trim(raw));
        }

        using (res!)
        {
            if (!res!.IsSuccessStatusCode)
                throw HttpFailure(res.StatusCode, raw);

            try
            {
                return ParseSuccess(raw);
            }
            catch (ApiException) { throw; }
            catch (Exception ex)
            {
                _log.LogError(ex, "Gemini yanıtı işlenemedi");
                throw Fail(502, "GEMINI_BAD_RESPONSE", "Gemini'den beklenmeyen biçimde bir yanıt geldi.", Trim(ex.Message + " | " + raw));
            }
        }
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

    private bool IsGemini3OrNewer =>
        System.Text.RegularExpressions.Regex.Match(_opt.Model, @"gemini-(\d+)") is { Success: true } m && int.Parse(m.Groups[1].Value) >= 3;

    private static bool IsKeyError(string raw) =>
        raw.Contains("API_KEY_INVALID", StringComparison.Ordinal) || raw.Contains("API key not valid", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// İstek gövdesi. variant 0: modele uygun tam ayarlar; 1: yalnızca JSON + responseSchema;
    /// 2: JSON Şeması (responseJsonSchema, küçük harfli türler).
    /// </summary>
    private JsonObject BuildBody(string prompt, JsonObject schema, int variant)
    {
        var cfg = new JsonObject { ["responseMimeType"] = "application/json" };
        if (variant == 2) cfg["responseJsonSchema"] = ToJsonSchema(schema.DeepClone());
        else cfg["responseSchema"] = schema.DeepClone();
        if (variant == 0)
        {
            cfg["maxOutputTokens"] = 32768;
            if (IsGemini3OrNewer) cfg["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
            else
            {
                cfg["temperature"] = 0.2;
                cfg["thinkingConfig"] = new JsonObject { ["thinkingBudget"] = 2048 };
            }
        }
        return new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }),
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
                if (key == "type" && o[key] is JsonValue v && v.TryGetValue<string>(out var t)) o[key] = t.ToLowerInvariant();
                else ToJsonSchema(o[key]);
            }
        }
        else if (n is JsonArray a) foreach (var x in a) ToJsonSchema(x);
        return n;
    }

    private async Task<(HttpResponseMessage Res, string Raw)> SendAsync(string prompt, JsonObject schema, int variant, CancellationToken ct)
    {
        var url = $"{_opt.Endpoint.TrimEnd('/')}/models/{Uri.EscapeDataString(_opt.Model)}:generateContent";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(BuildBody(prompt, schema, variant).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", _opt.ApiKey.Trim());

        HttpResponseMessage res;
        var started = DateTime.UtcNow;
        try
        {
            res = await _http.SendAsync(req, ct);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Fail(504, "GEMINI_TIMEOUT",
                $"Gemini {_opt.TimeoutSeconds} saniye içinde yanıt vermedi. Biraz sonra tekrar deneyin.", ex.Message);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(502, "GEMINI_NETWORK",
                "Gemini sunucusuna bağlanılamadı. İnternet bağlantısını ve güvenlik duvarını kontrol edin.", ex.Message);
        }
        var raw = await res.Content.ReadAsStringAsync(ct);
        _log.LogInformation("Gemini yanıtı {Status} (model {Model}, biçim {Variant}, {Ms} ms, {Len} karakter)", (int)res.StatusCode,
            _opt.Model, variant, (int)(DateTime.UtcNow - started).TotalMilliseconds, raw.Length);
        return (res, raw);
    }

    private ApiException HttpFailure(HttpStatusCode status, string raw)
    {
        string? apiMsg = null, apiStatus = null, reason = null;
        try
        {
            var err = JsonNode.Parse(raw)?["error"];
            apiMsg = err?["message"]?.GetValue<string>();
            apiStatus = err?["status"]?.GetValue<string>();
            reason = err?["details"]?.AsArray().Select(d => d?["reason"]?.GetValue<string>()).FirstOrDefault(r => r != null);
        }
        catch (Exception) { /* ham metin ayrıntıya yazılır */ }

        var detail = Trim($"HTTP {(int)status} {apiStatus} {reason} — {apiMsg ?? raw}");
        _log.LogWarning("Gemini hatası: {Detail}", detail);

        if (reason == "API_KEY_INVALID" || (apiMsg?.Contains("API key not valid", StringComparison.OrdinalIgnoreCase) ?? false))
            return Fail(401, "GEMINI_KEY_INVALID", "Gemini API anahtarı geçersiz. .env dosyasındaki GEMINI_API_KEY değerini kontrol edin.", detail);

        return (int)status switch
        {
            400 => Fail(400, "GEMINI_BAD_REQUEST", "Gemini isteği reddetti (geçersiz istek).", detail),
            401 or 403 => Fail(403, "GEMINI_FORBIDDEN",
                "Gemini erişimi reddedildi. Anahtarın Generative Language API için yetkili olduğundan emin olun.", detail),
            404 => Fail(502, "GEMINI_MODEL_NOT_FOUND",
                $"Gemini modeli bulunamadı ya da artık kullanılamıyor ({_opt.Model}). .env dosyasına GEMINI_MODEL=... satırıyla güncel model adını yazıp guncelle.bat ile yeniden başlatın.", detail),
            429 => Fail(429, "GEMINI_QUOTA", "Gemini kotası doldu ya da çok sık istek gönderildi. Bir süre bekleyip tekrar deneyin.", detail),
            >= 500 => Fail(502, "GEMINI_SERVER", "Gemini sunucusunda geçici bir hata oluştu. Biraz sonra tekrar deneyin.", detail),
            _ => Fail(502, "GEMINI_ERROR", $"Gemini isteği başarısız oldu (HTTP {(int)status}).", detail),
        };
    }

    private static string Trim(string s) => s.Length <= 1500 ? s : s[..1500] + " …";
}
