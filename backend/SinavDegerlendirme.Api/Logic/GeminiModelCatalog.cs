namespace SinavDegerlendirme.Api.Logic;

/// <summary>[YZ] Kullanılabilecek Gemini modelleri (kodda sabit): JSON çıktı ve PDF/metin girdisi destekleyen metin modelleri.</summary>
public record GeminiModelInfo(string Id, string Name, string Note);

public record ModelOrderItem(string Model, bool Enabled);

public static class GeminiModelCatalog
{
    public const int MaxRetryDelaySeconds = 60;

    /// <summary>
    /// Gemini API'nin (AI Studio anahtarı) metin üreten, generateContent ile kullanılan modelleri; kaynak: ai.google.dev / AI Studio
    /// "Models" ve "Latest Gemini models" sayfaları, 13.12.2026. Ses, görsel, video, TTS, Live, gömme ve ajan modelleri alınmadı.
    /// "Gemini 3.7 Flash" ve "Gemini 3.5 Flash" yalnızca Vertex AI belgelerinde geçiyor, Gemini API listesinde yok; çıkarıldı.
    /// </summary>
    public static readonly IReadOnlyList<GeminiModelInfo> All = new GeminiModelInfo[]
    {
        new("gemini-4-hydrogen", "Gemini 4 Hydrogen", "Gemini 4, hızlı genel amaçlı; Google'ın varsayılan önerisi, ücretsiz katmanı var"),
        new("gemini-4-neon", "Gemini 4 Neon", "Gemini 4, güçlü akıl yürütme, orta hız"),
        new("gemini-4-carbon", "Gemini 4 Carbon", "Gemini 4'ün en güçlüsü; yavaş ve pahalı, ücretli hesap ister"),
        new("gemini-4-argon", "Gemini 4 Argon (kullanımdan kalkıyor)", "Google kullanımdan kaldırdı (deprecated); yerine Gemini 4 Carbon önerilir"),
        new("gemini-3.8-flash", "Gemini 3.8 Flash", "Gemini 3 ailesinin en yeni Flash modeli"),
        new("gemini-3.6-flash", "Gemini 3.6 Flash", "Kararlı, hız ve doğruluk dengesi"),
        new("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite", "En hızlı ve en ucuz; yoğun kullanım için"),
        new("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite", "Hafif, düşük maliyetli"),
        new("gemini-3.1-pro-preview", "Gemini 3.1 Pro (önizleme)", "Güçlü ama yavaş; ücretsiz kota düşük"),
        new("gemini-3-flash-preview", "Gemini 3 Flash (önizleme)", "Önceki nesil Flash"),
        new("gemini-2.5-pro", "Gemini 2.5 Pro", "Eski nesil; yalnızca daha önce kullanmış hesaplara açık"),
        new("gemini-2.5-flash", "Gemini 2.5 Flash", "Eski nesil; yalnızca daha önce kullanmış hesaplara açık"),
        new("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite", "Eski nesil; yalnızca daha önce kullanmış hesaplara açık"),
    };

    public static GeminiModelInfo? Find(string? id) =>
        All.FirstOrDefault(m => string.Equals(m.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Katalogdaki ad; katalogda yoksa kimlikten türetilen ad.</summary>
    public static string NameOf(string id) => Find(id)?.Name ?? Services.GeminiService.DisplayName(id);

    /// <summary>Kaydetme doğrulaması. Hata yoksa null, varsa Türkçe ileti.</summary>
    public static string? Validate(IReadOnlyList<ModelOrderItem>? order, int retryDelaySeconds)
    {
        if (retryDelaySeconds < 0 || retryDelaySeconds > MaxRetryDelaySeconds)
            return $"Hata sonrası bekleme 0 ile {MaxRetryDelaySeconds} saniye arasında olmalıdır.";
        if (order == null || order.Count == 0) return "Model listesi boş olamaz.";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in order)
        {
            var info = Find(o.Model);
            if (info == null) return $"Tanımsız model: {o.Model}";
            if (!seen.Add(info.Id)) return $"{info.Name} listede birden fazla kez var.";
        }
        if (!order.Any(o => o.Enabled)) return "En az bir model açık olmalıdır.";
        return null;
    }
}
