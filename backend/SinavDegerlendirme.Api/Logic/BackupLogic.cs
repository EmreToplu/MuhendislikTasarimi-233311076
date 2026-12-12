using System.Globalization;
using System.Text.RegularExpressions;

namespace SinavDegerlendirme.Api.Logic;

/// <summary>[KABUL] Yedek dosyalarının tanınması, türü, otomatik yedek zamanlaması ve "yedek eski mi" kuralı (saf mantık).</summary>
public static class BackupLogic
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(36);
    /// <summary>Türkiye saati (UTC+3, yaz saati uygulaması yok). Konteynerde saat dilimi verisine gerek kalmasın diye sabit.</summary>
    public static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);
    public static readonly int[] AllowedIntervals = { 6, 12, 24, 48, 168 };

    // sinav_YYYYMMDD_HHMM[SS][_tür].dump — türsüz eski adlar otomatik yedektir
    private static readonly Regex NamePattern = new(@"^sinav_\d{8}_\d{4}(\d{2})?(_(oto|elle|oncesi|yuklenen))?\.dump$", RegexOptions.Compiled);

    public static bool IsBackupName(string fileName) => NamePattern.IsMatch(fileName);

    /// <summary>Dosya adından yedek türü: Otomatik, Elle, GeriYuklemeOncesi, Yuklenen.</summary>
    public static string KindOf(string fileName)
    {
        var m = NamePattern.Match(fileName);
        return m.Success ? m.Groups[3].Value switch
        {
            "elle" => "Elle",
            "oncesi" => "GeriYuklemeOncesi",
            "yuklenen" => "Yuklenen",
            _ => "Otomatik",
        } : "Otomatik";
    }

    /// <summary>Yeni yedek dosyası adı (Türkiye saatiyle). kind: oto | elle | oncesi | yuklenen.</summary>
    public static string NewName(DateTime utcNow, string kind) =>
        $"sinav_{(utcNow + TurkeyOffset).ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}_{kind}.dump";

    /// <summary>"SS:dd" doğrulaması; geçerliyse dakika cinsinden gün içi saat.</summary>
    public static int? ParseTime(string? hhmm)
    {
        if (hhmm == null || !Regex.IsMatch(hhmm.Trim(), @"^\d{1,2}:\d{2}$")) return null;
        var p = hhmm.Trim().Split(':');
        int h = int.Parse(p[0], CultureInfo.InvariantCulture), m = int.Parse(p[1], CultureInfo.InvariantCulture);
        return h is >= 0 and <= 23 && m is >= 0 and <= 59 ? h * 60 + m : null;
    }

    /// <summary>
    /// Otomatik yedek zamanları: sabit bir başlangıç gününün (1 Ocak 2026, Türkiye saati) seçilen saatinden itibaren her
    /// <paramref name="intervalHours"/> saatte bir. Şu ana kadarki son zamanı (UTC) döner.
    /// </summary>
    public static DateTime LastSlotUtc(DateTime utcNow, int intervalHours, string time)
    {
        var minutes = ParseTime(time) ?? 150;
        var anchorUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(minutes) - TurkeyOffset;
        var step = TimeSpan.FromHours(Math.Max(1, intervalHours));
        var k = (long)Math.Floor((utcNow - anchorUtc).Ticks / (double)step.Ticks);
        return anchorUtc + TimeSpan.FromTicks(step.Ticks * k);
    }

    public static DateTime NextSlotUtc(DateTime utcNow, int intervalHours, string time) =>
        LastSlotUtc(utcNow, intervalHours, time) + TimeSpan.FromHours(Math.Max(1, intervalHours));

    /// <summary>Son otomatik yedek, son zamandan önce alınmışsa (ya da hiç yoksa) şimdi yedek alınmalı.</summary>
    public static bool IsDue(DateTime utcNow, int intervalHours, string time, DateTime? lastAutoUtc) =>
        lastAutoUtc == null || lastAutoUtc.Value < LastSlotUtc(utcNow, intervalHours, time);

    /// <summary>Son yedek yoksa ya da 36 saatten eskiyse uyarı üretir.</summary>
    public static (bool Stale, double? HoursSinceLast, string? Warning) Evaluate(DateTime? lastBackupUtc, DateTime nowUtc) =>
        Evaluate(lastBackupUtc, nowUtc, StaleAfter);

    /// <summary>Son yedek yoksa ya da verilen süreden eskiyse kısa bir uyarı üretir.</summary>
    public static (bool Stale, double? HoursSinceLast, string? Warning) Evaluate(DateTime? lastBackupUtc, DateTime nowUtc, TimeSpan staleAfter)
    {
        if (lastBackupUtc == null) return (true, null, "Hiç yedek yok.");
        var age = nowUtc - lastBackupUtc.Value;
        double hours = Math.Round(age.TotalHours, 1);
        if (age > staleAfter) return (true, hours, $"Son yedek {hours:0.#} saat önce alındı.");
        return (false, hours, null);
    }

    public const string RestoreHelp = "Geri yükleme yönetim panelindeki Yedekleme > Sistem yedeği sayfasından ya da geri-yukle.bat ile yapılır.";
}
