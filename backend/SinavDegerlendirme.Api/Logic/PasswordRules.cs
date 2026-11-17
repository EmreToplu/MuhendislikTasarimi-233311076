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

    /// <summary>Yeni şifre kuralları: en az 8 karakter, en az bir harf ve bir rakam. Hata yoksa null döner.</summary>
    public static string? Validate(string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            return "Şifre en az 8 karakter olmalıdır.";
        if (!newPassword.Any(char.IsLetter) || !newPassword.Any(char.IsDigit))
            return "Şifre en az bir harf ve bir rakam içermelidir.";
        return null;
    }
}
