using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [SIFRE] Şifre politikası: yaygın şifre, e-posta/personel no, tekrar/ardışık, geçici şifre süresi, oturum kapısı.
public class PasswordPolicyTests
{
    [Theory]
    [InlineData("12345678")]
    [InlineData("Password1")]
    [InlineData("QWERTY123")]
    [InlineData("Şifre123")]
    [InlineData("SELCUK2026")]
    [InlineData("Ogretim123")]
    [InlineData("1q2w3e4r")]
    [InlineData("iloveyou1")]
    public void Yaygin_sifre_reddedilir(string pw) => Assert.NotNull(PasswordRules.Validate(pw));

    [Fact]
    public void Eposta_oneki_icermemeli()
    {
        Assert.NotNull(PasswordRules.Validate("Ahmetyilmaz9", "ahmetyilmaz@selcuk.edu.tr"));
        Assert.NotNull(PasswordRules.Validate("AHMETYILMAZ9", "ahmetyilmaz@selcuk.edu.tr"));
        Assert.Null(PasswordRules.Validate("kalem4731", "ahmetyilmaz@selcuk.edu.tr"));
    }

    [Fact]
    public void Kisa_eposta_oneki_ve_personel_no_kontrolu()
    {
        Assert.Null(PasswordRules.Validate("kalem4731ab", "ab@selcuk.edu.tr"));   // 3 karakterden kısa: kontrol yok
        Assert.NotNull(PasswordRules.Validate("kalem47311", null, "4731"));
        Assert.Null(PasswordRules.Validate("kalem4731", null, "47"));
        Assert.Null(PasswordRules.Validate("kalem4731", null, ""));
    }

    [Theory]
    [InlineData("kaaaam47")]
    [InlineData("kalem1234567")]
    [InlineData("xabcdefg9")]
    [InlineData("kalem987654")]
    public void Tekrar_ve_ardisik_reddedilir(string pw) => Assert.NotNull(PasswordRules.Validate(pw));

    [Theory]
    [InlineData("kalem4731")]
    [InlineData("mavi12tren")]
    [InlineData("abc123xyz9")]   // 3'lü diziler serbest
    public void Guvenli_sifre_kabul_edilir(string pw) => Assert.Null(PasswordRules.Validate(pw));

    [Fact]
    public void Gecici_sifre_her_cagrida_farkli_ve_kurali_saglar()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < 300; i++)
        {
            var p = PasswordRules.GenerateTemporaryPassword();
            Assert.Null(PasswordRules.Validate(p));
            Assert.True(seen.Add(p));
        }
    }

    [Fact]
    public void IsTempExpired_kurallari()
    {
        var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(PasswordRules.IsTempExpired(true, null, now));                 // süresiz
        Assert.False(PasswordRules.IsTempExpired(true, now.AddMinutes(1), now));    // süre var
        Assert.False(PasswordRules.IsTempExpired(true, now, now));                  // tam sınır: hâlâ geçerli
        Assert.True(PasswordRules.IsTempExpired(true, now.AddSeconds(-1), now));    // dolmuş
        Assert.False(PasswordRules.IsTempExpired(false, now.AddDays(-5), now));     // şifre değişmiş
    }

    [Fact]
    public void Gecici_sifre_omru_72_saat() => Assert.Equal(TimeSpan.FromHours(72), PasswordRules.TempPasswordLifetime);

    [Fact]
    public void Oturum_kapisi_iat_saniye_hassasiyetinde()
    {
        var t = new DateTime(2026, 12, 15, 12, 0, 0, 900, DateTimeKind.Utc);
        long sec = new DateTimeOffset(new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc)).ToUnixTimeSeconds();
        Assert.True(SessionGate.IsValid(null, "1"));
        Assert.True(SessionGate.IsValid(t, sec.ToString()));          // aynı saniye: yeni belirteç geçerli
        Assert.False(SessionGate.IsValid(t, (sec - 1).ToString()));   // eski oturum
        Assert.False(SessionGate.IsValid(t, null));
    }
}
