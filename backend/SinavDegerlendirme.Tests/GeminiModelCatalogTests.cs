using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

public class GeminiModelCatalogTests
{
    private static List<ModelOrderItem> O(params (string, bool)[] x) => x.Select(t => new ModelOrderItem(t.Item1, t.Item2)).ToList();

    [Fact] public void Gecerli_sira_kabul_edilir() =>
        Assert.Null(GeminiModelCatalog.Validate(O(("gemini-3.8-flash", true), ("gemini-3.5-flash-lite", false)), 8));

    [Fact] public void Katalogda_olmayan_model_reddedilir() =>
        Assert.Contains("Tanımsız", GeminiModelCatalog.Validate(O(("gemini-yok", true)), 8));

    [Fact] public void Tekrar_reddedilir() =>
        Assert.NotNull(GeminiModelCatalog.Validate(O(("gemini-3.8-flash", true), ("GEMINI-3.8-FLASH", true)), 8));

    [Fact] public void Etkin_model_yoksa_reddedilir() =>
        Assert.NotNull(GeminiModelCatalog.Validate(O(("gemini-3.8-flash", false)), 8));

    [Fact] public void Bos_liste_reddedilir() => Assert.NotNull(GeminiModelCatalog.Validate(new List<ModelOrderItem>(), 8));

    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(60, true)] [InlineData(61, false)]
    public void Bekleme_suresi_siniri(int sn, bool ok) =>
        Assert.Equal(ok, GeminiModelCatalog.Validate(O(("gemini-3.8-flash", true)), sn) == null);

    [Fact] public void Katalog_benzersiz_ve_on_uc_model()
    {
        Assert.Equal(13, GeminiModelCatalog.All.Count);
        Assert.Equal(GeminiModelCatalog.All.Count, GeminiModelCatalog.All.Select(m => m.Id).Distinct().Count());
        Assert.Equal("Gemini 3.5 Flash-Lite", GeminiModelCatalog.NameOf("gemini-3.5-flash-lite"));
    }
}
