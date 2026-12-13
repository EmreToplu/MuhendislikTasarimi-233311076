using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Tests;

// [YONETIM] Bologna "Birimler" sayfası ayrıştırma (gerçek sayfanın yapısıyla aynı küçük örnek).
public class BolognaUnitsTests
{
    private static string Program(string name, string type, string slug) => $"""
        <li class="dd-item item-orange dd-nodrag"><div class="dd-handle text-center">
          <text style="color: #2d3e50;">{name}</text><span style="color: #2d3e50;">({type})</span>
          <div class="dropdown pull-right"><div class="dropdown-content">
            <a href="https://bologna.selcuk.edu.tr/tr/Hakkinda/{slug}">HAKKINDA</a>
            <a href="https://bologna.selcuk.edu.tr/tr/Dersler/{slug}">DERSLER</a></div></div>
          <div class="visible-md visible-lg"><a class="btn btn-primary" href="https://bologna.selcuk.edu.tr/tr/Dersler/{slug}">DERSLER</a></div>
        </div></li>
        """;

    private static string Node(string name, string inner) => $"""
        <li class="dd-item item-orange dd-nodrag dd-collapsed"><button data-action="expand">Expand</button>
          <div class="dd-handle "><text style="">{name}</text></div><ol class="dd-list" style="display: none;">{inner}</ol></li>
        """;

    private static readonly string Html = "<html><body><div class=\"dd\"><ol class=\"dd-list\">"
        + Node("Fen Bilimleri Enstitüsü", Node("Bilgisayar Mühendisliği", Program("Bilgisayar Mühendisliği", "Yüksek Lisans", "fbe-bil-yl")))
        + Node("Teknoloji Fakültesi",
            Node("Bilgisayar Mühendisliği", Program("Bilgisayar Mühendisliği", "Lisans", "teknoloji-bil"))
            + Node("Makine Mühendisliği", Program("Makine Mühendisliği", "Lisans", "teknoloji-mak")))
        + Node("İktisadi ve İdari Bilimler Fakültesi",
            Node("İşletme", Program("İşletme", "Lisans", "iibf-isl") + Program("İşletme", "Lisans (İngilizce)", "iibf-isl-ing")))
        + Node("Kadınhanı Faik İçil Meslek Yüksekokulu",
            Node("Bilgisayar Teknolojileri", Program("Bilgisayar Programcılığı", "Önlisans", "kad-bp")))
        + "</ol></div></body></html>";

    [Fact]
    public void Birimler_bolumler_programlar_okunur_enstitu_alinmaz()
    {
        var units = BolognaUnitsParser.Parse(Html, new Uri(BolognaUnitsParser.DefaultUrl));
        Assert.Equal(new[] { "Teknoloji Fakültesi", "İktisadi ve İdari Bilimler Fakültesi", "Kadınhanı Faik İçil Meslek Yüksekokulu" }, units.Select(u => u.Name));
        var tek = units[0];
        Assert.Equal(2, tek.Programs.Count);
        Assert.Equal("https://bologna.selcuk.edu.tr/tr/Dersler/teknoloji-bil", tek.Programs[0].DerslerUrl);
        Assert.Equal("Lisans", tek.Programs[0].ProgramType);
        var myo = units[2].Programs.Single();
        Assert.Equal("Bilgisayar Teknolojileri", myo.DepartmentName);
        Assert.Equal("Bilgisayar Programcılığı", myo.ProgramName);
        Assert.Equal("Önlisans", myo.ProgramType);
    }

    [Fact]
    public void Ayni_adli_programlar_turuyle_ayrilir()
    {
        var iibf = BolognaUnitsParser.Parse(Html)[1];
        var names = iibf.Programs.Select(p => BolognaUnitsParser.DepartmentNameFor(p, iibf.Programs)).ToList();
        Assert.Equal(new[] { "İşletme (Lisans)", "İşletme (İngilizce)" }, names);
        Assert.Equal("Lisans (İngilizce)", iibf.Programs[1].ProgramType);
    }

    // Gerçek sayfanın iskeleti: liste yok, betik listeyi /tr/partialBirimListele/?id= adresinden yükler.
    private const string Skeleton = """
        <html><body><div id="divBirimler"></div>
        <script>
            $(function ($) {
                var id = '';
                var lang = 'tr';
                $("#divBirimler").html("");
                $.ajax({ url: "/" + lang + "/partialBirimListele/", type: 'GET', data: { id: id } });
            });
        </script></body></html>
        """;

    [Fact]
    public void Iskelet_sayfada_liste_adresi_bulunur()
    {
        var page = new Uri(BolognaUnitsParser.DefaultUrl);
        Assert.Empty(BolognaUnitsParser.Parse(Skeleton, page));
        Assert.Equal("https://bologna.selcuk.edu.tr/tr/partialBirimListele/?id=", BolognaUnitsParser.PartialListUri(Skeleton, page)!.ToString());
        Assert.Equal("https://bologna.selcuk.edu.tr/en/partialBirimListele/?id=5",
            BolognaUnitsParser.PartialListUri(Skeleton.Replace("'tr'", "'en'").Replace("var id = ''", "var id = '5'"), page)!.ToString());
        Assert.Null(BolognaUnitsParser.PartialListUri(Html, page));
    }

    [Fact]
    public void Adres_dogrulamasi()
    {
        Assert.Null(BolognaUnitsParser.ValidateUrl("https://bologna.selcuk.edu.tr/tr/Birimler", out _));
        Assert.NotNull(BolognaUnitsParser.ValidateUrl("https://ornek.com/tr/Birimler", out _));
        Assert.NotNull(BolognaUnitsParser.ValidateUrl("", out _));
        Assert.True(BolognaUnitsParser.IsInstitute("Sosyal Bilimler Enstitüsü"));
        Assert.False(BolognaUnitsParser.IsInstitute("Teknoloji Fakültesi"));
    }
}
