using System.Collections.Concurrent;
using SinavDegerlendirme.Api.Domain;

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

    public void Clear(int examId) => _byExam.TryRemove(examId, out _);
}
