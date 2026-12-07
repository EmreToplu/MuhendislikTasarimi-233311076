using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

/// <summary>[ROLLER] Bologna "Dersler" sayfası ayrıştırma ve adres doğrulama.</summary>
public class BolognaCatalogTests
{
    private const string Snippet = """
        <table class="table">
          <thead><tr><th colspan="8">Dönem 1</th></tr>
            <tr><th>Dersin Kodu</th><th>Ders Adı</th><th>AKTS</th><th>Tür</th><th>Koordinatör</th></tr></thead>
          <tbody>
            <tr>
              <td style="text-align: center"><b>3301151</b></td>
              <td><a href="#">  MATEMATİK-1 </a></td>
              <td><b>6</b></td>
              <td><label>Normal Ders (Zorunlu)</label></td>
              <td>DR. ÖĞRETİM ÜYESİ SEMA  SERVİ</td>
            </tr>
          </tbody>
        </table>
        <table class="table">
          <thead><tr><th colspan="8">Dönem 2</th></tr></thead>
          <tbody>
            <tr>
              <td><b>3301761</b></td>
              <td><a href="#">PROG. MANTIK KONTROLLÖR</a></td>
              <td><b>4,5</b></td>
              <td><label>Seçmeli Ders</label></td>
              <td>DOÇ.DR. ADEM  GÖLCÜK</td>
            </tr>
          </tbody>
        </table>
        <table class="table"><thead><tr><th>Başka tablo</th></tr></thead><tbody><tr><td>x</td></tr></tbody></table>
        """;

    [Fact]
    public void Dersler_dönem_başlıklarına_göre_ayrıştırılır()
    {
        var rows = BolognaCatalogParser.Parse(Snippet);

        Assert.Equal(2, rows.Count);
        var first = rows[0];
        Assert.Equal("3301151", first.Code);
        Assert.Equal("MATEMATİK-1", first.Name);
        Assert.Equal(1, first.CurriculumSemester);
        Assert.Equal(6, first.Ects);
        Assert.Equal("Zorunlu", first.CourseType);
        Assert.Equal("DR. ÖĞRETİM ÜYESİ SEMA SERVİ", first.Coordinator);
    }

    [Fact]
    public void Seçmeli_ders_ve_ondalık_akts_okunur()
    {
        var row = BolognaCatalogParser.Parse(Snippet)[1];
        Assert.Equal(2, row.CurriculumSemester);
        Assert.Equal("Seçmeli", row.CourseType);
        Assert.Equal(4.5, row.Ects);
    }

    [Fact]
    public void Tekrarlanan_kod_bir_kez_alınır()
    {
        var html = Snippet.Replace("3301761", "3301151");
        Assert.Single(BolognaCatalogParser.Parse(html), r => r.Code == "3301151");
    }

    [Theory]
    [InlineData("https://bologna.selcuk.edu.tr/tr/Dersler/teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans", true)]
    [InlineData("https://bologna.selcuk.edu.tr/en/dersler/teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans", true)]
    [InlineData("https://example.com/tr/Dersler/x", false)]
    [InlineData("https://bologna.selcuk.edu.tr/tr/Birimler", false)]
    [InlineData("ftp://bologna.selcuk.edu.tr/tr/Dersler/x", false)]
    [InlineData("", false)]
    [InlineData("bu bir adres değil", false)]
    public void Adres_yalnızca_bologna_dersler_sayfası_olabilir(string url, bool valid)
    {
        var err = BolognaCatalogParser.ValidateUrl(url, out _);
        Assert.Equal(valid, err == null);
    }

    /// <summary>
    /// Gerçek sayfa dosyası ile doğrulama. BOLOGNA_HTML ortam değişkeni bir dosyaya işaret etmiyorsa atlanır.
    /// Beklenen değerler: 8 dönem, 118 ders (44 zorunlu, 74 seçmeli), tekrarlayan kod yok.
    /// </summary>
    [Fact]
    public void Gerçek_bologna_sayfası_118_ders_verir()
    {
        var path = Environment.GetEnvironmentVariable("BOLOGNA_HTML");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        var rows = BolognaCatalogParser.Parse(File.ReadAllText(path));
        Assert.Equal(118, rows.Count);
        Assert.Equal(8, rows.Select(r => r.CurriculumSemester).Distinct().Count());
        Assert.Equal(44, rows.Count(r => r.CourseType == "Zorunlu"));
        Assert.Equal(74, rows.Count(r => r.CourseType == "Seçmeli"));
        Assert.Equal(rows.Count, rows.Select(r => r.Code).Distinct().Count());
    }
}
