using System.Text;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public record MatchStudent(int Id, string StudentNo, string FullName);
public record MatchRecord(int Id, string StudentNo, string Name);
public record MatchPair(int StudentId, int RecordId, MatchStatus Type);

/// <summary>
/// Sınıf listesindeki öğrencileri optik kayıtlarıyla eşleştirir.
///  1) Birebir öğrenci numarası
///  2) Toleranslı: numarada tek hane farkı / eksik / fazla hane (okunamayan hane joker sayılır).
///     Hem öğrencinin hem kaydın tek adayı birbiri ise eşleşir; birden çok aday varsa isim eşitliği karar verir.
///  3) Numara tamamen farklı ama isim birebir aynı ve tekil ise eşleşir.
/// Kalanlar ekranda elle eşleştirilir.
/// </summary>
public static class StudentMatcher
{
    public static List<MatchPair> Match(IReadOnlyList<MatchStudent> students, IReadOnlyList<MatchRecord> records)
    {
        var pairs = new List<MatchPair>();
        var usedRecords = new HashSet<int>();
        var matchedStudents = new HashSet<int>();

        // 1) Birebir
        var byNo = records
            .Where(r => r.StudentNo.Length > 0)
            .GroupBy(r => r.StudentNo)
            .ToDictionary(g => g.Key, g => g.First());
        foreach (var s in students)
        {
            if (byNo.TryGetValue(s.StudentNo.Trim(), out var r) && usedRecords.Add(r.Id))
            {
                pairs.Add(new MatchPair(s.Id, r.Id, MatchStatus.Exact));
                matchedStudents.Add(s.Id);
            }
        }

        // 2) Toleranslı (numara)
        var remS = students.Where(s => !matchedStudents.Contains(s.Id)).ToList();
        var remR = records.Where(r => !usedRecords.Contains(r.Id)).ToList();

        var sCands = remS.ToDictionary(s => s.Id, s => remR.Where(r => NumberDistance(s.StudentNo, r.StudentNo) <= 1).ToList());
        var rCands = remR.ToDictionary(r => r.Id, r => remS.Where(s => NumberDistance(s.StudentNo, r.StudentNo) <= 1).ToList());

        foreach (var s in remS)
        {
            var cands = sCands[s.Id].Where(r => !usedRecords.Contains(r.Id)).ToList();
            MatchRecord? chosen = null;

            if (cands.Count == 1 && rCands[cands[0].Id].Count(x => !matchedStudents.Contains(x.Id)) == 1)
                chosen = cands[0];
            else if (cands.Count > 1)
            {
                var sameName = cands.Where(r => NormalizeName(r.Name) == NormalizeName(s.FullName)).ToList();
                if (sameName.Count == 1) chosen = sameName[0];
            }

            if (chosen != null && usedRecords.Add(chosen.Id))
            {
                pairs.Add(new MatchPair(s.Id, chosen.Id, MatchStatus.Fuzzy));
                matchedStudents.Add(s.Id);
            }
        }

        // 3) İsimle (numara tamamen farklı)
        remS = students.Where(s => !matchedStudents.Contains(s.Id)).ToList();
        remR = records.Where(r => !usedRecords.Contains(r.Id)).ToList();
        foreach (var s in remS)
        {
            var n = NormalizeName(s.FullName);
            if (n.Length == 0) continue;
            var byName = remR.Where(r => !usedRecords.Contains(r.Id) && NormalizeName(r.Name) == n).ToList();
            var studentsWithSameName = remS.Count(x => NormalizeName(x.FullName) == n);
            if (byName.Count == 1 && studentsWithSameName == 1 && usedRecords.Add(byName[0].Id))
            {
                pairs.Add(new MatchPair(s.Id, byName[0].Id, MatchStatus.Fuzzy));
                matchedStudents.Add(s.Id);
            }
        }

        return pairs;
    }

    // ------------------------------------------------------------------ [SINAV] Şüpheli eşleşmeler onay ister

    /// <summary>Yalnızca birebir öğrenci numarası eşleşmeleri (otomatik uygulanabilir olanlar).</summary>
    public static List<MatchPair> MatchExact(IReadOnlyList<MatchStudent> students, IReadOnlyList<MatchRecord> records)
        => Match(students, records).Where(p => p.Type == MatchStatus.Exact).ToList();

    /// <summary>
    /// Şüpheli (Levenshtein/isim) eşleşmeler: kullanıcı onaylayana kadar uygulanmaz. Birebir eşleşenler çıkarıldıktan
    /// sonra kalan öğrenci ve kayıtlar üzerinden öneri üretilir.
    /// </summary>
    public static List<MatchPair> Suggestions(IReadOnlyList<MatchStudent> students, IReadOnlyList<MatchRecord> records)
    {
        var exact = MatchExact(students, records);
        var usedS = exact.Select(p => p.StudentId).ToHashSet();
        var usedR = exact.Select(p => p.RecordId).ToHashSet();
        var remS = students.Where(s => !usedS.Contains(s.Id)).ToList();
        var remR = records.Where(r => !usedR.Contains(r.Id)).ToList();
        return Match(remS, remR).Where(p => p.Type == MatchStatus.Fuzzy).ToList();
    }

    /// <summary>Optik numarası, sınıf listesindeki numarayla birebir aynı değilse eşleşme şüphelidir ve onay ister.</summary>
    public static bool RequiresConfirmation(string studentNo, string recordNo)
        => studentNo.Trim() != recordNo.Trim();

    /// <summary>Sınıf listesindeki numaraların en yaygın uzunluğu (okunmuş numaraların beklenen hane sayısı); yoksa varsayılan.</summary>
    public static int ExpectedNumberLength(IEnumerable<string> listNumbers, int fallback = 9)
    {
        var g = listNumbers.Select(n => n.Trim()).Where(n => n.Length > 0)
            .GroupBy(n => n.Length).OrderByDescending(x => x.Count()).FirstOrDefault();
        return g?.Key ?? fallback;
    }

    /// <summary>
    /// Optikten okunan öğrenci numarası hatalı mı? Rakam dışı karakter (boşluk, '*', '?', harf…), boş ya da
    /// eksik/fazla hane. Hatalı değilse null, hatalıysa nedeni döner.
    /// </summary>
    public static string? InvalidNumberReason(string rawNo, int expectedLength)
    {
        var no = (rawNo ?? "").Trim();
        if (no.Length == 0) return "Öğrenci numarası okunamadı (boş).";
        if (no.Any(c => !char.IsAsciiDigit(c))) return "Numarada rakam olmayan karakter var (okunamayan hane).";
        if (no.Length != expectedLength) return no.Length < expectedLength
            ? $"Numara eksik: {no.Length} hane okundu, {expectedLength} bekleniyor."
            : $"Numara fazla: {no.Length} hane okundu, {expectedLength} bekleniyor.";
        return null;
    }

    /// <summary>Eşleşmeyen bir öğrenci için en yakın optik kayıtlarını önerir.</summary>
    public static List<MatchRecord> Suggest(MatchStudent student, IEnumerable<MatchRecord> records, int take = 3)
        => records
            .Select(r => new { r, d = NumberDistance(student.StudentNo, r.StudentNo) - (NormalizeName(r.Name) == NormalizeName(student.FullName) ? 2 : 0) })
            .Where(x => x.d <= 3)
            .OrderBy(x => x.d)
            .Take(take)
            .Select(x => x.r)
            .ToList();

    /// <summary>
    /// Otomatik düzeltilen eşleşmenin kullanıcıya gösterilecek açıklaması.
    /// Örn: "1. hane farklı (optikte 3, listede 2)".
    /// </summary>
    public static string Explain(string listNo, string opticalNo)
    {
        listNo = listNo.Trim(); opticalNo = opticalNo.Trim();
        if (listNo.Length == opticalNo.Length)
        {
            var diffs = Enumerable.Range(0, listNo.Length).Where(i => listNo[i] != opticalNo[i]).ToList();
            if (diffs.Count == 0) return "Numara aynı.";
            if (diffs.Count == 1)
            {
                int i = diffs[0];
                char o = opticalNo[i];
                return IsWildcard(o)
                    ? $"{i + 1}. hane optikte okunamamış; diğer haneler aynı."
                    : $"{i + 1}. hane farklı (optikte {o}, listede {listNo[i]}); başka benzer numara yok.";
            }
            return "Numara farklı ancak isim birebir aynı; başka aday yok.";
        }
        if (Math.Abs(listNo.Length - opticalNo.Length) == 1 && NumberDistance(listNo, opticalNo) == 1)
            return opticalNo.Length < listNo.Length
                ? "Optikte bir hane eksik okunmuş; diğer haneler aynı."
                : "Optikte fazladan bir hane okunmuş; diğer haneler aynı.";
        return "Numara farklı ancak isim birebir aynı; başka aday yok.";
    }

    /// <summary>
    /// Levenshtein uzaklığı. Okunamayan haneler (boşluk, '*', '?') her rakamla eşleşir.
    /// </summary>
    public static int NumberDistance(string a, string b)
    {
        a = a.Trim(); b = b.Trim();
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = SameDigit(a[i - 1], b[j - 1]) ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        return d[a.Length, b.Length];
    }

    private static bool SameDigit(char x, char y)
        => x == y || IsWildcard(x) || IsWildcard(y);

    private static bool IsWildcard(char c) => c == ' ' || c == '*' || c == '?';

    /// <summary>Karşılaştırma için isim: büyük harf, Türkçe karakterler sadeleştirilmiş, boşluksuz.</summary>
    public static string NormalizeName(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.ToUpperInvariant())
        {
            char c = ch switch
            {
                'İ' or 'I' or 'ı' => 'I',
                'Ş' or 'ş' => 'S',
                'Ğ' or 'ğ' => 'G',
                'Ü' or 'ü' => 'U',
                'Ö' or 'ö' => 'O',
                'Ç' or 'ç' => 'C',
                _ => ch
            };
            if (char.IsLetter(c)) sb.Append(c);
        }
        return sb.ToString();
    }
}
