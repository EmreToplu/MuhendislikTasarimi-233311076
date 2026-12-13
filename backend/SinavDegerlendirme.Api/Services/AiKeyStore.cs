using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>[YZ] Sırasıyla denenecek bir anahtar (açık hâli yalnızca bellekte).</summary>
public record AiKeyEntry(string Key, string Label, string Hint)
{
    public string Display => Hint.Length > 0 ? $"{Label} …{Hint}" : Label;
}

/// <summary>[YZ] GeminiService'in anahtar kaynağı: birincil önce, sonra yedekler.</summary>
public interface IAiKeySource
{
    Task<IReadOnlyList<AiKeyEntry>> GetKeysAsync();
}

/// <summary>
/// [YZ] Gemini API anahtarlarının saklanması. Anahtar DataProtection ile şifrelenir; ekrana yalnızca son 4 karakter gider.
/// Anahtarlar sıralıdır (<see cref="AiApiKey.Priority"/>): ilk anahtar birincil, diğerleri yedek. Yeni eklenen anahtar en öne
/// girer; sıra yönetim panelinden değiştirilir. İstek birincil anahtarla başarısız olursa (geçersiz, yetkisiz, kota) sıradaki
/// anahtar denenir (<see cref="GeminiService"/>).
/// </summary>
public class AiKeyStore : IAiKeySource
{
    private readonly AppDbContext _db;
    private readonly IDataProtector _protector;

    public AiKeyStore(AppDbContext db, IDataProtectionProvider dp)
    {
        _db = db;
        _protector = dp.CreateProtector("SinavDegerlendirme.AiApiKeys.v1");
    }

    private IQueryable<AiApiKey> Ordered => _db.AiApiKeys.AsNoTracking().OrderBy(k => k.Priority).ThenByDescending(k => k.Id);

    /// <summary>Birincil anahtarın açık hâli; yoksa ya da çözülemiyorsa null.</summary>
    public async Task<string?> GetActiveKeyAsync() => (await GetKeysAsync()).FirstOrDefault()?.Key;

    /// <summary>Kullanım sırasıyla bütün anahtarlar (çözülemeyenler atlanır).</summary>
    public async Task<IReadOnlyList<AiKeyEntry>> GetKeysAsync()
    {
        var list = new List<AiKeyEntry>();
        foreach (var row in await Ordered.ToListAsync())
        {
            try { list.Add(new AiKeyEntry(_protector.Unprotect(row.ProtectedKey), row.Label, row.Hint)); }
            catch (CryptographicException) { /* anahtar halkası değişmiş; bu anahtar kullanılamaz */ }
        }
        return list;
    }

    public async Task<List<AiApiKey>> ListAsync() => await Ordered.ToListAsync();

    /// <summary>Sırayı verilen kimlik listesine göre yazar (ilk = birincil). Listede olmayan anahtarlar sona eklenir.</summary>
    public async Task ReorderAsync(IReadOnlyList<int> ids)
    {
        var rows = await _db.AiApiKeys.ToListAsync();
        var current = rows.OrderBy(k => k.Priority).ThenByDescending(k => k.Id).Select(k => k.Id).ToList();
        var order = ids.Where(current.Contains).Distinct().Concat(current.Where(id => !ids.Contains(id))).ToList();
        foreach (var r in rows) r.Priority = order.IndexOf(r.Id);
        await _db.SaveChangesAsync();
    }

    public async Task<AiApiKey> AddAsync(string label, string key)
    {
        key = key.Trim();
        var row = new AiApiKey
        {
            Label = string.IsNullOrWhiteSpace(label) ? "Gemini anahtarı" : label.Trim(),
            ProtectedKey = _protector.Protect(key),
            Hint = key.Length <= 4 ? key : key[^4..],
            CreatedAt = DateTime.UtcNow,
            // Yeni anahtar birincil olur; öncekiler yedeğe iner (sıra korunur)
            Priority = (await _db.AiApiKeys.Select(k => (int?)k.Priority).MinAsync() ?? 1) - 1,
        };
        _db.AiApiKeys.Add(row);
        await _db.SaveChangesAsync();
        return row;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var row = await _db.AiApiKeys.FirstOrDefaultAsync(k => k.Id == id);
        if (row == null) return false;
        _db.AiApiKeys.Remove(row);
        await _db.SaveChangesAsync();
        return true;
    }
}
