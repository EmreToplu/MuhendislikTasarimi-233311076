using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SinavDegerlendirme.Api.Data;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [SIFRE] Kullanıcının SessionsValidAfter değerine göre eski oturum anahtarlarını reddeder.
/// Değer kullanıcı başına 30 sn önbelleğe alınır; değişiklik yapan yer Invalidate çağırır.
/// </summary>
public class SessionGate
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private readonly IMemoryCache _cache;
    public SessionGate(IMemoryCache cache) => _cache = cache;

    private static string Key(int userId) => $"sessgate:{userId}";

    public void Invalidate(int userId) => _cache.Remove(Key(userId));

    /// <summary>iat (Unix sn) SessionsValidAfter'dan (saniyeye aşağı yuvarlı) önceyse geçersiz.</summary>
    public static bool IsValid(DateTime? validAfter, string? iat)
    {
        if (validAfter == null) return true;
        if (!long.TryParse(iat, out var seconds)) return false;
        var floor = new DateTimeOffset(DateTime.SpecifyKind(validAfter.Value, DateTimeKind.Utc)).ToUnixTimeSeconds();
        return seconds >= floor;
    }

    /// <summary>[YETKI] Pasif/silinmiş hesabın belirteci hiçbir zaman geçerli değildir.</summary>
    public static bool IsValid(bool active, DateTime? validAfter, string? iat) => active && IsValid(validAfter, iat);

    /// <summary>[YETKI] Önbellekteki kullanıcı durumu: hesap var ve etkin mi, oturumlar hangi andan sonra geçerli.</summary>
    private sealed record State(bool Active, DateTime? ValidAfter);

    /// <summary>
    /// Belirteç geçerli mi: hesap silinmiş ya da pasifse hayır (pasifleştirilen kullanıcının açık oturumu da kapanır);
    /// iat SessionsValidAfter'dan önceyse hayır.
    /// </summary>
    public async Task<bool> IsTokenValidAsync(AppDbContext db, int userId, string? iat)
    {
        if (!_cache.TryGetValue(Key(userId), out State? st) || st == null)
        {
            var row = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                .Select(u => new { u.IsActive, u.SessionsValidAfter }).FirstOrDefaultAsync();
            st = new State(row is { IsActive: true }, row?.SessionsValidAfter);
            _cache.Set(Key(userId), st, Ttl);
        }
        return IsValid(st.Active, st.ValidAfter, iat);
    }
}
