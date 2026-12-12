namespace SinavDegerlendirme.Api.Logic;

/// <summary>
/// [YONETIM] Geçerli şifre politikası. Değerler SystemSettings tablosunda durur ve yönetim panelinden değiştirilir;
/// API açılışında ve her kayıtta <see cref="Apply"/> ile buraya yüklenir. PasswordRules bu değerleri kullanır.
/// </summary>
public sealed record PasswordPolicy(int MinLength, int TempPasswordHours, int LockoutThreshold, IReadOnlySet<string> ExtraCommon)
{
    public const int MinLengthLowest = 8;
    public const int MinLengthHighest = 64;

    public static readonly PasswordPolicy Default = new(8, 72, 5, new HashSet<string>());

    private static volatile PasswordPolicy _current = Default;
    public static PasswordPolicy Current => _current;

    public static void Apply(PasswordPolicy p) => _current = p;

    /// <summary>Ayar satırındaki değerlerden politika üretir (geçersiz değerler sınırlara çekilir).</summary>
    public static PasswordPolicy From(int minLength, int tempHours, int lockout, string? extra)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in (extra ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(line.ToLowerInvariant());
        return new PasswordPolicy(
            Math.Clamp(minLength, MinLengthLowest, MinLengthHighest),
            Math.Clamp(tempHours, 1, 24 * 30),
            Math.Clamp(lockout, 0, 50),
            set);
    }

    /// <summary>Panelden gelen değerleri doğrular; hata yoksa null.</summary>
    public static string? Check(int minLength, int tempHours, int lockout)
    {
        if (minLength < MinLengthLowest || minLength > MinLengthHighest) return $"En kısa şifre uzunluğu {MinLengthLowest}–{MinLengthHighest} arasında olmalıdır.";
        if (tempHours < 1 || tempHours > 24 * 30) return "Geçici şifre süresi 1 saat ile 30 gün arasında olmalıdır.";
        if (lockout < 0 || lockout > 50) return "Kilitleme eşiği 0–50 arasında olmalıdır (0: kapalı).";
        return null;
    }
}
