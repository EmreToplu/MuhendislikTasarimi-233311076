namespace SinavDegerlendirme.Api.Logic;

/// <summary>[YZ] Kullanılabilecek Gemini modelleri (kodda sabit): JSON çıktı ve PDF/metin girdisi destekleyen metin modelleri.</summary>
public record GeminiModelInfo(string Id, string Name, string Note);

public record ModelOrderItem(string Model, bool Enabled);

public static class GeminiModelCatalog
{
    public const int MaxRetryDelaySeconds = 60;

    public static readonly IReadOnlyList<GeminiModelInfo> All = new GeminiModelInfo[]
    {
        new("gemini-3.8-flash", "Gemini 3.8 Flash", "En yeni Flash, önerilen ana model"),
        new("gemini-3.7-flash", "Gemini 3.7 Flash", "Önceki nesil Flash"),
        new("gemini-3.6-flash", "Gemini 3.6 Flash", "Hız ve doğruluk dengesi"),
        new("gemini-3.5-flash", "Gemini 3.5 Flash", "Eski Flash"),
        new("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite", "En hızlı ve en ucuz"),
        new("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite", "Hafif, düşük maliyetli"),
        new("gemini-3.1-pro-preview", "Gemini 3.1 Pro (önizleme)", "Daha güçlü ama yavaş; ücretsiz kota düşük"),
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
