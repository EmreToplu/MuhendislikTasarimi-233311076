using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Services;
using Xunit;

namespace SinavDegerlendirme.Tests;

// 13.12.2026: Karma sınavın raporu (madde analizi) IndexOutOfRangeException ile açılmıyordu: soru sayısı olarak sınavın tamamı
// kullanılıyordu, oysa cevap anahtarı ve optik cevaplar yalnızca çoktan seçmeli (ilk K) kısmı tutar.
public class KarmaRaporTests
{
    private static (Exam Exam, List<ExamResult> Present, Dictionary<int, OpticalRecord> Recs) Karma(int booklets)
    {
        // 4 çoktan seçmeli (soru başına 15) + 2 açık uçlu (20'şer) = 100
        var e = new Exam { Method = ExamMethod.Mixed, QuestionCount = 6, McQuestionCount = 4, TotalPoints = 100,
                           QuestionPoints = new double[] { 15, 15, 15, 15, 20, 20 }, BookletCount = booklets };
        e.AnswerKeys.Add(new AnswerKey { Booklet = "A", Answers = new[] { "A", "B", "C", "D" } });
        if (booklets > 1) e.AnswerKeys.Add(new AnswerKey { Booklet = "B", Answers = new[] { "D", "C", "B", "A" } });
        var recs = new Dictionary<int, OpticalRecord>();
        var present = new List<ExamResult>();
        string[] answersA = { "ABCD", "ABCA", "ABAA", "AAAA", "DDDD", "ABCD", "ABCC", "CBCD" };
        for (int i = 0; i < answersA.Length; i++)
        {
            var bk = booklets > 1 && i % 2 == 1 ? "B" : "A";
            // B kitapçığında sorular ters sırada: aynı öğrenci aynı soruları B'nin sırasıyla cevaplar
            var ans = bk == "A" ? answersA[i] : new string(answersA[i].Reverse().Select(c => "ABCD"[3 - "ABCD".IndexOf(c)]).ToArray());
            recs[i + 1] = new OpticalRecord { Id = i + 1, Booklet = bk, Answers = ans };
            present.Add(new ExamResult { Id = i + 1, StudentNo = "25" + i, OpticalRecordId = i + 1, Absent = false, QuestionScores = new double[] { 10 + i, 5 } });
        }
        return (e, present, recs);
    }

    [Fact]
    public void Karma_sinavin_madde_analizi_yalnizca_coktan_secmeli_kismi_kapsar()
    {
        var (e, present, recs) = Karma(1);
        var (per, all) = ReportAnalytics.Items(e, present, recs, new List<BookletStatsDto>(), new(), new());
        var items = Assert.Single(per).Value;
        Assert.Equal(new[] { 1, 2, 3, 4 }, items.Select(i => i.QuestionNo));
        Assert.Null(all);
    }

    [Fact]
    public void Iki_kitapcikli_karma_sinavda_tumu_sekmesi_de_hesaplanir()
    {
        var (e, present, recs) = Karma(2);
        var booklets = new List<BookletStatsDto>
        {
            new("A", 4, new()), new("B", 4, new()),
        };
        var links = new Dictionary<string, Dictionary<int, int>> { ["B"] = new() { [1] = 4, [2] = 3, [3] = 2, [4] = 1 } };
        var (per, all) = ReportAnalytics.Items(e, present, recs, booklets, links, new());
        Assert.Equal(2, per.Count);
        Assert.All(per.Values, v => Assert.Equal(4, v.Count));
        Assert.NotNull(all);
        Assert.Equal(4, all!.Count);
    }
}
