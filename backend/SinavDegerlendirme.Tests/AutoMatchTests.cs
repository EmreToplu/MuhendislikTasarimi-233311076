using System.IO.Compression;
using System.Security;
using System.Text;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Tests;

/// <summary>Test için bellekte küçük .docx üretir. "#n " ile başlayan paragraf Word otomatik numaralı listesindedir.</summary>
internal static class Docx
{
    public static byte[] Make(params string[] paragraphs) => Make(paragraphs, null);

    public static byte[] Make(string[] paragraphs, string? header)
    {
        var body = new StringBuilder();
        foreach (var p in paragraphs)
        {
            if (p.StartsWith("#n "))
                body.Append($"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(p[3..])}</w:t></w:r></w:p>");
            else if (p.StartsWith("#l "))
                body.Append($"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"1\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(p[3..])}</w:t></w:r></w:p>");
            else
                body.Append($"<w:p><w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(p)}</w:t></w:r></w:p>");
        }
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("word/document.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document {ns}><w:body>{body}</w:body></w:document>");
            Add("word/numbering.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:numbering {ns}>" +
                "<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/></w:lvl>" +
                "<w:lvl w:ilvl=\"1\"><w:start w:val=\"1\"/><w:numFmt w:val=\"upperLetter\"/></w:lvl></w:abstractNum>" +
                "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>");
            if (header != null)
                Add("word/header1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:hdr {ns}><w:p><w:r><w:t>{SecurityElement.Escape(header)}</w:t></w:r></w:p></w:hdr>");
        }
        return ms.ToArray();
    }
}

public class DocxQuestionParserTests
{
    private static string[] Q(int n, string stem, params string[] opts) =>
        new[] { $"{n}. {stem}" }.Concat(opts.Select((o, i) => $"{(char)('A' + i)}) {o}")).ToArray();

    [Fact]
    public void Numarali_sorular_ve_siklar_okunur()
    {
        var doc = Docx.Make(Q(1, "Türkiye'nin başkenti neresidir?", "İstanbul", "Ankara", "İzmir")
            .Concat(Q(2, "2 + 2 kaçtır?", "3", "4", "5")).Concat(Q(3, "Hangisi bir renktir?", "Mavi", "Masa")).ToArray());
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(new[] { 1, 2, 3 }, b.Questions.Select(q => q.No));
        Assert.Equal("Türkiye'nin başkenti neresidir?", b.Questions[0].Stem);
        Assert.Equal(new[] { "İstanbul", "Ankara", "İzmir" }, b.Questions[0].Options);
    }

    [Fact]
    public void Soru_icinde_gecen_numarali_satirlar_soru_sayilmaz()
    {
        // 2. sorunun içinde "1." ve "3." ile başlayan öncül satırları var
        var doc = Docx.Make(
            Q(1, "İlk soru?", "a", "b")
            .Concat(new[] { "2. Aşağıdaki ifadeleri okuyunuz:", "1. Su 100 derecede kaynar.", "3. Buz 0 derecede erir.", "Hangileri doğrudur?", "A) Yalnız 1", "B) 1 ve 3" })
            .Concat(Q(3, "Üçüncü soru?", "x", "y"))
            .Concat(Q(4, "Dördüncü soru?", "x", "y")).ToArray());
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(new[] { 1, 2, 3, 4 }, b.Questions.Select(q => q.No));
        Assert.Contains("Su 100 derecede", b.Questions[1].Stem);
        Assert.Equal("Üçüncü soru?", b.Questions[2].Stem);
    }

    [Fact]
    public void Yonerge_listesi_kitapcik_ya_da_soru_sayilmaz()
    {
        var doc = Docx.Make(new[] { "Sınav kuralları:", "1. Süre 60 dakikadır.", "2. Hesap makinesi kullanılamaz." }
            .Concat(Q(1, "Birinci?", "a", "b")).Concat(Q(2, "İkinci?", "a", "b")).Concat(Q(3, "Üçüncü?", "a", "b")).Concat(Q(4, "Dördüncü?", "a", "b")).ToArray());
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(4, b.Questions.Count);
        Assert.Equal("Birinci?", b.Questions[0].Stem);
    }

    [Fact]
    public void Tek_dosyada_birden_fazla_kitapcik_reddedilir()
    {
        var doc = Docx.Make(new[] { "A KİTAPÇIĞI" }.Concat(Q(1, "Elma?", "a", "b")).Concat(Q(2, "Armut?", "a", "b"))
            .Concat(new[] { "Kitapçık Türü: B" }).Concat(Q(1, "Armut?", "a", "b")).Concat(Q(2, "Elma?", "a", "b")).ToArray());
        var ex = Assert.Throws<DocxParseException>(() => DocxQuestionParser.Parse(doc, "Vize_A.docx"));
        Assert.Contains("ayrı Word dosyası", ex.Message);
    }

    [Fact]
    public void Baslik_yoksa_numara_yeniden_baslarsa_reddedilir()
    {
        var a = Enumerable.Range(1, 5).SelectMany(i => Q(i, $"Soru metni {i}?", "a", "b"));
        var b = Enumerable.Range(1, 5).SelectMany(i => Q(i, $"Soru metni {6 - i}?", "a", "b"));
        var ex = Assert.Throws<DocxParseException>(() => DocxQuestionParser.Parse(Docx.Make(a.Concat(b).ToArray()), "Vize_A.docx"));
        Assert.Contains("1'den başlıyor", ex.Message);
    }

    [Fact]
    public void Tek_kitapcik_basligi_olan_dosya_okunur_harf_dosya_adindan()
    {
        var doc = Docx.Make(new[] { "B KİTAPÇIĞI" }.Concat(Q(1, "Elma?", "a", "b")).Concat(Q(2, "Armut?", "a", "b")).ToArray());
        var b = DocxQuestionParser.Parse(doc, "Vize_B.docx");
        Assert.Equal("B", b.Letter);
        Assert.Equal(2, b.Questions.Count);
        Assert.Empty(b.Warnings);
        var other = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal("A", other.Letter);
        Assert.Contains(other.Warnings, w => w.Contains("Dosya adında A"));
    }

    [Fact]
    public void Soru_N_bicimi_ve_ayni_satirdaki_siklar()
    {
        var doc = Docx.Make("Soru 1: 3 x 3 kaçtır? A) 6 B) 9 C) 12", "Soru 2: 10 / 2 kaçtır?", "A) 2   B) 5   C) 8");
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(2, b.Questions.Count);
        Assert.Equal("3 x 3 kaçtır?", b.Questions[0].Stem);
        Assert.Equal(new[] { "6", "9", "12" }, b.Questions[0].Options);
        Assert.Equal(new[] { "2", "5", "8" }, b.Questions[1].Options);
    }

    [Fact]
    public void Word_otomatik_numarali_liste_okunur()
    {
        var doc = Docx.Make("#n Birinci soru?", "#l cevap a", "#l cevap b", "#n İkinci soru?", "#l x", "#l y", "#n Üçüncü soru?", "#l x", "#l y");
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(new[] { 1, 2, 3 }, b.Questions.Select(q => q.No));
        Assert.Equal("İkinci soru?", b.Questions[1].Stem);
        Assert.Equal(new[] { "x", "y" }, b.Questions[1].Options);
    }

    [Fact]
    public void Ondalik_sayi_ile_baslayan_satir_soru_sayilmaz()
    {
        var doc = Docx.Make(Q(1, "Hangisi?", "a", "b").Concat(new[] { "2.5 kg un alınır." }).Concat(Q(2, "İkinci?", "a", "b")).ToArray());
        var b = DocxQuestionParser.Parse(doc, "Vize_A.docx");
        Assert.Equal(2, b.Questions.Count);
    }

    [Theory]
    [InlineData("Vize_A.docx", "A")]
    [InlineData("BIL101 Final_b.docx", "B")]
    [InlineData("Butunleme_C.DOCX", "C")]
    [InlineData("x_D.docx", "D")]
    [InlineData("Vize_E.docx", null)]
    [InlineData("Vize-A.docx", null)]
    [InlineData("Vize A.docx", null)]
    [InlineData("A_Vize.docx", null)]
    [InlineData("Vize_AB.docx", null)]
    [InlineData("Vize sinavi.docx", null)]
    public void Dosya_adi_kitapcik_harfiyle_bitmeli(string name, string? letter) =>
        Assert.Equal(letter, DocxQuestionParser.LetterFromFileName(name));

    [Fact]
    public void Kurala_uymayan_dosya_adi_reddedilir()
    {
        var ex = Assert.Throws<DocxParseException>(() => DocxQuestionParser.Parse(Docx.Make(Q(1, "x?", "a", "b")), "sinav.docx"));
        Assert.Contains("_A.docx", ex.Message);
    }

    [Fact]
    public void Gecersiz_dosya_anlasilir_hata_verir()
    {
        var ex = Assert.Throws<DocxParseException>(() => DocxQuestionParser.Parse(Encoding.UTF8.GetBytes("düz metin"), "x_A.docx"));
        Assert.Contains(".docx", ex.Message);
        var ex2 = Assert.Throws<DocxParseException>(() => DocxQuestionParser.Parse(Docx.Make("Merhaba", "Soru yok"), "y_A.docx"));
        Assert.Contains("soru bulunamadı", ex2.Message);
    }
}

public class QuestionMatcherTests
{
    private static ParsedQuestion P(int no, string stem, params string[] o) => new(no, stem, o.ToList());

    [Fact]
    public void Karisik_sirali_kitapciklar_eslesir_farkli_soru_acikta_kalir()
    {
        var a = new[]
        {
            P(1, "Türkiye'nin başkenti neresidir?", "İstanbul", "Ankara", "İzmir"),
            P(2, "Suyun kaynama noktası kaç derecedir?", "90", "100", "110"),
            P(3, "Hangisi bir memelidir?", "Yunus", "Köpek balığı", "Ahtapot"),
        };
        var b = new[]
        {
            P(1, "Suyun kaynama noktası kaç derecedir?", "110", "100", "90"),   // şıklar karışık
            P(2, "Hangisi bir sürüngendir?", "Kertenkele", "Kedi", "Kurbağa"),  // farklı soru
            P(3, "Türkiyenin başkenti neresidir ?", "İstanbul", "Ankara", "İzmir"), // yazım farkı
        };
        var (m, _) = QuestionMatcher.Match(a, b);
        Assert.Contains(m, x => x.RefNo == 1 && x.OtherNo == 3);
        Assert.Contains(m, x => x.RefNo == 2 && x.OtherNo == 1);
        Assert.DoesNotContain(m, x => x.RefNo == 3);
        Assert.DoesNotContain(m, x => x.OtherNo == 2);
    }

    [Fact]
    public void Ayni_kok_farkli_siklar_otomatik_eslesmez()
    {
        var s = QuestionMatcher.Similarity(
            P(1, "Aşağıdakilerden hangisi doğrudur?", "Dünya düzdür", "Ay bir gezegendir", "Güneş bir yıldızdır"),
            P(1, "Aşağıdakilerden hangisi doğrudur?", "Su yanıcıdır", "Demir mıknatısa yapışır", "Altın paslanır"));
        Assert.True(s < QuestionMatcher.AutoThreshold);
    }
}

public class GeminiServiceTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _f;
        public HttpRequestMessage? Last;
        public string? LastBody;
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) => _f = f;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Last = r;
            LastBody = r.Content == null ? null : await r.Content.ReadAsStringAsync(ct);
            return _f(r);
        }
    }

    private static (SinavDegerlendirme.Api.Services.GeminiService, FakeHandler) Make(int status, string body, string key = "test-key")
    {
        var h = new FakeHandler(_ => new HttpResponseMessage((System.Net.HttpStatusCode)status)
            { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        var svc = new SinavDegerlendirme.Api.Services.GeminiService(new HttpClient(h),
            new SinavDegerlendirme.Api.Services.GeminiOptions { ApiKey = key, FallbackModels = "", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SinavDegerlendirme.Api.Services.GeminiService>.Instance);
        return (svc, h);
    }

    private static readonly System.Text.Json.Nodes.JsonObject Schema = new() { ["type"] = "ARRAY" };

    private static async Task<SinavDegerlendirme.Api.Services.ApiException> Fails(int status, string body, string key = "test-key")
    {
        var (svc, _) = Make(status, body, key);
        return await Assert.ThrowsAsync<SinavDegerlendirme.Api.Services.ApiException>(() => svc.GenerateJsonAsync("x", Schema));
    }

    [Fact]
    public async Task Basarili_yanit_json_olarak_doner_ve_istek_dogru_kurulur()
    {
        var (svc, h) = Make(200, """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[{\"master_question_id\":1}]"}]}}]}""");
        var res = await svc.GenerateJsonAsync("istem", Schema);
        Assert.Equal("Gemini 3.8 Flash", res.ModelName);
        Assert.Empty(res.Notes);
        var node = res.Json;
        Assert.Equal(1, node[0]!["master_question_id"]!.GetValue<int>());
        Assert.Contains("gemini-3.8-flash:generateContent", h.Last!.RequestUri!.ToString());
        Assert.Contains("\"thinkingLevel\":\"low\"", h.LastBody);
        Assert.DoesNotContain("temperature", h.LastBody);
        Assert.Equal("test-key", h.Last.Headers.GetValues("x-goog-api-key").Single());
        Assert.Contains("\"responseMimeType\":\"application/json\"", h.LastBody);
    }

    [Fact]
    public async Task Alan_reddedilirse_sade_bicimle_yeniden_denenir()
    {
        int n = 0;
        var bodies = new List<string>();
        var h = new FakeHandler(r =>
        {
            bodies.Add(r.Content!.ReadAsStringAsync().Result);
            n++;
            return n < 3
                ? new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":{"code":400,"message":"Invalid JSON payload received. Unknown name","status":"INVALID_ARGUMENT"}}""") }
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[]"}]}}]}""") };
        });
        var svc = new SinavDegerlendirme.Api.Services.GeminiService(new HttpClient(h),
            new SinavDegerlendirme.Api.Services.GeminiOptions { ApiKey = "k", FallbackModels = "", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SinavDegerlendirme.Api.Services.GeminiService>.Instance);
        var schema = new System.Text.Json.Nodes.JsonObject { ["type"] = "ARRAY", ["items"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "OBJECT", ["propertyOrdering"] = new System.Text.Json.Nodes.JsonArray("a") } };
        var node = await svc.GenerateJsonAsync("x", schema);
        Assert.Equal(3, n);
        Assert.Contains("thinkingConfig", bodies[0]);
        Assert.DoesNotContain("thinkingConfig", bodies[1]);
        Assert.Contains("\"responseJsonSchema\":{\"type\":\"array\"", bodies[2]);
        Assert.DoesNotContain("propertyOrdering", bodies[2]);
    }

    [Fact]
    public async Task Gemini2_modelinde_eski_ayarlar_kullanilir()
    {
        var h = new FakeHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[]"}]}}]}""") });
        var svc = new SinavDegerlendirme.Api.Services.GeminiService(new HttpClient(h),
            new SinavDegerlendirme.Api.Services.GeminiOptions { ApiKey = "k", Model = "gemini-2.5-flash" },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SinavDegerlendirme.Api.Services.GeminiService>.Instance);
        await svc.GenerateJsonAsync("x", new System.Text.Json.Nodes.JsonObject { ["type"] = "ARRAY" });
        Assert.Contains("thinkingBudget", h.LastBody);
        Assert.Contains("temperature", h.LastBody);
    }

    [Fact] public async Task Model_kaldirildiysa_anlasilir_hata() =>
        Assert.Equal("GEMINI_MODEL_NOT_FOUND", (await Fails(404, """{"error":{"code":404,"message":"This model models/gemini-2.5-flash is no longer available to new users.","status":"NOT_FOUND"}}""")).Code);

    [Fact] public async Task Anahtar_yoksa_istek_gonderilmez() => Assert.Equal("GEMINI_KEY_MISSING", (await Fails(200, "{}", key: " ")).Code);
    [Fact] public async Task Gecersiz_anahtar() =>
        Assert.Equal("GEMINI_KEY_INVALID", (await Fails(400, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""")).Code);
    [Fact] public async Task Kota_doldu() => Assert.Equal("GEMINI_QUOTA", (await Fails(429, """{"error":{"code":429,"message":"Resource exhausted","status":"RESOURCE_EXHAUSTED"}}""")).Code);
    [Fact] public async Task Sunucu_hatasi() => Assert.Equal("GEMINI_SERVER", (await Fails(503, "overloaded")).Code);
    [Fact] public async Task Yarim_kalan_yanit() =>
        Assert.Equal("GEMINI_TRUNCATED", (await Fails(200, """{"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"[{\"a\":"}]}}]}""")).Code);
    [Fact] public async Task Gecersiz_json() =>
        Assert.Equal("GEMINI_BAD_JSON", (await Fails(200, """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"bu json değil"}]}}]}""")).Code);
    [Fact] public async Task Engellenen_istek() => Assert.Equal("GEMINI_BLOCKED", (await Fails(200, """{"promptFeedback":{"blockReason":"SAFETY"}}""")).Code);
    [Fact] public async Task Bos_yanit() => Assert.Equal("GEMINI_EMPTY", (await Fails(200, """{"candidates":[]}""")).Code);

    // ---------------- Model sırası ----------------
    private const string Ok = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[]"}]}}]}""";
    private const string DailyQuota = """{"error":{"code":429,"message":"You exceeded your current quota. Please retry in 19h43m54.8s.","status":"RESOURCE_EXHAUSTED","details":[{"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[{"quotaId":"GenerateRequestsPerDayPerProjectPerModel-FreeTier"}]},{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"71034s"}]}}""";

    /// <summary>Model adına göre (URL'den) yanıt veren sahte sunucu; çağrılan modelleri sırasıyla kaydeder.</summary>
    private static (SinavDegerlendirme.Api.Services.GeminiService, List<string>) Chain(Func<string, int, (int, string)> f, string fallbacks = "m2,m3")
    {
        var calls = new List<string>();
        var h = new FakeHandler(r =>
        {
            var model = System.Text.RegularExpressions.Regex.Match(r.RequestUri!.ToString(), @"models/([^:]+):").Groups[1].Value;
            calls.Add(model);
            var (st, body) = f(model, calls.Count(c => c == model));
            return new HttpResponseMessage((System.Net.HttpStatusCode)st) { Content = new StringContent(body) };
        });
        var svc = new SinavDegerlendirme.Api.Services.GeminiService(new HttpClient(h),
            new SinavDegerlendirme.Api.Services.GeminiOptions { ApiKey = "k", Model = "m1", FallbackModels = fallbacks, RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SinavDegerlendirme.Api.Services.GeminiService>.Instance);
        return (svc, calls);
    }

    private sealed class FakeOrder : SinavDegerlendirme.Api.Services.IAiModelSource
    {
        public IReadOnlyList<string>? Order; public int? Delay;
        public Task<IReadOnlyList<string>?> GetModelOrderAsync() => Task.FromResult(Order);
        public Task<int?> GetRetryDelayAsync() => Task.FromResult(Delay);
    }

    private static (SinavDegerlendirme.Api.Services.GeminiService, List<string>) WithOrder(FakeOrder src, Func<string, (int, string)> f)
    {
        var calls = new List<string>();
        var h = new FakeHandler(r =>
        {
            var model = System.Text.RegularExpressions.Regex.Match(r.RequestUri!.ToString(), @"models/([^:]+):").Groups[1].Value;
            calls.Add(model);
            var (st, body) = f(model);
            return new HttpResponseMessage((System.Net.HttpStatusCode)st) { Content = new StringContent(body) };
        });
        var svc = new SinavDegerlendirme.Api.Services.GeminiService(new HttpClient(h),
            new SinavDegerlendirme.Api.Services.GeminiOptions { ApiKey = "k", Model = "m1", FallbackModels = "m2", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SinavDegerlendirme.Api.Services.GeminiService>.Instance, null, null, src);
        return (svc, calls);
    }

    [Fact]
    public async Task Ayarlanan_sira_options_sirasinin_yerine_uygulanir()
    {
        var (svc, calls) = WithOrder(new FakeOrder { Order = new[] { "x2", "x1" }, Delay = 0 },
            m => m == "x2" ? (429, DailyQuota) : (200, Ok));
        var res = await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "x2", "x1" }, calls);
        Assert.Equal("x1", res.Model);
    }

    [Fact]
    public async Task Kapali_model_listede_olmadigindan_atlanir()
    {
        // Sağlayıcı yalnızca etkin olanları döndürür: m1 kapalı → doğrudan m2
        var (svc, calls) = WithOrder(new FakeOrder { Order = new[] { "m2" }, Delay = 0 }, _ => (200, Ok));
        await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "m2" }, calls);
    }

    [Fact]
    public async Task Kayit_yoksa_options_sirasi_kullanilir()
    {
        var (svc, calls) = WithOrder(new FakeOrder(), m => m == "m1" ? (429, DailyQuota) : (200, Ok));
        await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "m1", "m2" }, calls);
    }

    [Fact]
    public async Task Etkin_model_yoksa_GEMINI_NO_MODEL()
    {
        var (svc, calls) = WithOrder(new FakeOrder { Order = Array.Empty<string>() }, _ => (200, Ok));
        var ex = await Assert.ThrowsAsync<SinavDegerlendirme.Api.Services.ApiException>(() => svc.GenerateJsonAsync("x", Schema));
        Assert.Equal("GEMINI_NO_MODEL", ex.Code);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Kota_dolunca_beklemeden_siradaki_modele_gecilir()
    {
        var (svc, calls) = Chain((m, _) => m == "m1" ? (429, DailyQuota) : (200, Ok));
        var res = await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "m1", "m2" }, calls);
        Assert.Equal("m2", res.Model);
        Assert.Contains(res.Notes, n => n.Contains("M1 günlük ücretsiz hakkı dolmuş") && n.Contains("sıradaki modele"));
    }

    [Fact]
    public async Task Yogunlukta_bir_kez_yeniden_denenir_sonra_yedege_gecilir()
    {
        var (svc, calls) = Chain((m, _) => m == "m3" ? (200, Ok) : (503, """{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}"""));
        var res = await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "m1", "m1", "m2", "m2", "m3" }, calls);
        Assert.Equal("m3", res.Model);
        Assert.Equal(4, res.Notes.Count);
        Assert.Contains("yeniden denendi", res.Notes[0]);
    }

    [Fact]
    public async Task Yeniden_denemede_basarili_olursa_ayni_model_kullanilir()
    {
        var (svc, calls) = Chain((m, n) => n == 1 ? (503, "busy") : (200, Ok));
        var res = await svc.GenerateJsonAsync("x", Schema);
        Assert.Equal(new[] { "m1", "m1" }, calls);
        Assert.Equal("m1", res.Model);
    }

    [Fact]
    public async Task Gecersiz_anahtarda_diger_modeller_denenmez()
    {
        var (svc, calls) = Chain((_, _) => (400, """{"error":{"code":400,"message":"API key not valid.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}"""));
        var ex = await Assert.ThrowsAsync<SinavDegerlendirme.Api.Services.ApiException>(() => svc.GenerateJsonAsync("x", Schema));
        Assert.Equal("GEMINI_KEY_INVALID", ex.Code);
        Assert.Equal(new[] { "m1" }, calls);
    }

    [Fact]
    public async Task Tum_modellerin_kotasi_dolunca_yenilenme_zamani_soylenir()
    {
        var (svc, calls) = Chain((_, _) => (429, DailyQuota));
        var ex = await Assert.ThrowsAsync<SinavDegerlendirme.Api.Services.ApiException>(() => svc.GenerateJsonAsync("x", Schema));
        Assert.Equal(new[] { "m1", "m2", "m3" }, calls);
        Assert.Equal("GEMINI_QUOTA", ex.Code);
        Assert.Equal(71034, ex.RetryAfterSeconds);
        Assert.Contains("Tüm modellerin (M1, M2, M3) ücretsiz kullanım hakkı doldu", ex.Message);
        Assert.Contains("19 saat 43 dakika", ex.Message);
    }

    [Fact]
    public async Task Bicimi_hatali_yanitta_siradaki_model_denenir()
    {
        var (svc, calls) = Chain((m, _) => (200, m == "m1"
            ? """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{}"}]}}]}""" : Ok));
        var res = await svc.GenerateJsonAsync("x", Schema, n => n as System.Text.Json.Nodes.JsonArray
            ?? throw new SinavDegerlendirme.Api.Services.ApiException(502, "liste değil") { Code = "GEMINI_BAD_SHAPE" });
        Assert.Equal(new[] { "m1", "m2" }, calls);
        Assert.Equal("m2", res.Model);
    }

    [Fact]
    public void Model_adi_okunur_bicimde()
    {
        Assert.Equal("Gemini 3.5 Flash Lite", SinavDegerlendirme.Api.Services.GeminiService.DisplayName("gemini-3.5-flash-lite"));
    }
}

public class CombinedStatsTests
{
    private static SinavDegerlendirme.Api.Dtos.QuestionStatDto Q(int no, double rate, int a, int b) =>
        new(no, "A", rate, new Dictionary<string, int> { ["A"] = a, ["B"] = b }, 5, rate / 20);

    [Fact]
    public void Tumu_A_sirasiyla_kitapciklari_birlestirir()
    {
        var A = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 10, new() { Q(1, 80, 8, 2), Q(2, 50, 5, 5) });
        var B = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("B", 30, new() { Q(1, 20, 6, 24), Q(2, 100, 30, 0) });
        var links = new Dictionary<string, Dictionary<int, int>> { ["B"] = new() { [1] = 2, [2] = 1 } };
        var (all, notes, missing) = SinavDegerlendirme.Api.Services.ReportService.CombinedStats(new() { A, B }, links);
        Assert.Empty(notes);
        Assert.Empty(missing);
        Assert.Equal(40, all!.StudentCount);
        Assert.Equal(95, all.Questions[0].CorrectRate);   // (80*10 + 100*30) / 40
        Assert.Equal(27.5, all.Questions[1].CorrectRate); // (50*10 + 20*30) / 40
        Assert.Equal(38, all.Questions[0].Choices["A"]);  // 8 + 30
    }

    [Fact]
    public void Tumu_sik_sirasi_farkli_kitapcigi_dogru_harfe_cevirerek_toplar()
    {
        // A-1'in doğrusu A. B-2 aynı soru ama şıkları ters: B'nin B şıkkı A'nın A şıkkıdır ("BA")
        var A = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 10, new() { Q(1, 80, 8, 2) });
        var B = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("B", 30, new() { Q(1, 0, 0, 0), Q(2, 70, 9, 21) });
        var links = new Dictionary<string, Dictionary<int, int>> { ["B"] = new() { [1] = 2 } };
        var maps = new Dictionary<string, Dictionary<int, string>> { ["B"] = new() { [2] = "BA" } };
        var (all, _, _) = SinavDegerlendirme.Api.Services.ReportService.CombinedStats(new() { A, B }, links, maps);
        Assert.Equal(8 + 21, all!.Questions[0].Choices["A"]); // B'de "B" işaretleyen 21 kişi A'nın A şıkkını seçmiş
        Assert.Equal(2 + 9, all.Questions[0].Choices["B"]);
        // karşılık yoksa eski davranış: aynı harf
        var (plain, _, _) = SinavDegerlendirme.Api.Services.ReportService.CombinedStats(new() { A, B }, links);
        Assert.Equal(8 + 9, plain!.Questions[0].Choices["A"]);
    }

    [Fact]
    public void Sik_karsiligi_bilinmeyen_harf_ve_bos_aynen_kalir()
    {
        var r = SinavDegerlendirme.Api.Services.ReportService.RemapChoices(
            new Dictionary<string, int> { ["A"] = 1, ["B"] = 2, ["C"] = 3, ["Boş"] = 4 }, "C?A");
        Assert.Equal(1, r["C"]);  // A → C
        Assert.Equal(2, r["B"]);  // "?" → aynı harf
        Assert.Equal(3, r["A"]);  // C → A
        Assert.Equal(4, r["Boş"]);
    }

    [Fact]
    public void Karsiligi_bilinmeyen_kitapcik_katilmaz_ve_not_dusulur()
    {
        var A = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 10, new() { Q(1, 80, 8, 2) });
        var B = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("B", 30, new() { Q(1, 20, 6, 24) });
        var (all, notes, _) = SinavDegerlendirme.Api.Services.ReportService.CombinedStats(new() { A, B }, new());
        Assert.Equal(80, all!.Questions[0].CorrectRate);
        Assert.Contains(notes, n => n.Contains("B kitapçığının"));
    }

    [Fact]
    public void Eslesmeyen_A_sorusu_sifir_gosterilir_ve_belirtilir()
    {
        var A = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 10, new() { Q(1, 80, 8, 2), Q(2, 50, 5, 5) });
        var B = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("B", 30, new() { Q(1, 20, 6, 24), Q(2, 100, 30, 0) });
        var links = new Dictionary<string, Dictionary<int, int>> { ["B"] = new() { [1] = 2 } }; // A-2 ve B-1 karşılıksız
        var (all, notes, missing) = SinavDegerlendirme.Api.Services.ReportService.CombinedStats(new() { A, B }, links);
        Assert.Equal(new[] { 2 }, missing);
        Assert.Equal(0, all!.Questions[1].CorrectRate);
        Assert.Equal(95, all.Questions[0].CorrectRate);
        Assert.Contains(notes, n => n.Contains("A kitapçığındaki 2. soru diğer kitapçıklarla eşleşmediği için farklı soru sayılmıştır"));
        Assert.Contains(notes, n => n.Contains("B kitapçığındaki 1. soru yalnızca o kitapçıkta"));
    }
}

public class CoverageTests
{
    private static System.Text.Json.Nodes.JsonNode Arr(params int[] ids) =>
        new System.Text.Json.Nodes.JsonArray(ids.Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["master_question_id"] = i }).ToArray());

    [Fact]
    public void Sorularin_yarisindan_azi_donerse_siradaki_model_denenir()
    {
        var ids = Enumerable.Range(1, 35).ToHashSet();
        var ex = Assert.Throws<SinavDegerlendirme.Api.Services.ApiException>(() => SinavDegerlendirme.Api.Services.AutoMatchService.ExpectCoverage(Arr(1, 2, 3, 99), ids));
        Assert.Equal("GEMINI_INCOMPLETE", ex.Code);
        Assert.Contains("yalnızca 3", ex.Message);
    }

    [Fact]
    public void Yaridan_fazlasi_donerse_kabul_edilir() =>
        Assert.NotNull(SinavDegerlendirme.Api.Services.AutoMatchService.ExpectCoverage(Arr(Enumerable.Range(1, 20).ToArray()), Enumerable.Range(1, 35).ToHashSet()));
}

public class RangesTests
{
    [Theory]
    [InlineData(new[] { 5 }, "5.")]
    [InlineData(new[] { 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80 }, "61–80.")]
    [InlineData(new[] { 3, 61, 62, 63, 80 }, "3., 61–63. ve 80.")]
    [InlineData(new[] { 4, 5 }, "4., 5.")]
    public void Ardisik_numaralar_aralik_olarak_yazilir(int[] xs, string expected) =>
        Assert.Equal(expected, SinavDegerlendirme.Api.Services.ReportService.Ranges(xs).Replace("\u2060", ""));
}

public class ExamAnalysisPromptTests
{
    [Fact]
    public void Iptal_soru_celdirici_ya_da_dusuk_soru_sayilmaz()
    {
        var course = new SinavDegerlendirme.Api.Domain.Course { Code = "BIL101", Name = "Programlama" };
        var exam = new SinavDegerlendirme.Api.Domain.Exam { Course = course, Type = SinavDegerlendirme.Api.Domain.ExamType.Vize };
        SinavDegerlendirme.Api.Dtos.QuestionStatDto Q(int no, string key, double rate, Dictionary<string, int> ch) => new(no, key, rate, ch, 5, rate / 20);
        var bk = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 100, new()
        {
            Q(1, "B", 60, new() { ["A"] = 10, ["B"] = 60, ["C"] = 30 }),
            Q(2, "AC", 70, new() { ["A"] = 40, ["C"] = 30, ["D"] = 30 }),
            Q(13, "Tümü", 100, new() { ["A"] = 75, ["B"] = 5, ["C"] = 7, ["D"] = 6, ["E"] = 6, ["Boş"] = 1 }),
            Q(4, "A", 50, new() { ["A"] = 50, ["E"] = 50 }),
            Q(5, "A", 80, new() { ["A"] = 80, ["E"] = 20 }),
        });
        var report = new SinavDegerlendirme.Api.Dtos.ReportDto(null!, new(100, 60, 60, 10, 40, 90), 0, new(), new() { bk }, new(), new(), "ABCDE");
        var p = SinavDegerlendirme.Api.Services.ExamAnalysisService.BuildPrompt(exam, report);
        Assert.Contains("S13: iptal edilmiş soru — tüm öğrencilere doğru sayıldı", p);
        Assert.DoesNotContain("S13: %100", p);
        Assert.DoesNotContain("en çok seçilen yanlış şık A %75", p);
        Assert.Contains("S2: %70 doğru (iptal edildi; A ve C şıkları doğru kabul edildi), en çok seçilen yanlış şık D %30", p);
        Assert.Contains("YALNIZCA", p);
    }

    [Fact]
    public void Istem_celdirici_ve_en_dusuk_sorulari_icerir()
    {
        var course = new SinavDegerlendirme.Api.Domain.Course { Code = "BIL101", Name = "Programlama" };
        var exam = new SinavDegerlendirme.Api.Domain.Exam { Course = course, Type = SinavDegerlendirme.Api.Domain.ExamType.Vize };
        SinavDegerlendirme.Api.Dtos.QuestionStatDto Q(int no, double rate, Dictionary<string, int> ch) => new(no, "A", rate, ch, 5, rate / 20);
        var bk = new SinavDegerlendirme.Api.Dtos.BookletStatsDto("A", 10, new()
        {
            Q(1, 30, new() { ["A"] = 3, ["B"] = 6, ["Boş"] = 1 }),   // çeldirici: B %60 > %30
            Q(2, 70, new() { ["A"] = 7, ["C"] = 3 }),                // çeldirici değil
            Q(3, 90, new() { ["A"] = 9, ["D"] = 1 }),
            Q(4, 80, new() { ["A"] = 8, ["D"] = 2 }),
            Q(5, 60, new() { ["A"] = 6, ["E"] = 4 }),
        });
        var outcomes = new List<SinavDegerlendirme.Api.Dtos.OutcomeStatDto> { new("ÖÇ1", "Döngüleri kullanır", new[] { 1 }, 30, new()) };
        var report = new SinavDegerlendirme.Api.Dtos.ReportDto(null!, new(10, 60, 60, 10, 40, 90), 0, new(), new() { bk }, outcomes, new(), "ABCDE");
        var p = SinavDegerlendirme.Api.Services.ExamAnalysisService.BuildPrompt(exam, report);
        Assert.Contains("S1: %30 doğru (doğru şık A), en çok seçilen yanlış şık B %60 (doğru şıktan fazla seçilmiş)", p);
        Assert.DoesNotContain("S2: %70 doğru (doğru şık A), en çok seçilen yanlış şık C %30 (doğru", p);
        Assert.Contains("S1 (%30) → ÖÇ1 [1]: Döngüleri kullanır", p);   // [YZ] çıktı yanında öncelik
        Assert.Contains("ders içi performans çalışmalarına", p);
    }
}
