using System.Text;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public record ParsedOpticalLine(
    int LineNo,
    string StudentNo,
    string ExamTypeCode,
    string Name,
    string Booklet,
    string Answers,
    bool IsAnswerKey);

public class OpticalParseResult
{
    public string EncodingName { get; set; } = "";
    public List<ParsedOpticalLine> Students { get; } = new();
    public List<ParsedOpticalLine> AnswerKeys { get; } = new();
    public List<string> Warnings { get; } = new();

    /// <summary>Önerilen soru sayısı: cevap anahtarı satırlarından (yoksa öğrencilerden) en uzun cevap dizisi.</summary>
    public int DetectedQuestionCount { get; set; }
}

/// <summary>
/// Sabit genişlikli optik okuyucu dosyasını ayrıştırır.
/// Sütun konumları koda gömülü değildir, <see cref="OpticalLayout"/> ayarından gelir.
/// Soru sayısı sabit değildir: cevaplar satır sonuna kadar okunur.
/// </summary>
public static class OpticalParser
{
    static OpticalParser()
    {
        // Windows-1254 (Türkçe) kod sayfası için gerekli.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static OpticalParseResult Parse(byte[] fileBytes, OpticalLayout layout)
    {
        var result = new OpticalParseResult();
        var text = Decode(fileBytes, out var encodingName);
        result.EncodingName = encodingName;

        if (text.Contains('�'))
            result.Warnings.Add("Dosyada okunamayan karakterler var. Türkçe karakterler hatalı görünebilir; dosya kodlamasını kontrol edin.");

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            var parsed = ParseLine(line, i + 1, layout);
            if (parsed.IsAnswerKey) result.AnswerKeys.Add(parsed);
            else result.Students.Add(parsed);
        }

        var source = result.AnswerKeys.Count > 0 ? result.AnswerKeys : result.Students;
        result.DetectedQuestionCount = source.Count == 0 ? 0 : source.Max(x => x.Answers.Length);

        if (result.Students.Count == 0)
            result.Warnings.Add("Optik dosyada öğrenci satırı bulunamadı. Optik form ayarlarını kontrol edin.");

        return result;
    }

    public static ParsedOpticalLine ParseLine(string line, int lineNo, OpticalLayout layout)
    {
        var studentNo = Field(line, layout.StudentNoStart, layout.StudentNoEnd).Trim();
        var examType = Field(line, layout.ExamTypePos, layout.ExamTypePos).Trim().ToUpperInvariant();
        var name = Field(line, layout.NameStart, layout.NameEnd).Trim();
        var booklet = Field(line, layout.BookletPos, layout.BookletPos).Trim().ToUpperInvariant();
        var answers = line.Length >= layout.AnswersStart
            ? line.Substring(layout.AnswersStart - 1).TrimEnd().ToUpperInvariant()
            : "";

        var marker = Compact(layout.AnswerKeyMarker);
        var compactName = Compact(name);
        bool isKey = (studentNo.Length > 0 && studentNo.All(c => c == 'X' || c == 'x'))
                     || (marker.Length > 0 && compactName.StartsWith(marker));

        // Kitapçık alanı boşsa cevap anahtarında isimden al: "CEVAPANAHTARIA" → "A"
        if (isKey && booklet.Length == 0 && marker.Length > 0 && compactName.StartsWith(marker) && compactName.Length > marker.Length)
            booklet = compactName.Substring(marker.Length, 1);

        return new ParsedOpticalLine(lineNo, studentNo, examType, name, booklet, answers, isKey);
    }

    /// <summary>1 tabanlı, başlangıç ve bitiş dahil alan okuma. Satır kısaysa eksik kısım boş kabul edilir.</summary>
    public static string Field(string line, int start, int end)
    {
        if (start < 1 || end < start || start > line.Length) return "";
        int len = Math.Min(end, line.Length) - start + 1;
        return line.Substring(start - 1, len);
    }

    /// <summary>
    /// Önce UTF-8 (katı mod) denenir; geçersiz bayt varsa Türkçe Windows-1254 ile okunur.
    /// </summary>
    public static string Decode(byte[] bytes, out string encodingName)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encodingName = "UTF-8 (BOM)";
            return new UTF8Encoding(false, false).GetString(bytes, 3, bytes.Length - 3);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encodingName = "UTF-16";
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes);
            encodingName = "UTF-8";
            return text;
        }
        catch (DecoderFallbackException)
        {
            encodingName = "Windows-1254 (Türkçe)";
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    // -----------------------------------------------------------------------
    // Sınav türü kontrolü
    // -----------------------------------------------------------------------

    public static string ExamTypeName(ExamType t) => t switch
    {
        ExamType.Vize => "Vize",
        ExamType.Final => "Final",
        ExamType.Butunleme => "Bütünleme",
        ExamType.Proje => "Proje",
        ExamType.Odev => "Ödev",
        ExamType.Uygulama => "Uygulama",
        ExamType.KisaSinav => "Kısa Sınav",
        _ => t.ToString()
    };

    public static string CodeFor(ExamType t, OpticalLayout layout) => t switch
    {
        ExamType.Vize => layout.MidtermCode,
        ExamType.Final => layout.FinalCode,
        _ => layout.MakeupCode
    };

    /// <summary>
    /// Optikteki sınav türü harfi seçilen sınavla uyuşmuyorsa açıklayıcı bir uyarı döner (engellemez).
    /// </summary>
    public static string? CheckExamType(IEnumerable<ParsedOpticalLine> students, ExamType selected, OpticalLayout layout)
    {
        // [SINAV] Optikteki "sınav türü" harfi yalnızca Vize/Final/Bütünleme için denetlenir
        if (selected is not (ExamType.Vize or ExamType.Final or ExamType.Butunleme)) return null;
        var mostCommon = students
            .Select(s => s.ExamTypeCode)
            .Where(c => c.Length > 0)
            .GroupBy(c => c)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        if (mostCommon == null) return null;

        var expected = CodeFor(selected, layout).ToUpperInvariant();
        if (mostCommon == expected) return null;

        var selectedName = ExamTypeName(selected);
        ExamType? fileType = null;
        foreach (var t in Enum.GetValues<ExamType>())
            if (CodeFor(t, layout).ToUpperInvariant() == mostCommon) fileType = t;

        if (fileType != null)
            return $"{selectedName} sınavını seçtiniz ancak optik dosyada {layout.ExamTypePos}. sütunda \"{mostCommon}\" yazıyor. " +
                   $"Bu dosya {ExamTypeName(fileType.Value)} sınavının çıktısı gibi görünüyor. Dosyayı kontrol edin; doğruysa devam edebilirsiniz.";

        return $"{selectedName} sınavını seçtiniz ancak optik dosyada {layout.ExamTypePos}. sütunda \"{mostCommon}\" yazıyor. " +
               $"Bu harf tanımlı sınav türlerinden ({layout.MidtermCode}/{layout.FinalCode}/{layout.MakeupCode}) biri değil. Dosyayı kontrol edin.";
    }

    private static string Compact(string s) => new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
}
