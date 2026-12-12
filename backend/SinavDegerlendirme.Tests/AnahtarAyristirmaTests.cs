using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

/// <summary>
/// [YZ] Cevap anahtarını soru kitapçığındaki işaretlerden ayrıştırma: biçimli metin çıkarma, işaretsiz belgede yapay zekâya
/// gidilmemesi, yanıtın anahtara yazılması ve kitapçık tamamlama. Yapay zekâ soru çözmez.
/// </summary>
public class AnahtarAyristirmaTests
{
    private const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static byte[] Docx(string body, string? styles = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Put("word/document.xml", $"<?xml version=\"1.0\"?><w:document {Ns}><w:body>{body}</w:body></w:document>");
            if (styles != null) Put("word/styles.xml", $"<?xml version=\"1.0\"?><w:styles {Ns}>{styles}</w:styles>");
        }
        return ms.ToArray();
    }

    private static string P(string text, string rPr = "", string pPr = "") =>
        $"<w:p>{(pPr.Length > 0 ? $"<w:pPr>{pPr}</w:pPr>" : "")}<w:r>{(rPr.Length > 0 ? $"<w:rPr>{rPr}</w:rPr>" : "")}<w:t xml:space=\"preserve\">{text}</w:t></w:r></w:p>";

    private static string Question(int no, string stem, string[] options, int markedIndex = -1, string rPr = "<w:b/>")
    {
        var sb = new StringBuilder(P($"{no}. {stem}"));
        for (int i = 0; i < options.Length; i++)
            sb.Append(P($"{(char)('A' + i)}) {options[i]}", i == markedIndex ? rPr : ""));
        return sb.ToString();
    }

    private static readonly string[] Capitals = { "İstanbul", "İzmir", "Ankara", "Bursa" };

    // ------------------------------------------------------------------ (a) biçimli metin
    [Fact]
    public void Kalin_sik_etiketle_sarilir()
    {
        var text = DocxQuestionParser.ExtractMarkedText(Docx(Question(1, "Türkiye'nin başkenti neresidir?", Capitals, 2)));
        Assert.Contains("[KALIN]C) Ankara[/KALIN]", text);
        Assert.DoesNotContain("[KALIN]A)", text);
        Assert.Contains("1. Türkiye'nin başkenti neresidir?\nA) İstanbul", text);
    }

    [Fact]
    public void Komsu_ayni_bicimli_kosular_birlesir_ve_stilden_gelen_kalin_okunur()
    {
        var styles = "<w:style w:type=\"character\" w:styleId=\"Dogru\"><w:rPr><w:b/></w:rPr></w:style>";
        var body = P("1. Soru?") +
                   "<w:p><w:r><w:t xml:space=\"preserve\">A) </w:t></w:r><w:r><w:rPr><w:rStyle w:val=\"Dogru\"/></w:rPr><w:t xml:space=\"preserve\">Ank</w:t></w:r>" +
                   "<w:r><w:rPr><w:b/></w:rPr><w:t>ara</w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t xml:space=\"preserve\"> </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>Kenti</w:t></w:r></w:p>";
        var text = DocxQuestionParser.ExtractMarkedText(Docx(body, styles));
        Assert.Contains("A) [KALIN]Ankara Kenti[/KALIN]", text);
    }

    [Fact]
    public void Alti_cizili_vurgu_zemin_ve_renk_etiketlenir()
    {
        Assert.Contains("[ALTI_ÇİZİLİ]C) Ankara[/ALTI_ÇİZİLİ]",
            DocxQuestionParser.ExtractMarkedText(Docx(Question(1, "Başkent?", Capitals, 2, "<w:u w:val=\"single\"/>"))));
        Assert.Contains("[VURGU]B) İzmir[/VURGU]",
            DocxQuestionParser.ExtractMarkedText(Docx(Question(1, "Başkent?", Capitals, 1, "<w:highlight w:val=\"yellow\"/>"))));
        Assert.Contains("[VURGU]D) Bursa[/VURGU]",
            DocxQuestionParser.ExtractMarkedText(Docx(Question(1, "Başkent?", Capitals, 3, "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"FFFF00\"/>"))));
        Assert.Contains("[RENK:#C00000]C) Ankara[/RENK]",
            DocxQuestionParser.ExtractMarkedText(Docx(Question(1, "Başkent?", Capitals, 2, "<w:color w:val=\"C00000\"/>"))));
        // paragraf zemini
        Assert.Contains("[VURGU]A) İstanbul[/VURGU]",
            DocxQuestionParser.ExtractMarkedText(Docx(P("A) İstanbul", pPr: "<w:shd w:val=\"clear\" w:fill=\"D9D9D9\"/>"))));
        // siyah, otomatik renk, beyaz zemin ve kapatılmış kalın etiketlenmez
        var plain = DocxQuestionParser.ExtractMarkedText(Docx(
            P("A) x", "<w:color w:val=\"000000\"/>") + P("B) y", "<w:color w:val=\"auto\"/><w:shd w:val=\"clear\" w:fill=\"FFFFFF\"/>") + P("C) z", "<w:b w:val=\"0\"/>")));
        Assert.DoesNotContain("[", plain);
        Assert.False(DocxQuestionParser.HasAnswerHints(plain));
    }

    [Fact]
    public void Tablo_satir_ve_hucreleriyle_korunur()
    {
        string Cell(string t, string rPr = "") => $"<w:tc>{P(t, rPr)}</w:tc>";
        var body = P("Cevap Anahtarı") +
                   $"<w:tbl><w:tr>{Cell("1")}{Cell("2")}{Cell("3")}</w:tr><w:tr>{Cell("A")}{Cell("C", "<w:b/>")}{Cell("D")}</w:tr></w:tbl>";
        var text = DocxQuestionParser.ExtractMarkedText(Docx(body));
        Assert.Contains("[TABLO]\n| 1 | 2 | 3 |\n| A | [KALIN]C[/KALIN] | D |\n[/TABLO]", text);
    }

    [Fact]
    public void Sembol_yazi_tipindeki_isaret_okunur()
    {
        var body = "<w:p><w:r><w:t xml:space=\"preserve\">C) Ankara </w:t></w:r><w:r><w:sym w:font=\"Wingdings\" w:char=\"F0FC\"/></w:r></w:p>";
        var text = DocxQuestionParser.ExtractMarkedText(Docx(body));
        Assert.Contains("C) Ankara ✓", text);
        Assert.True(DocxQuestionParser.HasAnswerHints(text));
    }

    [Fact]
    public void Cevap_izi_kurallari()
    {
        Assert.True(DocxQuestionParser.HasAnswerHints("1. Soru\nA) x\nCevap: B"));
        Assert.True(DocxQuestionParser.HasAnswerHints("1-A 2-C 3-D 4-B"));
        Assert.True(DocxQuestionParser.HasAnswerHints("C) Ankara (*)"));
        Assert.False(DocxQuestionParser.HasAnswerHints("1. Soru?\nA) 3 B) 4\n2. Soru?\nA) 5 B) 6\n3. Soru?\nA) 7 B) 8"));
    }

    // ------------------------------------------------------------------ sahte Gemini
    private sealed class FakeGemini : HttpMessageHandler
    {
        public readonly List<string> Prompts = new();
        private readonly Func<string, JsonObject> _answer;
        public FakeGemini(Func<string, JsonObject> answer) => _answer = answer;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = await r.Content!.ReadAsStringAsync(ct);
            var prompt = JsonNode.Parse(body)!["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>();
            lock (Prompts) Prompts.Add(prompt);
            var envelope = new JsonObject
            {
                ["candidates"] = new JsonArray(new JsonObject
                {
                    ["finishReason"] = "STOP",
                    ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = _answer(prompt).ToJsonString() }) },
                }),
            };
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(envelope.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    private static AnswerKeyAiService Service(FakeGemini h)
    {
        var gemini = new GeminiService(new HttpClient(h), new GeminiOptions { ApiKey = "k", FallbackModels = "", RetryDelaySeconds = 0 },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance);
        return new AnswerKeyAiService(null!, gemini, Microsoft.Extensions.Logging.Abstractions.NullLogger<AnswerKeyAiService>.Instance, new QuestionFileStore());
    }

    private static ExamQuestionFile File(string booklet, byte[] data) => new()
    {
        Booklet = booklet, FileName = $"Vize_{booklet}.docx", Data = data,
        ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    };

    private static JsonObject Item(int no, string? cevap, string kaynak, bool emin = true) =>
        new() { ["no"] = no, ["cevap"] = cevap, ["kaynak"] = kaynak, ["emin"] = emin, ["not"] = null };

    private static JsonObject Answer(string method, params JsonObject[] items) =>
        new() { ["isaretleme_yontemi"] = method, ["sorular"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()) };

    // ------------------------------------------------------------------ (b) işaretsiz belge
    [Fact]
    public async Task Isaretsiz_belgede_yapay_zekaya_gidilmez_ve_AI_KEY_NO_ANSWERS_doner()
    {
        var h = new FakeGemini(_ => Answer("yok"));
        var docx = Docx(Question(1, "Türkiye'nin başkenti neresidir?", Capitals) + Question(2, "En büyük gezegen hangisidir?", new[] { "Mars", "Jüpiter", "Venüs", "Dünya" }));
        var exam = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = 2 };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Service(h).ExtractMarkedKeyAsync(exam, new() { File("A", docx) }));
        Assert.Equal(422, ex.StatusCode);
        Assert.Equal("AI_KEY_NO_ANSWERS", ex.Code);
        Assert.Contains("Yapay zekâ soruları çözmez", ex.Message);
        Assert.Empty(h.Prompts);
    }

    [Fact]
    public async Task Yapay_zeka_hicbir_cevap_bulamazsa_AI_KEY_NO_ANSWERS()
    {
        var h = new FakeGemini(_ => Answer("yok", Item(1, null, "yok", false), Item(2, null, "yok", false)));
        var docx = Docx(P("SINAV SORULARI", "<w:b/>") + Question(1, "Başkent?", Capitals) + Question(2, "Gezegen?", new[] { "Mars", "Jüpiter" }));
        var exam = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = 2 };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Service(h).ExtractMarkedKeyAsync(exam, new() { File("A", docx) }));
        Assert.Equal("AI_KEY_NO_ANSWERS", ex.Code);
        Assert.Single(h.Prompts);
    }

    // ------------------------------------------------------------------ (c) yanıt anahtara yazılır
    [Fact]
    public async Task Yanit_anahtar_satirlarina_yazilir_kaynak_yok_bos_kalir()
    {
        var h = new FakeGemini(_ => Answer("Doğru şık kalın yazılmış",
            Item(1, "C", "kalin"), Item(2, "B", "yok", false), Item(3, "a", "alti_cizili")));
        var docx = Docx(Question(1, "Türkiye'nin başkenti neresidir?", Capitals, 2)
                        + Question(2, "En büyük gezegen hangisidir?", new[] { "Mars", "Jüpiter", "Venüs", "Dünya" })
                        + Question(3, "Suyun kaynama noktası kaç derecedir?", new[] { "100", "90", "80", "70" }));
        var exam = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = 3 };
        var res = await Service(h).ExtractMarkedKeyAsync(exam, new() { File("A", docx) });

        var prompt = Assert.Single(h.Prompts);
        Assert.Contains("SORU ÇÖZME", prompt);
        Assert.Contains("[KALIN]C) Ankara[/KALIN]", prompt);
        Assert.Contains("Sınavda 3 soru var", prompt);

        var b = Assert.Single(res.Booklets);
        Assert.Equal(new[] { 1, 2, 3 }, b.Questions.Select(q => q.No));
        Assert.Equal("C", b.Questions[0].Correct);
        Assert.Equal("kalin", b.Questions[0].Source);
        Assert.Null(b.Questions[0].Warning);
        Assert.Equal(4, b.Questions[0].Options.Count);
        Assert.Null(b.Questions[1].Correct);                  // kaynak "yok": boş
        Assert.Null(b.Questions[1].Source);
        Assert.Equal("A", b.Questions[2].Correct);            // altı çizili bildirildi ama belgede yok: emin değil
        Assert.Contains("belgede bulunamadı", b.Questions[2].Warning);
        Assert.Contains(b.Warnings, w => w.Contains("2. sorunun cevabı belgede bulunamadı"));
        Assert.True(res.IsMultipleChoice);
        Assert.Contains(res.Notes, n => n.Contains("Doğru şık kalın yazılmış"));
    }

    [Fact]
    public void Eksik_soru_numaralari_okunur_bicimde_yazilir()
    {
        Assert.Equal("5, 12 ve 17", AnswerKeyAiService.JoinNos(new[] { 5, 12, 17 }));
        Assert.Equal("4", AnswerKeyAiService.JoinNos(new[] { 4 }));
    }

    [Fact]
    public void Karma_sinavda_istem_yalnizca_optik_sorulari_ister()
    {
        var prompt = AnswerKeyAiService.KeyPrompt(5, true, null);
        Assert.Contains("1–5 numaralı soruları çoktan seçmelidir", prompt);
        Assert.Contains("ekteki PDF", prompt);
        Assert.Equal(5, AnswerKeyAiService.McCount(new Exam { Method = ExamMethod.Mixed, QuestionCount = 8, McQuestionCount = 5 }));
    }

    // ------------------------------------------------------------------ (d) kitapçık tamamlama
    [Fact]
    public async Task Isaretsiz_kitapcik_diger_kitapciktan_karisik_siklarla_tamamlanir()
    {
        var q1 = ("Türkiye'nin başkenti neresidir?", new[] { "İstanbul", "İzmir", "Ankara", "Bursa" });
        var q2 = ("Güneş sistemindeki en büyük gezegen hangisidir?", new[] { "Mars", "Jüpiter", "Venüs", "Merkür" });
        var q3 = ("Suyun deniz seviyesindeki kaynama noktası kaç derecedir?", new[] { "90", "80", "100", "120" });
        // A: doğru şıklar kalın (C, B, C)
        var a = Docx(Question(1, q1.Item1, q1.Item2, 2) + Question(2, q2.Item1, q2.Item2, 1) + Question(3, q3.Item1, q3.Item2, 2));
        // B: işaretsiz, soru sırası ve şık sırası farklı
        var b = Docx(Question(1, q3.Item1, new[] { "100", "120", "90", "80" })
                     + Question(2, q1.Item1, new[] { "Bursa", "Ankara", "İzmir", "İstanbul" })
                     + Question(3, q2.Item1, new[] { "Merkür", "Venüs", "Mars", "Jüpiter" }));
        var h = new FakeGemini(_ => Answer("kalın şık", Item(1, "C", "kalin"), Item(2, "B", "kalin"), Item(3, "C", "kalin")));
        var exam = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = 3, BookletCount = 2 };
        var res = await Service(h).ExtractMarkedKeyAsync(exam, new() { File("A", a), File("B", b) });

        Assert.Single(h.Prompts);                             // B işaretsiz: yapay zekâya gitmez
        var ba = res.Booklets.Single(x => x.Booklet == "A");
        Assert.Equal(new[] { "C", "B", "C" }, ba.Questions.Select(q => q.Correct));
        var bb = res.Booklets.Single(x => x.Booklet == "B");
        Assert.Equal(new[] { "A", "B", "D" }, bb.Questions.Select(q => q.Correct));
        Assert.All(bb.Questions, q => Assert.Equal(AnswerKeyAiService.SourceMatched, q.Source));
        Assert.All(bb.Questions, q => Assert.Contains("A kitapçığından eşleştirildi", q.Warning));
        Assert.Contains(bb.Warnings, w => w.Contains("A kitapçığından soru eşleştirmesiyle aktarıldı"));
    }
}
