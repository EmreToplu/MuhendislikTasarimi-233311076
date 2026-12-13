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
              <td><a href="#" onclick="sDgetir('38467')">  MATEMATİK-1 </a></td>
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
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.BolognaId)));
    }

    private const string DetailSnippet = """
        <table class="table"><thead><tr><td>Ders Adı</td><td>MATEMATİK-1</td></tr></thead></table>
        <table class="table">
          <thead><tr><th colspan="8"> DERS ÖĞRENİM ÇIKTILARI </th></tr>
            <tr><th>NO</th><th>ÖĞRENİM ÇIKTI</th><th>KATKISI</th></tr></thead>
          <tbody>
            <tr><td>D.Ö.Ç.1</td><td>Temel sayı kümelerini   tanımlayabilme</td><td>İyi</td></tr>
            <tr><td>D.Ö.Ç.2</td><td>Fonksiyonları kullanabilme</td><td>Çok İyi</td></tr>
          </tbody>
        </table>
        <table class="table">
          <thead><tr><th colspan="8">DERS ÖĞRENİM ÇIKTILARI VE PROGRAM ÇIKTILARI İLİŞKİLERİ</th></tr>
            <tr><th></th><th>DÖÇ 1</th></tr></thead>
          <tbody><tr><td>PÇ 1</td><td>x</td></tr></tbody>
        </table>
        """;

    [Fact]
    public void Ders_ayrıntı_kimliği_onclick_değerinden_alınır()
    {
        var rows = BolognaCatalogParser.Parse(Snippet);
        Assert.Equal("38467", rows.Single(r => r.Code == "3301151").BolognaId);
        Assert.Null(rows.Single(r => r.Code == "3301761").BolognaId);
    }

    [Fact]
    public void Ayrıntı_adresi_dersler_adresinden_kurulur()
    {
        var u = BolognaCatalogParser.DetailUri(new Uri("https://bologna.selcuk.edu.tr/tr/Dersler/teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans"), "38467");
        Assert.Equal("https://bologna.selcuk.edu.tr/Home/IDersAyrinti?id=38467&lang=tr&programId=teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans", u.ToString());
    }

    [Fact]
    public void Ders_öğrenim_çıktıları_okunur_program_ilişki_tablosu_atlanır()
    {
        var o = BolognaCatalogParser.ParseOutcomes(DetailSnippet);
        Assert.Equal(2, o.Count);
        Assert.Equal(new CatalogOutcomeRow("D.Ö.Ç.1", "Temel sayı kümelerini tanımlayabilme", "İyi"), o[0]);
        Assert.Equal("Çok İyi", o[1].Contribution);
        Assert.Empty(BolognaCatalogParser.ParseOutcomes("<table><thead><tr><th>Başka</th></tr></thead></table>"));
    }

    /// <summary>Gerçek ders ayrıntı sayfası (MATEMATİK-1) ile doğrulama. BOLOGNA_DETAIL_HTML yoksa atlanır.</summary>
    [Fact]
    public void Gerçek_ders_ayrıntısı_altı_çıktı_verir()
    {
        var path = Environment.GetEnvironmentVariable("BOLOGNA_DETAIL_HTML");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        var o = BolognaCatalogParser.ParseOutcomes(File.ReadAllText(path));
        Assert.Equal(6, o.Count);
        Assert.Equal("D.Ö.Ç.6", o[5].Code);
        Assert.Equal("Türev uygulamaları ile grafik çizimi yapabilme", o[5].Description);
    }

    private const string RelationSnippet = """
        <table><thead><tr><th colspan="8"> DERS ÖĞRENİM ÇIKTILARI </th></tr><tr><th>NO</th><th>ÖĞRENİM ÇIKTI</th><th>KATKISI</th></tr></thead>
          <tbody><tr><td>D.Ö.Ç.1</td><td>Bir</td><td>İyi</td></tr><tr><td>D.Ö.Ç.2</td><td>İki</td><td></td></tr><tr><td>D.Ö.Ç.3</td><td>Üç</td><td></td></tr></tbody></table>
        <table><thead><tr><th colspan="8">DERS &#214;ĞRENİM &#199;IKTILARI VE PROGRAM &#199;IKTILARI İLİŞKİLERİ</th></tr>
          <tr><th></th><th><span>DÖÇ 1</span></th><th><span>DÖÇ 2</span></th><th><span>DÖÇ 3</span></th></tr></thead>
          <tbody>
            <tr><td><span title="x">PÇ 1</span></td><td><input type="checkbox" checked name="CheckGelen" value="1-1" disabled /></td><td><input type="checkbox" disabled /></td><td><input type="checkbox" disabled /></td></tr>
            <tr><td><span>PÇ 2</span></td><td><input type="checkbox" checked disabled /></td><td><input type="checkbox" checked disabled /></td><td><input type="checkbox" disabled /></td></tr>
            <tr><td><span>PÇ 10</span></td><td><input type="checkbox" disabled /></td><td><input type="checkbox" checked disabled /></td><td><input type="checkbox" disabled /></td></tr>
          </tbody></table>
        """;

    [Fact]
    public void Döç_pç_ilişki_tablosundaki_işaretli_kutular_okunur()
    {
        var o = BolognaCatalogParser.ParseOutcomes(RelationSnippet);
        Assert.Equal(3, o.Count);
        Assert.Equal("1,2", o[0].Pc);
        Assert.Equal("2,10", o[1].Pc);
        Assert.Null(o[2].Pc);
        Assert.Null(BolognaCatalogParser.ParseOutcomes(DetailSnippet)[0].Pc);
    }

    [Fact]
    public void Program_çıktıları_sayfası_okunur()
    {
        const string html = """
            <table class="table" id="dynamic-tablePc"><thead><tr><th>NO</th><th>PROGRAM &#199;IKTILARI</th></tr></thead>
              <tbody><tr><td>P.&#199;. 1</td><td>Matematik bilgisini   kullanabilir.</td></tr><tr><td>P.Ç. 11</td><td>Etik davranır.</td></tr>
              <tr><td></td><td>boş</td></tr></tbody></table>
            """;
        var p = BolognaCatalogParser.ParseProgramOutcomes(html);
        Assert.Equal(2, p.Count);
        Assert.Equal(new ProgramOutcomeRow(1, "P.Ç. 1", "Matematik bilgisini kullanabilir."), p[0]);
        Assert.Equal(11, p[1].No);
        Assert.Empty(BolognaCatalogParser.ParseProgramOutcomes("<table><thead><tr><th>Başka</th></tr></thead></table>"));
    }

    [Fact]
    public void Program_çıktıları_adresi_dersler_adresinden_kurulur()
    {
        var u = BolognaCatalogParser.ProgramOutcomesUri(new Uri("https://bologna.selcuk.edu.tr/tr/Dersler/fen-matematik-lisans"));
        Assert.Equal("https://bologna.selcuk.edu.tr/tr/ProgramCikti/fen-matematik-lisans", u.ToString());
    }
}
