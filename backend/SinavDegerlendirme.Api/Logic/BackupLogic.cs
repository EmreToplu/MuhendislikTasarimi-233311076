using System.Text.RegularExpressions;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[KABUL] Yedek dosyalarının tanınması ve "yedek eski mi" kuralı (saf mantık).</summary>
public static class BackupLogic
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(36);
    private static readonly Regex NamePattern = new(@"^sinav_\d{8}_\d{4}\.dump$", RegexOptions.Compiled);

    /// <summary>backup hizmetinin ürettiği ad kalıbı: sinav_YYYYMMDD_HHMM.dump</summary>
    public static bool IsBackupName(string fileName) => NamePattern.IsMatch(fileName);

    /// <summary>Son yedek yoksa ya da 36 saatten eskiyse uyarı üretir.</summary>
    public static (bool Stale, double? HoursSinceLast, string? Warning) Evaluate(DateTime? lastBackupUtc, DateTime nowUtc)
    {
        if (lastBackupUtc == null)
            return (true, null, "Hiç yedek bulunamadı. Yedekleme hizmeti çalışmıyor olabilir; yedekle.bat ile anında yedek alabilirsiniz.");
        var age = nowUtc - lastBackupUtc.Value;
        double hours = Math.Round(age.TotalHours, 1);
        if (age > StaleAfter)
            return (true, hours, $"Son yedek {hours:0.#} saat önce alındı (36 saatten eski). Yedekleme hizmetini kontrol edin ya da yedekle.bat çalıştırın.");
        return (false, hours, null);
    }

    public const string RestoreHelp =
        "Geri yükleme arayüzden yapılmaz. Sunucu bilgisayarında proje klasöründe geri-yukle.bat dosyasını, " +
        "yedekler klasöründeki dosya adıyla çalıştırın (örn. geri-yukle.bat yedekler\\sinav_20261118_0230.dump). " +
        "Betik onay ister, sistemi durdurur, veritabanını yedekten geri yükler ve sistemi yeniden başlatır. " +
        "Geri yüklemeden önce güncel durumu korumak için yedekle.bat ile ek bir yedek alın.";
}
