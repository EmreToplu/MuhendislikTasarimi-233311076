using System.Collections.Concurrent;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// Soru dosyaları (PDF/Word) veritabanına yazılmaz: yalnızca sunucu belleğinde, sınav girişi süresince tutulur
/// (cevap anahtarını yapay zekâyla çıkarmak için). Sınav tamamlanınca ya da sıfırlanınca silinir; en geç
/// <see cref="Lifetime"/> sonra ve sunucu yeniden başlayınca kendiliğinden düşer (gerekirse dosya yeniden yüklenir).
/// </summary>
public class QuestionFileStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private readonly ConcurrentDictionary<int, (DateTime At, Dictionary<string, ExamQuestionFile> Files)> _byExam = new();

    private void Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var (id, v) in _byExam)
            if (now - v.At > Lifetime) _byExam.TryRemove(id, out _);
    }

    public List<ExamQuestionFile> Get(int examId)
    {
        Sweep();
        return _byExam.TryGetValue(examId, out var v) ? v.Files.Values.OrderBy(f => f.Booklet).ToList() : new();
    }

    /// <summary>Kitapçık başına bir dosya; aynı kitapçığın eskisinin yerine geçer. replaceAll: önceki dosyaların hepsi silinir.</summary>
    public void Put(int examId, IEnumerable<ExamQuestionFile> files, bool replaceAll)
    {
        Sweep();
        _byExam.AddOrUpdate(examId,
            _ => (DateTime.UtcNow, files.ToDictionary(f => f.Booklet)),
            (_, cur) =>
            {
                var d = replaceAll ? new Dictionary<string, ExamQuestionFile>() : new Dictionary<string, ExamQuestionFile>(cur.Files);
                var next = d.Count == 0 ? 1 : d.Values.Max(f => f.Id) + 1;
                foreach (var f in files) { f.Id = next++; d[f.Booklet] = f; }
                return (DateTime.UtcNow, d);
            });
    }

    public void Clear(int examId)
    {
        _byExam.TryRemove(examId, out _);
        _figures.TryRemove(examId, out _);
        foreach (var k in _questions.Keys.Where(k => k.StartsWith($"{examId}:"))) _questions.TryRemove(k, out _);
    }

    // [YZ] 13.12.2026: PDF'ten yapay zekâyla okunan sorular. Aynı dosya (içeriğin özetiyle) ikinci kez okunmaz:
    // cevap anahtarı adımında okunan kitapçık, öğrenme çıktısı eşleştirmesinde ve yeniden denemede beklemeden gelir.
    private readonly ConcurrentDictionary<string, (DateTime At, List<ParsedQuestion> Questions)> _questions = new();

    private static string QuestionKey(int examId, ExamQuestionFile f) =>
        $"{examId}:{f.Booklet}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f.Data))}";

    public List<ParsedQuestion>? CachedQuestions(int examId, ExamQuestionFile f)
    {
        var key = QuestionKey(examId, f);
        if (!_questions.TryGetValue(key, out var v)) return null;
        if (DateTime.UtcNow - v.At > Lifetime) { _questions.TryRemove(key, out _); return null; }
        return v.Questions;
    }

    public void PutQuestions(int examId, ExamQuestionFile f, List<ParsedQuestion> questions)
    {
        var now = DateTime.UtcNow;
        foreach (var (k, v) in _questions)
            if (now - v.At > Lifetime) _questions.TryRemove(k, out _);
        _questions[QuestionKey(examId, f)] = (now, questions);
    }

    // [YZ] 13.12.2026: Word'den okunan soru şekilleri (kitapçık → soru no → resimler). Öğrenme çıktısı eşleştirmesinde
    // yapay zekâya görsel olarak gönderilir. Dosyalar gibi yalnızca bellekte ve aynı süreyle tutulur.
    private readonly ConcurrentDictionary<int, (DateTime At, Dictionary<string, Dictionary<int, List<QuestionFigure>>> ByBooklet)> _figures = new();

    public void PutFigures(int examId, string booklet, IEnumerable<ParsedQuestion> questions)
    {
        var map = questions.Where(q => q.Figures.Count > 0).GroupBy(q => q.No).ToDictionary(g => g.Key, g => g.First().Figures);
        _figures.AddOrUpdate(examId,
            _ => (DateTime.UtcNow, new() { [booklet] = map }),
            (_, cur) => { var d = new Dictionary<string, Dictionary<int, List<QuestionFigure>>>(cur.ByBooklet) { [booklet] = map }; return (DateTime.UtcNow, d); });
    }

    /// <summary>Sorunun şekilleri; kayıt yoksa ya da süresi dolduysa boş.</summary>
    public List<QuestionFigure> Figures(int examId, string booklet, int questionNo)
    {
        if (!_figures.TryGetValue(examId, out var v)) return new();
        if (DateTime.UtcNow - v.At > Lifetime) { _figures.TryRemove(examId, out _); return new(); }
        return v.ByBooklet.TryGetValue(booklet, out var m) && m.TryGetValue(questionNo, out var f) ? f : new();
    }
}
