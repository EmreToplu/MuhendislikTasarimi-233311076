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

// [YONETIM] Ders ayrıntısı: gerçek sayfadaki gibi HTML kodlu başlık ve geçici sunucu hatasında yeniden deneme.
public class BolognaOutcomeFetchTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        public int FailFirst;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Calls++;
            if (Calls <= FailFirst) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            const string html = """
                <table class="table"><thead><tr><th colspan="8">
                    DERS &#214;ĞRENİM &#199;IKTILARI
                </th></tr><tr><th>NO</th><th>&#214;ĞRENİM &#199;IKTI</th><th>KATKISI</th></tr></thead>
                <tbody><tr><td class="center">D.Ö.Ç.1</td><td>Temel sayı k&#252;melerini tanımlayabilme</td><td>&#199;ok İyi</td></tr>
                <tr><td class="center">D.Ö.Ç.2</td><td>Fonksiyonları kullanabilme</td><td>İyi</td></tr></tbody></table>
                """;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(html) });
        }
    }

    [Fact]
    public async Task Kodlu_baslik_okunur_gecici_hatada_yeniden_denenir()
    {
        var old = SinavDegerlendirme.Api.Services.BolognaCatalogService.RetryDelays;
        SinavDegerlendirme.Api.Services.BolognaCatalogService.RetryDelays = new[] { TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero };
        try
        {
            var h = new Handler { FailFirst = 2 };
            var svc = new SinavDegerlendirme.Api.Services.BolognaCatalogService(new HttpClient(h), null!);
            var list = await svc.FetchOutcomesAsync(new Uri("https://bologna.selcuk.edu.tr/tr/Dersler/fen-aktuerya-aktuerya-lisans"), "38467");
            Assert.Equal(3, h.Calls);
            Assert.NotNull(list);
            Assert.Equal(2, list!.Count);
            Assert.Equal("Temel sayı kümelerini tanımlayabilme", list[0].Description);
            Assert.Equal("Çok İyi", list[0].Contribution);

            var h2 = new Handler { FailFirst = 5 };
            var svc2 = new SinavDegerlendirme.Api.Services.BolognaCatalogService(new HttpClient(h2), null!);
            Assert.Null(await svc2.FetchOutcomesAsync(new Uri("https://bologna.selcuk.edu.tr/tr/Dersler/x"), "1"));
            Assert.Equal(3, h2.Calls);
        }
        finally { SinavDegerlendirme.Api.Services.BolognaCatalogService.RetryDelays = old; }
    }
}
