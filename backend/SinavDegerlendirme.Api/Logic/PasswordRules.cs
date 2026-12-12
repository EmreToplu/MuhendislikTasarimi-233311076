using System.Security.Cryptography;

namespace SinavDegerlendirme.Api.Logic;

public static class PasswordRules
{
    // Karışabilecek karakterler (0/O/l/1/I) çıkarıldı.
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string All = Upper + Lower + Digits;

    /// <summary>
    /// Kriptografik rastgele geçici şifre (varsayılan 12 karakter; 0/O/l/1/I yok).
    /// En az bir büyük harf, bir küçük harf ve bir rakam içerir. Tahmin edilebilir kurallarla üretilmez.
    /// </summary>
    public static string GenerateTemporaryPassword(int length = 12)
    {
        if (length < 8) throw new ArgumentOutOfRangeException(nameof(length), "Geçici şifre en az 8 karakter olmalıdır.");
        length = Math.Max(length, PasswordPolicy.Current.MinLength);   // [YONETIM] politikadaki en kısa uzunluk
        // Nadiren oluşan tekrar/ardışık desenler (aaaa, 23456…) kullanıcı şifre kurallarına takılır; yeniden üretilir.
        while (true)
        {
            var candidate = GenerateOnce(length);
            if (Validate(candidate) == null) return candidate;
        }
    }

    private static string GenerateOnce(int length)
    {
        var chars = new char[length];
        chars[0] = Pick(Upper);
        chars[1] = Pick(Lower);
        chars[2] = Pick(Digits);
        for (int i = 3; i < length; i++) chars[i] = Pick(All);
        // Fisher–Yates ile karıştır (ilk üç karakter hep aynı sırada kalmasın)
        for (int i = length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars);
    }

    private static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];

    /// <summary>[SIFRE] Geçici şifrenin geçerlilik süresi ([YONETIM] şifre politikasından; varsayılan 72 saat).</summary>
    public static TimeSpan TempPasswordLifetime => TimeSpan.FromHours(PasswordPolicy.Current.TempPasswordHours);

    /// <summary>Yerleşik yaygın şifre listesindeki öğe sayısı (panelde bilgi olarak gösterilir).</summary>
    public static int BuiltInCommonCount => Common.Count;

    /// <summary>[SIFRE] Geçici şifre bitiş zamanı (UTC).</summary>
    public static DateTime NewTempExpiry() => DateTime.UtcNow + TempPasswordLifetime;

    /// <summary>Geçici şifre süresi dolmuş mu? Şifre değiştirilmişse ya da süre tanımsızsa (süresiz) false.</summary>
    public static bool IsTempExpired(bool mustChange, DateTime? expiresAt, DateTime nowUtc)
        => mustChange && expiresAt != null && nowUtc > expiresAt.Value;

    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "12345678", "123456789", "1234567890", "12345678910", "87654321", "11111111", "00000000", "11223344", "12341234", "12121212",
        "password", "password1", "password12", "password123", "passw0rd", "p@ssw0rd", "p@ssword1", "pass1234", "qwerty12", "qwerty123",
        "qwertyui", "qwerty1234", "qwertyuiop", "1qaz2wsx", "1q2w3e4r", "1q2w3e4r5t", "q1w2e3r4", "asdf1234", "asdfghjk", "asdfghjkl",
        "zxcvbnm1", "abc12345", "abcd1234", "abcd12345", "abc123456", "a1234567", "a12345678", "aa123456", "iloveyou", "iloveyou1",
        "welcome1", "welcome123", "admin123", "admin1234", "administrator1", "letmein1", "letmein123", "monkey123", "dragon123", "football1",
        "sifre123", "sifre1234", "şifre123", "şifre1234", "sifre12345", "parola123", "parola1234", "parola12", "selcuk123", "selcuk1234",
        "selcuk2026", "selcuk2025", "selcuk2024", "selcuk42", "selcuk.123", "ogretim123", "ogretim1234", "ogretmen123", "akademik123", "universite1",
        "universite123", "sinav123", "sinav1234", "sinav2026", "bolum123", "dekanlik123", "hoca1234", "123456a", "1234567a", "123qweasd",
        "galatasaray1", "fenerbahce1", "besiktas1", "trabzonspor1", "konya42", "konya1234", "turkiye123", "ankara06", "istanbul34", "test1234",
        "temp1234", "gecici123", "geciciparola1",
    };

    /// <summary>
    /// Kullanıcının seçtiği şifre kuralları: en az N karakter ([YONETIM] şifre politikası, varsayılan 8); harf + rakam; yaygın şifre, e-posta öneki ya da personel numarası
    /// içermemeli; 4+ aynı karakter ya da 6+ ardışık (1234…/abcd…) dizi olmamalı. Hata yoksa null döner.
    /// </summary>
    public static string? Validate(string newPassword, string? email = null, string? staffNo = null)
    {
        var policy = PasswordPolicy.Current;
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < policy.MinLength)
            return $"Şifre en az {policy.MinLength} karakter olmalıdır.";
        if (!newPassword.Any(char.IsLetter) || !newPassword.Any(char.IsDigit))
            return "Şifre en az bir harf ve bir rakam içermelidir.";
        var lower = newPassword.ToLower(new System.Globalization.CultureInfo("tr-TR"));
        var lowerInv = newPassword.ToLowerInvariant();
        if (Common.Contains(lower) || Common.Contains(lowerInv) || policy.ExtraCommon.Contains(lower) || policy.ExtraCommon.Contains(lowerInv))
            return "Bu şifre çok yaygın ve kolay tahmin edilir. Lütfen başka bir şifre seçin.";
        var prefix = (email ?? "").Split('@')[0].Trim().ToLowerInvariant();
        if (prefix.Length >= 3 && (lower.Contains(prefix) || lowerInv.Contains(prefix)))
            return "Şifre e-posta adresinizin bir bölümünü içermemelidir.";
        var no = (staffNo ?? "").Trim().ToLowerInvariant();
        if (no.Length >= 3 && (lower.Contains(no) || lowerInv.Contains(no)))
            return "Şifre personel numaranızı içermemelidir.";
        if (HasRepeat(lowerInv, 4))
            return "Şifrede aynı karakter 4 ya da daha fazla kez art arda kullanılamaz.";
        if (HasSequence(lowerInv, 6))
            return "Şifrede 1234 ya da abcd gibi 6 ya da daha fazla ardışık karakter kullanılamaz.";
        return null;
    }

    private static bool HasRepeat(string s, int n)
    {
        int run = 1;
        for (int i = 1; i < s.Length; i++)
        {
            run = s[i] == s[i - 1] ? run + 1 : 1;
            if (run >= n) return true;
        }
        return false;
    }

    // Artan ya da azalan, aynı türden (rakam/harf) ardışık dizi
    private static bool HasSequence(string s, int n)
    {
        int up = 1, down = 1;
        for (int i = 1; i < s.Length; i++)
        {
            bool sameKind = (char.IsDigit(s[i]) && char.IsDigit(s[i - 1])) || (char.IsLetter(s[i]) && char.IsLetter(s[i - 1]));
            up = sameKind && s[i] - s[i - 1] == 1 ? up + 1 : 1;
            down = sameKind && s[i - 1] - s[i] == 1 ? down + 1 : 1;
            if (up >= n || down >= n) return true;
        }
        return false;
    }
}
