namespace SinavDegerlendirme.Api.Logic;

public static class PasswordRules
{
    /// <summary>
    /// Varsayılan sistem şifresi: e-postanın @ öncesi + personel numarası + "*".
    /// Örnek: ali@selcuk.edu.tr, 12345 → ali12345*
    /// </summary>
    public static string DefaultPassword(string email, string staffNo)
    {
        var local = email.Split('@')[0].Trim();
        return $"{local}{staffNo.Trim()}*";
    }

    /// <summary>Yeni şifre kuralları. Hata yoksa null döner.</summary>
    public static string? Validate(string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            return "Şifre en az 6 karakter olmalıdır.";
        return null;
    }
}
