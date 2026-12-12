using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>[YZ] GeminiService'in model sırasını ve bekleme süresini aldığı kaynak (testlerde sahtesi verilir).</summary>
public interface IAiModelSource
{
    /// <summary>Etkin modeller, öncelik sırasıyla (boş liste: hiç etkin model yok). Kayıt yoksa null: options sırası kullanılır.</summary>
    Task<IReadOnlyList<string>?> GetModelOrderAsync();
    /// <summary>Hata sonrası bekleme (sn); ayar yoksa null.</summary>
    Task<int?> GetRetryDelayAsync();
}

/// <summary>[YZ] Dekanlık panelinden ayarlanan model sırası (AiModelSettings) ve bekleme süresi (SystemSettings.AiRetryDelaySeconds).</summary>
public class AiModelStore : IAiModelSource
{
    private readonly AppDbContext _db;
    public AiModelStore(AppDbContext db) => _db = db;

    /// <summary>Tüm kayıtlar (kapalılar dahil), öncelik sırasıyla.</summary>
    public async Task<List<AiModelSetting>> ListAsync() =>
        await _db.AiModelSettings.AsNoTracking().OrderBy(m => m.Priority).ThenBy(m => m.Id).ToListAsync();

    public async Task<IReadOnlyList<string>?> GetModelOrderAsync()
    {
        var rows = await ListAsync();
        if (rows.Count == 0) return null;
        return rows.Where(r => r.Enabled).Select(r => r.Model).ToList();
    }

    public async Task<int?> GetRetryDelayAsync()
    {
        var s = await _db.SystemSettings.AsNoTracking().FirstOrDefaultAsync();
        return s == null ? null : Math.Clamp(s.AiRetryDelaySeconds, 0, GeminiModelCatalog.MaxRetryDelaySeconds);
    }

    /// <summary>Tabloyu yeniden yazar ve bekleme süresini kaydeder (çağıran doğrulamayı yapmış olmalı).</summary>
    public async Task SaveAsync(IReadOnlyList<ModelOrderItem> order, int retryDelaySeconds)
    {
        _db.AiModelSettings.RemoveRange(await _db.AiModelSettings.ToListAsync());
        await _db.SaveChangesAsync();   // benzersiz dizin için önce silinir
        int p = 0;
        foreach (var o in order)
            _db.AiModelSettings.Add(new AiModelSetting { Model = GeminiModelCatalog.Find(o.Model)!.Id, Priority = p++, Enabled = o.Enabled });
        var s = await Seed.SettingsAsync(_db);
        s.AiRetryDelaySeconds = retryDelaySeconds;
        await _db.SaveChangesAsync();
    }
}
