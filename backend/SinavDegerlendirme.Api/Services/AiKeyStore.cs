using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [YZ] Gemini API anahtarlarının saklanması. Anahtar DataProtection ile şifrelenir; ekrana yalnızca son 4 karakter gider.
/// Her istekte en son eklenen anahtar okunur, böylece bir anahtar silinip yenisi eklendiğinde sistem hemen yeni anahtarı kullanır.
/// </summary>
public class AiKeyStore
{
    private readonly AppDbContext _db;
    private readonly IDataProtector _protector;

    public AiKeyStore(AppDbContext db, IDataProtectionProvider dp)
    {
        _db = db;
        _protector = dp.CreateProtector("SinavDegerlendirme.AiApiKeys.v1");
    }

    /// <summary>En son eklenen anahtarın açık hâli; yoksa ya da çözülemiyorsa null.</summary>
    public async Task<string?> GetActiveKeyAsync()
    {
        var row = await _db.AiApiKeys.AsNoTracking().OrderByDescending(k => k.Id).FirstOrDefaultAsync();
        if (row == null) return null;
        try { return _protector.Unprotect(row.ProtectedKey); }
        catch (CryptographicException) { return null; }
    }

    public async Task<List<AiApiKey>> ListAsync() => await _db.AiApiKeys.AsNoTracking().OrderByDescending(k => k.Id).ToListAsync();

    public async Task<AiApiKey> AddAsync(string label, string key)
    {
        key = key.Trim();
        var row = new AiApiKey
        {
            Label = string.IsNullOrWhiteSpace(label) ? "Gemini anahtarı" : label.Trim(),
            ProtectedKey = _protector.Protect(key),
            Hint = key.Length <= 4 ? key : key[^4..],
            CreatedAt = DateTime.UtcNow,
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
