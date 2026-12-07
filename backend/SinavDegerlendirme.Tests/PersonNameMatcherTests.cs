using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

/// <summary>[ROLLER] Bologna koordinatör adı ile sistem kullanıcısı eşleştirme.</summary>
public class PersonNameMatcherTests
{
    [Theory]
    [InlineData("DR. ÖĞRETİM ÜYESİ SEMA  SERVİ", "Sema Servi")]
    [InlineData("DOÇ.DR. ADEM  GÖLCÜK", "Adem Gölcük")]
    [InlineData("ÖĞR.GÖR.DR. ABDULKERİM SAKA", "abdulkerim saka")]
    [InlineData("PROF. DR. FATİH BAŞÇİFTÇİ", "FATİH BAŞÇİFTÇİ")]
    [InlineData("ARŞ.GÖR. MUSA DOĞAN", "Musa Doğan")]
    public void Unvan_ve_türkçe_harf_farkı_eşleşmeyi_bozmaz(string bologna, string user) =>
        Assert.Equal(PersonNameMatcher.Key(user), PersonNameMatcher.Key(bologna));

    [Fact]
    public void Farklı_ad_ve_birden_fazla_aday_eşleşmez()
    {
        var people = new[] { "Sema Servi", "Adem Gölcük", "Adem Gölcük" };
        Assert.Equal("Sema Servi", PersonNameMatcher.Match("DR. SEMA SERVİ", people, p => p));
        Assert.Null(PersonNameMatcher.Match("DOÇ.DR. ADEM GÖLCÜK", people, p => p));
        Assert.Null(PersonNameMatcher.Match("DR. AHMET YILMAZ", people, p => p));
        Assert.Null(PersonNameMatcher.Match("", people, p => p));
    }
}
