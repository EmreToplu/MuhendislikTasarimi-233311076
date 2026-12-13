using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// 5 adımlı sınav girişi sihirbazının iş kuralları.
/// Her adım, bir önceki adım tamamlanmadan çalışmaz (CompletedStep kontrolü).
/// </summary>
public class ExamService
{
    private readonly AppDbContext _db;
    private readonly AuditService? _audit;
    public ExamService(AppDbContext db, AuditService? audit = null) { _db = db; _audit = audit; }

    public static readonly string[] BookletLetters = { "A", "B", "C", "D" };

    public static ExamDto ToDto(Exam e) => new(
        e.Id, e.CourseId, e.Course.Code, e.Course.Name, e.Course.AcademicYear,
        e.Type, e.Method, e.CompletedStep, e.TotalPoints, e.QuestionCount, e.BookletCount,
        e.QuestionPoints, e.CommonBonus,
        e.OpticalFileName, e.ClassListFileName, e.ExamTypeWarning,
        e.Title, e.Sequence, e.McQuestionCount);

    // ------------------------------------------------------------------ [SINAV] Yöntem asistanları

    /// <summary>Optik dosya kullanan yöntemler: çoktan seçmeli ve karma.</summary>
    public static bool UsesOptical(Exam e) => e.Method != ExamMethod.OpenEnded;

    /// <summary>Çoktan seçmeli soru sayısı: çoktan seçmelide tüm sorular, karmada ilk K soru, açık uçluda 0.</summary>
    public static int McCount(Exam e) => e.Method switch
    {
        ExamMethod.MultipleChoice => e.QuestionCount,
        ExamMethod.Mixed => Math.Clamp(e.McQuestionCount, 0, e.QuestionCount),
        _ => 0
    };

    /// <summary>Elle puan girilen (açık uçlu) soru sayısı.</summary>
    public static int OpenCount(Exam e) => e.Method switch
    {
        ExamMethod.OpenEnded => e.QuestionCount,
        ExamMethod.Mixed => Math.Max(0, e.QuestionCount - McCount(e)),
        _ => 0
    };

    /// <summary>Açık uçlu soruların puanları (karmada QuestionPoints'in K'dan sonraki kısmı).</summary>
    public static double[] OpenPoints(Exam e)
        => e.Method == ExamMethod.Mixed ? e.QuestionPoints.Skip(McCount(e)).ToArray() : e.Method == ExamMethod.OpenEnded ? e.QuestionPoints : Array.Empty<double>();

    /// <summary>İlk kitapçığa göre çoktan seçmeli soru puanları (eşit dağıtım ya da soru başına girilen).</summary>
    public static double[] McPoints(Exam e)
    {
        int k = McCount(e);
        if (k == 0) return Array.Empty<double>();
        if (e.Method == ExamMethod.Mixed) return e.QuestionPoints.Take(k).ToArray();
        return e.QuestionPoints.Length == k ? e.QuestionPoints : Scoring.EqualPoints(e.TotalPoints, k);
    }

    /// <summary>Çoktan seçmeli kısmın toplam puanı.</summary>
    public static double McTotal(Exam e) => Math.Round(McPoints(e).Sum(), 2);

    /// <summary>Bir kitapçığın soru puanları: karşılığı bilinen sorunun puanı ilk kitapçıktaki karşılığından gelir.</summary>
    public static double[] BookletPointsOf(Exam e, string booklet, out bool uncertain)
    {
        var first = BookletsOf(e)[0];
        var pts = McPoints(e);
        uncertain = false;
        if (booklet == first || string.IsNullOrEmpty(booklet)) return pts;
        e.GetBookletLinks().TryGetValue(booklet, out var links);
        return Scoring.BookletPoints(pts, links, out uncertain);
    }

    /// <summary>Soru puanı eşit olmayıp kitapçık karşılığı eksik olan kitapçıklar için uyarılar.</summary>
    public static List<string> PointWarnings(Exam e)
    {
        var list = new List<string>();
        if (!UsesOptical(e) || Scoring.AllEqual(McPoints(e))) return list;
        foreach (var b in BookletsOf(e).Skip(1))
        {
            BookletPointsOf(e, b, out var unc);
            if (Scoring.PointWarning(b, unc) is { } w) list.Add(w);
        }
        return list;
    }

    /// <summary>Sınavın görünen adı: bileşen adı ("Kısa Sınav 1") ya da tür adı.</summary>
    public static string DisplayName(Exam e) => !string.IsNullOrWhiteSpace(e.Title) ? e.Title!.Trim() : OpticalParser.ExamTypeName(e.Type);

    /// <summary>Yükleme anındaki optik şablon kopyası; yoksa verilen (aktif) şablon.</summary>
    public static OpticalLayout LayoutFor(Exam e, OpticalLayout active)
    {
        if (string.IsNullOrWhiteSpace(e.OpticalLayoutJson)) return active;
        try { return System.Text.Json.JsonSerializer.Deserialize<OpticalLayout>(e.OpticalLayoutJson) ?? active; }
        catch (System.Text.Json.JsonException) { return active; }
    }

    public static void RequireStep(Exam exam, int step)
    {
        if (exam.CompletedStep < step - 1)
            throw ApiException.BadRequest("Bu adıma geçmeden önce önceki adımı tamamlamalısınız.");
        // [YZ] Yapay zekânın ayrıştırdığı cevap anahtarı öğretim elemanı onaylamadan kesinleşmez: 3. adıma geçilemez
        if (step >= 3 && exam.AnswerKeyAiSourced && exam.AnswerKeyApprovedAt == null)
            throw new ApiException(409, "Yapay zekâ ile çıkarılan cevap anahtarı henüz onaylanmadı. 2. adımda anahtarı kontrol edip onaylayın.")
            { Code = "ANSWER_KEY_NOT_APPROVED" };
    }

    private static void Touch(Exam exam, int step)
    {
        exam.CompletedStep = Math.Max(exam.CompletedStep, step);
        exam.UpdatedAt = DateTime.UtcNow;
    }

    // =====================================================================
    // 1) Dosya yükleme
    // =====================================================================
    public async Task<UploadResultDto> UploadAsync(Exam exam, IFormFile? optical, IFormFile? classList)
    {
        if (classList == null || classList.Length == 0)
            throw ApiException.BadRequest("Sınıf listesi (.xlsx) yüklenmelidir.");
        if (UsesOptical(exam) && (optical == null || optical.Length == 0))
            throw ApiException.BadRequest("Optik dosyası (.txt) yüklenmelidir.");

        List<ListStudent> students;
        await using (var s = classList.OpenReadStream())
            students = ExcelService.ReadStudentList(s);

        OpticalParseResult? parsed = null;
        byte[]? opticalBytes = null;
        var layout = await new OpticalLayoutService(_db).ActiveForCourseAsync(exam.CourseId)   // [YONETIM] dersin fakültesinin aktif düzeni
                     ?? throw ApiException.BadRequest("Aktif optik form ayarı bulunamadı. Yöneticinize başvurun.");

        if (UsesOptical(exam))
        {
            using var ms = new MemoryStream();
            await optical!.CopyToAsync(ms);
            opticalBytes = ms.ToArray();
            parsed = OpticalParser.Parse(opticalBytes, layout);
            if (parsed.Students.Count == 0)
                throw ApiException.BadRequest("Optik dosyasında öğrenci satırı bulunamadı. Dosyayı ve optik form ayarlarını kontrol edin.");
        }

        // Önceki verileri temizle (dosya yeniden yüklendiğinde sınav baştan başlar)
        _db.AnswerKeys.RemoveRange(_db.AnswerKeys.Where(x => x.ExamId == exam.Id));
        _db.OpticalRecords.RemoveRange(_db.OpticalRecords.Where(x => x.ExamId == exam.Id));
        _db.ExamResults.RemoveRange(_db.ExamResults.Where(x => x.ExamId == exam.Id));
        exam.BookletLinksJson = null; // kitapçık soru karşılıkları da sıfırlanır
        exam.BookletOptionMapsJson = null;
        exam.AutoMatchResultJson = null; // kitapçık dosyası değişti: eski otomatik eşleştirme geçersiz
        // [YZ] cevap anahtarı onayı ve önceki sınavdan kalan öneriler sıfırlanır
        exam.AnswerKeyAiSourced = false;
        exam.AnswerKeyApprovedAt = null;
        exam.AnswerKeyApprovedBy = null;
        _db.ImprovementSuggestions.RemoveRange(_db.ImprovementSuggestions.Where(x => x.ExamId == exam.Id));
        _db.QuestionOutcomes.RemoveRange(_db.QuestionOutcomes.Where(x => x.ExamId == exam.Id));
        await _db.SaveChangesAsync();

        var records = new List<OpticalRecord>();
        if (parsed != null)
        {
            foreach (var l in parsed.Students.Concat(parsed.AnswerKeys))
                records.Add(new OpticalRecord
                {
                    ExamId = exam.Id, LineNo = l.LineNo, StudentNoRaw = l.StudentNo, NameRaw = l.Name,
                    ExamTypeCode = l.ExamTypeCode, Booklet = l.Booklet, Answers = l.Answers, IsAnswerKey = l.IsAnswerKey
                });
            _db.OpticalRecords.AddRange(records);
        }

        var results = students.Select(s => new ExamResult
        {
            ExamId = exam.Id,
            StudentNo = s.StudentNo,
            FullName = s.FullName,
            // Çoktan seçmeli: optikle eşleşince false olur. Açık uçlu: puan girilince false olur (hiç puan yoksa G).
            Absent = true,
        }).ToList();
        _db.ExamResults.AddRange(results);
        await _db.SaveChangesAsync();

        // Otomatik eşleştirme: yalnızca birebir numara eşleşmeleri uygulanır. Şüpheli (Levenshtein/isim) eşleşmeler
        // 3. adımda öneri olarak gösterilir, kullanıcı onaylamadan birleştirilmez. [SINAV]
        if (parsed != null)
        {
            var pairs = StudentMatcher.MatchExact(
                results.Select(r => new MatchStudent(r.Id, r.StudentNo, r.FullName)).ToList(),
                records.Where(r => !r.IsAnswerKey).Select(r => new MatchRecord(r.Id, r.StudentNoRaw, r.NameRaw)).ToList());
            var byId = results.ToDictionary(r => r.Id);
            foreach (var p in pairs)
            {
                var r = byId[p.StudentId];
                r.OpticalRecordId = p.RecordId;
                r.MatchStatus = p.Type;
                r.Absent = false;
            }
        }

        exam.OpticalFileName = optical?.FileName;
        exam.OpticalFile = opticalBytes;
        exam.ClassListFileName = classList.FileName;
        // Sınav türü harfi uyarısı yalnızca Vize/Final/Bütünleme için; şablonun anlık kopyası sınavda saklanır [SINAV]
        exam.ExamTypeWarning = parsed == null ? null : OpticalParser.CheckExamType(parsed.Students, exam.Type, layout);
        exam.OpticalLayoutJson = UsesOptical(exam) ? LayoutSnapshot(layout) : null;
        if (parsed != null)
        {
            exam.QuestionCount = parsed.DetectedQuestionCount;
            exam.McQuestionCount = exam.Method == ExamMethod.Mixed ? parsed.DetectedQuestionCount : 0;
            exam.QuestionPoints = Array.Empty<double>();
            exam.BookletCount = Math.Clamp(parsed.AnswerKeys.Select(k => k.Booklet).Where(b => b.Length > 0).Distinct().Count(), 1, 4);
        }
        _db.ExamProjects.RemoveRange(_db.ExamProjects.Where(x => x.ExamId == exam.Id));
        exam.ProjectMode = ProjectMode.None;
        exam.ProjectWeight = 0;
        exam.CommonBonus = 0;
        exam.CompletedStep = 1;
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        if (_audit != null) // [KAYIT] dosya adları ve öğrenci sayıları (dosya içeriği yazılmaz)
            await _audit.LogAsync(AuditActions.ExamFilesUploaded, "Exam", exam.Id.ToString(), null,
                new { ClassListFile = classList.FileName, OpticalFile = optical?.FileName, ClassListStudents = students.Count, OpticalStudents = parsed?.Students.Count ?? 0 },
                null, courseId: exam.CourseId);

        return new UploadResultDto(
            students.Count,
            parsed?.Students.Count ?? 0,
            parsed?.AnswerKeys.Count ?? 0,
            parsed?.DetectedQuestionCount ?? 0,
            parsed?.EncodingName,
            parsed?.Warnings ?? new List<string>(),
            exam.ExamTypeWarning);
    }

    // =====================================================================
    // 2) Cevap anahtarı
    // =====================================================================
    public AnswerKeyDto GetAnswerKey(Exam exam)
    {
        RequireStep(exam, 2);

        var opticalKeys = exam.OpticalRecords
            .Where(r => r.IsAnswerKey)
            .OrderBy(r => r.Booklet).ThenBy(r => r.LineNo)
            .GroupBy(r => r.Booklet.Length > 0 ? r.Booklet : "A")
            .Select(g => new BookletKeyDto(g.Key, g.First().Answers.Select(c => c == ' ' ? "" : c.ToString()).ToArray()))
            .ToList();

        var keys = exam.AnswerKeys.OrderBy(k => k.Booklet).Select(k => new BookletKeyDto(k.Booklet, k.Answers)).ToList();
        if (keys.Count == 0)
            keys = BookletLetters.Take(exam.BookletCount)
                .Select(b => new BookletKeyDto(b, Enumerable.Repeat("", exam.Method == ExamMethod.Mixed ? exam.McQuestionCount : exam.QuestionCount).ToArray()))
                .ToList();

        var detected = opticalKeys.Count > 0 ? opticalKeys.Max(k => k.Answers.Length) : McCount(exam);
        // Şık sayısı: optikteki tüm satırlarda (öğrenci + anahtar) ve kayıtlı anahtarda geçen en büyük şık
        var choiceCount = Scoring.DetectChoiceCount(
            exam.OpticalRecords.Select(r => r.Answers).Concat(exam.AnswerKeys.SelectMany(k => k.Answers.Where(a => a != "*"))));
        return new AnswerKeyDto(exam.TotalPoints, exam.QuestionCount, exam.BookletCount, keys, opticalKeys,
            exam.QuestionPoints, detected, choiceCount, exam.McQuestionCount, PointWarnings(exam), null, exam.AnswerKeyAiSourced, exam.AnswerKeyApprovedAt);
    }

    public async Task SaveAnswerKeyAsync(Exam exam, SaveAnswerKeyRequest req, int userId = 0)
    {
        RequireStep(exam, 2);
        if (req.QuestionCount < 1 || req.QuestionCount > 200)
            throw ApiException.BadRequest("Soru sayısı 1 ile 200 arasında olmalıdır.");

        if (UsesOptical(exam))
        {
            bool mixed = exam.Method == ExamMethod.Mixed;
            // Karmada ilk K soru çoktan seçmeli (optikten), kalanı açık uçlu
            int k = mixed ? (req.McQuestionCount ?? 0) : req.QuestionCount;
            if (mixed)
            {
                if (k < 1) throw ApiException.BadRequest("Çoktan seçmeli soru sayısı en az 1 olmalıdır.");
                if (k >= req.QuestionCount) throw ApiException.BadRequest("Karma sınavda en az bir açık uçlu soru bulunmalıdır.");
            }
            else if (req.TotalPoints <= 0) throw ApiException.BadRequest("Toplam puan 0'dan büyük olmalıdır.");
            if (req.BookletCount < 1 || req.BookletCount > 4) throw ApiException.BadRequest("Kitapçık sayısı 1 ile 4 arasında olmalıdır.");

            // Soru başına puan: boş = eşit dağıt (çoktan seçmeli, mevcut davranış); dolu = soru başına puan, toplamı TotalPoints'e eşit olmalı
            double[] points;
            double total;
            if (mixed)
            {
                points = req.QuestionPoints ?? Array.Empty<double>();
                var err = Scoring.ValidatePoints(points, req.QuestionCount, points.Sum());
                if (err != null) throw ApiException.BadRequest(err);
                total = Math.Round(points.Sum(), 2);
            }
            else
            {
                total = req.TotalPoints;
                points = Array.Empty<double>();
                if (req.QuestionPoints is { Length: > 0 } custom && !Scoring.AllEqual(custom))
                {
                    var err = Scoring.ValidatePoints(custom, req.QuestionCount, req.TotalPoints);
                    if (err != null) throw ApiException.BadRequest(err);
                    points = custom;
                }
            }

            var expected = BookletLetters.Take(req.BookletCount).ToList();
            var newKeys = new List<AnswerKey>();
            foreach (var letter in expected)
            {
                var key = req.Keys.FirstOrDefault(x => x.Booklet == letter)
                        ?? throw ApiException.BadRequest($"{letter} kitapçığının cevap anahtarı girilmedi.");
                if (key.Answers.Length != k)
                    throw ApiException.BadRequest($"{letter} kitapçığında {k} soru için cevap olmalıdır.");

                var normalized = new string[k];
                for (int i = 0; i < k; i++)
                {
                    var a = (key.Answers[i] ?? "").Trim().ToUpperInvariant();
                    if (a == "*" || a == Scoring.RemovedKey) { normalized[i] = a; continue; }   // herkese doğru / iptal
                    var letters = new string(a.Where(ch => Scoring.ValidChoices.Contains(ch)).Distinct().OrderBy(ch => ch).ToArray());
                    if (letters.Length == 0)
                        throw ApiException.BadRequest($"{letter} kitapçığı {i + 1}. soru için doğru cevap seçilmedi.");
                    normalized[i] = letters;
                }
                newKeys.Add(new AnswerKey { ExamId = exam.Id, Booklet = letter, Answers = normalized });
            }

            _db.AnswerKeys.RemoveRange(exam.AnswerKeys.ToList());
            exam.AnswerKeys.Clear();
            exam.AnswerKeys.AddRange(newKeys);
            exam.TotalPoints = total;
            exam.BookletCount = req.BookletCount;
            exam.QuestionPoints = points;
            exam.McQuestionCount = mixed ? k : 0;

            if (mixed)
            {
                // Açık uçlu puanlar yeni soru sayısı/puanlarına göre uyarlanır
                int open = req.QuestionCount - k;
                foreach (var r in exam.Results)
                {
                    var arr = new double[open];
                    for (int i = 0; i < arr.Length && i < r.QuestionScores.Length; i++)
                        arr[i] = Math.Min(r.QuestionScores[i], points[k + i]);
                    r.QuestionScores = arr;
                }
            }
        }
        else
        {
            var qp = req.QuestionPoints ?? Array.Empty<double>();
            if (qp.Length != req.QuestionCount)
                throw ApiException.BadRequest("Her soru için puan girilmelidir.");
            if (qp.Any(p => p <= 0))
                throw ApiException.BadRequest("Soru puanları 0'dan büyük olmalıdır.");
            exam.QuestionPoints = qp;
            exam.TotalPoints = Math.Round(qp.Sum(), 2);
            exam.BookletCount = 1;
            exam.McQuestionCount = 0;

            foreach (var r in exam.Results)
            {
                var arr = new double[req.QuestionCount];
                for (int i = 0; i < arr.Length && i < r.QuestionScores.Length; i++)
                    arr[i] = Math.Min(r.QuestionScores[i], qp[i]);
                r.QuestionScores = arr;
            }
        }

        // Soru sayısı ya da kitapçıklar değiştiyse aralık dışı kalan / kaldırılan kitapçığa ait çıktı eşleştirmelerini sil
        var keptBooklets = BookletsOf(exam);
        int mcLimit = exam.Method == ExamMethod.Mixed ? exam.McQuestionCount : req.QuestionCount;
        foreach (var q in exam.QuestionOutcomes.Where(q => q.QuestionNo > req.QuestionCount || !keptBooklets.Contains(q.Booklet)
                     || (q.Booklet != keptBooklets[0] && q.QuestionNo > mcLimit)).ToList())
        {
            _db.QuestionOutcomes.Remove(q);
            exam.QuestionOutcomes.Remove(q);
        }

        exam.QuestionCount = req.QuestionCount;
        exam.SetBookletLinks(ValidLinks(exam, exam.GetBookletLinks()));
        // [YZ] Elle girilen anahtar kaydedilince onaylı sayılır; YZ kaynaklı anahtar yalnızca açıkça onaylanırsa
        bool aiKey = string.Equals(req.KeySource, "ai", StringComparison.OrdinalIgnoreCase);
        exam.AnswerKeyAiSourced = aiKey;
        if (!aiKey || req.Approved == true)
        {
            exam.AnswerKeyApprovedAt = DateTime.UtcNow;
            exam.AnswerKeyApprovedBy = userId > 0 ? userId : null;
        }
        else
        {
            exam.AnswerKeyApprovedAt = null;
            exam.AnswerKeyApprovedBy = null;
        }
        if (_audit != null)
            await _audit.LogAsync("AnswerKeySaved", "Exam", exam.Id.ToString(), null,
                new { exam.QuestionCount, exam.BookletCount, AiSourced = exam.AnswerKeyAiSourced, Approved = exam.AnswerKeyApprovedAt != null,
                      Keys = exam.AnswerKeys.Select(k => new { k.Booklet, Answers = string.Join(",", k.Answers) }) }, null, exam.Course?.DepartmentId);
        Recalculate(exam);
        Touch(exam, 2);
        await _db.SaveChangesAsync();
    }

    // =====================================================================
    // 3) Veri eşleştirme
    // =====================================================================
    public MatchingDto GetMatching(Exam exam)
    {
        RequireStep(exam, 3);
        var recs = exam.OpticalRecords.Where(r => !r.IsAnswerKey).ToDictionary(r => r.Id);
        var used = exam.Results.Where(r => r.OpticalRecordId != null).Select(r => r.OpticalRecordId!.Value).ToHashSet();
        var unused = recs.Values.Where(r => !used.Contains(r.Id)).OrderBy(r => r.StudentNoRaw).ToList();
        var unusedDto = unused.Select(ToRecordDto).ToList();
        var unusedMatch = unused.Select(r => new MatchRecord(r.Id, r.StudentNoRaw, r.NameRaw)).ToList();

        // [SINAV] Şüpheli (Levenshtein/isim) eşleşmeler uygulanmaz, öneri olarak sunulur; kullanıcı onaylayınca kaydedilir.
        var unmatchedStudents = exam.Results.Where(r => r.OpticalRecordId == null)
            .Select(r => new MatchStudent(r.Id, r.StudentNo, r.FullName)).ToList();
        var suggested = StudentMatcher.Suggestions(unmatchedStudents, unusedMatch).ToDictionary(p => p.StudentId, p => p.RecordId);

        // [SINAV] Hatalı (okunamayan/eksik/rakam dışı) öğrenci numaralı, hiçbir öğrenciye atanmamış kayıtlar
        int expectedLen = StudentMatcher.ExpectedNumberLength(exam.Results.Select(r => r.StudentNo));
        var invalid = unused
            .Select(r => new { r, reason = StudentMatcher.InvalidNumberReason(r.StudentNoRaw, expectedLen) })
            .Where(x => x.reason != null)
            .Select(x => new InvalidRecordDto(x.r.Id, x.r.StudentNoRaw, x.r.NameRaw, x.r.Booklet, x.reason!))
            .ToList();

        var rows = exam.Results.OrderBy(r => r.StudentNo).Select(r =>
        {
            OpticalRecord? rec = r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var x) ? x : null;
            var suggestions = rec == null
                ? StudentMatcher.Suggest(new MatchStudent(r.Id, r.StudentNo, r.FullName), unusedMatch)
                    .Select(m => ToRecordDto(recs[m.Id])).ToList()
                : new List<OpticalRecordDto>();
            var status = rec == null ? MatchStatus.None : r.MatchStatus;
            var note = status == MatchStatus.Fuzzy && rec != null ? StudentMatcher.Explain(r.StudentNo, rec.StudentNoRaw) : null;
            OpticalRecordDto? sug = null;
            string? sugNote = null;
            if (rec == null && suggested.TryGetValue(r.Id, out var sid) && recs.TryGetValue(sid, out var srec))
            {
                sug = ToRecordDto(srec);
                sugNote = StudentMatcher.Explain(r.StudentNo, srec.StudentNoRaw);
            }
            return new MatchingRowDto(r.Id, r.StudentNo, r.FullName, rec?.Id, status,
                rec?.StudentNoRaw, rec?.NameRaw, note, suggestions, sug, sugNote);
        }).ToList();

        return new MatchingDto(
            rows.Count,
            rows.Count(r => r.MatchType == MatchStatus.Exact),
            rows.Count(r => r.MatchType == MatchStatus.Fuzzy),
            rows.Count(r => r.MatchType == MatchStatus.Manual),
            rows.Count(r => r.RecordId == null),
            rows, unusedDto, recs.Values.OrderBy(r => r.StudentNoRaw).Select(ToRecordDto).ToList(),
            invalid, rows.Count(r => r.Suggested != null), expectedLen);
    }

    private static OpticalRecordDto ToRecordDto(OpticalRecord r) => new(r.Id, r.StudentNoRaw, r.NameRaw, r.Booklet);

    public async Task SaveMatchingAsync(Exam exam, SaveMatchingRequest req)
    {
        RequireStep(exam, 3);
        if (UsesOptical(exam))
        {
            var recs = exam.OpticalRecords.Where(r => !r.IsAnswerKey).ToDictionary(r => r.Id);
            var results = exam.Results.ToDictionary(r => r.Id);
            foreach (var m in req.Matches)
            {
                if (!results.TryGetValue(m.ResultId, out var res)) throw ApiException.BadRequest("Geçersiz öğrenci kaydı.");
                if (m.RecordId != null && !recs.ContainsKey(m.RecordId.Value)) throw ApiException.BadRequest("Geçersiz optik kaydı.");
                if (res.OpticalRecordId == m.RecordId) continue;

                bool suspicious = false;
                if (m.RecordId != null)
                {
                    suspicious = StudentMatcher.RequiresConfirmation(res.StudentNo, recs[m.RecordId.Value].StudentNoRaw);
                    // Şüpheli eşleşmeler kullanıcı onayı olmadan birleştirilmez
                    if (suspicious && !m.Confirmed)
                        throw new ApiException(400, $"{res.StudentNo} numaralı öğrencinin eşleşmesi şüpheli (optik numarası farklı); onaylanmadan kaydedilemez.")
                        { Code = "MATCH_UNCONFIRMED" };
                }

                res.OpticalRecordId = m.RecordId;
                res.MatchStatus = m.RecordId == null ? MatchStatus.None : suspicious ? MatchStatus.Manual : MatchStatus.Exact;
                // Karmada optik kaydı olmayan ama açık uçlu puanı girilen öğrenci girmiş sayılır
                res.Absent = m.RecordId == null && !(exam.Method == ExamMethod.Mixed && res.QuestionScores.Any(x => x != 0));
            }

            var dup = exam.Results.Where(r => r.OpticalRecordId != null)
                .GroupBy(r => r.OpticalRecordId).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
                throw ApiException.BadRequest($"Aynı optik kaydı birden fazla öğrenciye atanamaz ({string.Join(", ", dup.Select(d => d.StudentNo))}).");
        }

        Recalculate(exam);
        Touch(exam, 3);
        await _db.SaveChangesAsync();
        if (_audit != null) // [KAYIT] özet sayılar
            await _audit.LogAsync(AuditActions.StudentMatchingSaved, "Exam", exam.Id.ToString(), null,
                new
                {
                    Matched = exam.Results.Count(r => r.MatchStatus != MatchStatus.None),
                    Unmatched = exam.Results.Count(r => r.MatchStatus == MatchStatus.None && !r.Absent),
                    Absent = exam.Results.Count(r => r.Absent),
                    Manual = exam.Results.Count(r => r.MatchStatus == MatchStatus.Manual),
                }, null, courseId: exam.CourseId);
    }

    // =====================================================================
    // 4) Not düzenleme
    // =====================================================================
    /// <summary>Sınavda saklanan optik şablon kopyası; ayar ekranındaki önizleme satırı (öğrenci adı içerebilir) çıkarılır.</summary>
    private static string LayoutSnapshot(OpticalLayout layout)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(layout)!.AsObject();
        node.Remove(nameof(OpticalLayout.SampleLine));
        return node.ToJsonString();
    }

    private static string ModeName(ProjectMode m) => m == ProjectMode.Include ? "sınava dahil" : "sınava ek";
    private static string KindName(ExamType k) => k switch { ExamType.Odev => "Ödev", ExamType.Uygulama => "Uygulama", ExamType.KisaSinav => "Kısa sınav", _ => "Proje" };

    public static ExamProjectDto ToProjectDto(ExamProject p) => new(p.Id, p.Name, p.Mode, p.Weight, p.IsActive, p.GetScores().Count, p.Kind);

    /// <summary>
    /// Bileşen (proje, ödev, uygulama, kısa sınav notu) sınıf listesi okunduktan sonra (1. adımdan itibaren) eklenebilir:
    /// notlar öğrenci numarasıyla sınıf listesine eşlenir. Ders sayfasındaki sınav kartından ve 4. adımdan aynı kayıt kullanılır.
    /// </summary>
    private static void RequireClassList(Exam exam)
    {
        if (exam.CompletedStep < 1 || exam.Results.Count == 0)
            throw ApiException.BadRequest("Bileşen notu eklemek için önce sınav girişinin 1. adımında sınıf listesini yükleyin.");
    }

    public GradesDto GetGrades(Exam exam)
    {
        RequireStep(exam, 4);
        var recs = exam.OpticalRecords.ToDictionary(r => r.Id);
        var projects = exam.Projects.OrderBy(p => p.Id).ToList();
        var scores = projects.ToDictionary(p => p.Id, p => p.GetScores());
        var rows = exam.Results.OrderBy(r => r.StudentNo).Select(r => new GradeRowDto(
            r.Id, r.StudentNo, r.FullName, r.Absent,
            r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var rec) ? rec.Booklet : null,
            r.Correct, r.Wrong, r.Blank, r.RawScore, r.Bonus,
            projects.ToDictionary(p => p.Id, p => scores[p.Id].TryGetValue(r.StudentNo, out var v) ? (double?)v : null),
            r.FinalScore, r.QuestionScores,
            r.McScore, r.OpticalRecordId != null && recs.ContainsKey(r.OpticalRecordId.Value))).ToList();
        // Karmada QuestionPoints / QuestionScores yalnızca açık uçlu kısmı taşır; çoktan seçmeli soru sayısı ayrı verilir
        var qp = exam.Method == ExamMethod.Mixed ? OpenPoints(exam) : exam.QuestionPoints;
        return new GradesDto(exam.Method, exam.Method == ExamMethod.Mixed ? OpenCount(exam) : exam.QuestionCount, qp, exam.TotalPoints,
            exam.CommonBonus, projects.Select(ToProjectDto).ToList(), rows, McCount(exam), exam.Method == ExamMethod.Mixed ? McTotal(exam) : 0);
    }

    /// <summary>
    /// Not kaydı. Sınav bir kez 4. adımı geçtikten sonra (CompletedStep ≥ 4) değişen her alan için GradeChange kaydı tutulur;
    /// sınav tamamlandıktan (CompletedStep = 5) sonra gerekçe zorunludur (REASON_REQUIRED).
    /// </summary>
    public async Task SaveGradesAsync(Exam exam, SaveGradesRequest req, System.Security.Claims.ClaimsPrincipal? user = null)
    {
        RequireStep(exam, 4);
        if (req.CommonBonus < -100 || req.CommonBonus > 100)
            throw ApiException.BadRequest("Ortak bonus puanı geçersiz.");

        bool hasOpen = OpenCount(exam) > 0;
        var openPts = OpenPoints(exam);
        int offset = exam.Method == ExamMethod.Mixed ? McCount(exam) : 0;

        var results = exam.Results.ToDictionary(r => r.Id);
        // 1) doğrula ve farkları çıkar (henüz değiştirme)
        var changes = new List<(ExamResult? R, FieldChange C)>();
        foreach (var e in req.Rows)
        {
            if (!results.TryGetValue(e.ResultId, out var r)) throw ApiException.BadRequest("Geçersiz öğrenci kaydı.");
            if (e.Bonus < -100 || e.Bonus > 100)
                throw ApiException.BadRequest($"{r.StudentNo}: bonus puanı geçersiz.");

            double[]? newQ = null;
            if (hasOpen && e.QuestionScores != null)
            {
                if (e.QuestionScores.Length != openPts.Length)
                    throw ApiException.BadRequest($"{r.StudentNo}: her açık uçlu soru için puan girilmelidir.");
                for (int i = 0; i < e.QuestionScores.Length; i++)
                    if (e.QuestionScores[i] < 0 || e.QuestionScores[i] > openPts[i])
                        throw ApiException.BadRequest($"{r.StudentNo}: {offset + i + 1}. soru puanı 0 ile {openPts[i]} arasında olmalıdır.");
                newQ = e.QuestionScores;
            }
            // Karmada optik kaydı olan öğrenci girmiş sayılır
            bool newAbsent = e.Absent ?? r.Absent;
            if (exam.Method == ExamMethod.Mixed && r.OpticalRecordId != null) newAbsent = false;

            foreach (var c in GradeChangeLogic.Diff(r.Bonus, e.Bonus, r.Absent, newAbsent, r.QuestionScores, newQ, offset))
                changes.Add((r, c));
        }
        if (Math.Abs(exam.CommonBonus - req.CommonBonus) > 1e-9)
            changes.Add((null, new FieldChange("CommonBonus", GradeChangeLogic.Num(exam.CommonBonus), GradeChangeLogic.Num(req.CommonBonus))));

        bool record = GradeChangeLogic.ShouldRecord(exam.CompletedStep);
        string? reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        if (changes.Count > 0 && GradeChangeLogic.ReasonRequired(exam.CompletedStep) && reason == null)
            throw new ApiException(400, "Sınav tamamlandıktan sonra yapılan not değişikliği için gerekçe yazmalısınız.") { Code = "REASON_REQUIRED" };

        // 2) uygula
        foreach (var e in req.Rows)
        {
            var r = results[e.ResultId];
            r.Bonus = e.Bonus;
            if (e.Absent != null) r.Absent = e.Absent.Value;
            if (exam.Method == ExamMethod.Mixed && r.OpticalRecordId != null) r.Absent = false;
            if (hasOpen && e.QuestionScores != null) r.QuestionScores = e.QuestionScores;
        }
        exam.CommonBonus = req.CommonBonus;
        Recalculate(exam);

        if (record && changes.Count > 0)
        {
            await WriteChangesAsync(exam, changes, reason, user);
            if (_audit != null)
                await _audit.LogAsync("GradesChanged", "Exam", exam.Id.ToString(), null,
                    changes.Select(c => new { Student = c.R?.StudentNo, c.C.Field, c.C.OldValue, c.C.NewValue }).ToList(), reason,
                    exam.Course?.DepartmentId);
        }

        else if (_audit != null && changes.Count > 0) // [KAYIT] 4. adım ilk kez kaydediliyor: ayrıntı yerine özet
            await _audit.LogAsync(AuditActions.GradesSaved, "Exam", exam.Id.ToString(), null,
                new { ChangedStudents = changes.Where(c => c.R != null).Select(c => c.R!.Id).Distinct().Count(), ChangedFields = changes.Count }, reason,
                courseId: exam.CourseId);

        Touch(exam, 4);
        await _db.SaveChangesAsync();
    }

    private async Task<Guid> WriteChangesAsync(Exam exam, List<(ExamResult? R, FieldChange C)> changes, string? reason, System.Security.Claims.ClaimsPrincipal? user,
        Guid? undoOfBatchId = null)
    {
        var batchId = Guid.NewGuid(); // [KABUL] bir kaydetme işlemi = bir toplu değişiklik
        int uid = 0;
        try { uid = user?.UserId() ?? 0; } catch (ApiException) { /* oturum yoksa 0 */ }
        var name = uid > 0 ? await RuleService.UserLabelAsync(_db, uid) : "";
        var at = DateTime.UtcNow;
        foreach (var (r, c) in changes)
            _db.GradeChanges.Add(new GradeChange
            {
                ExamId = exam.Id, ExamResultId = r?.Id, StudentNo = r?.StudentNo ?? "",
                Field = c.Field, OldValue = c.OldValue, NewValue = c.NewValue,
                UserId = uid, UserName = name, At = at, Reason = reason,
                BatchId = batchId, UndoOfBatchId = undoOfBatchId,
            });
        return batchId;
    }

    /// <summary>Proje notlarında yapılan değişiklik (sınav düzeyinde GradeChange; alan "Project:&lt;ad&gt;").</summary>
    private async Task RecordProjectAsync(Exam exam, string projectName, string? oldValue, string? newValue, string? reason, System.Security.Claims.ClaimsPrincipal? user)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (GradeChangeLogic.ReasonRequired(exam.CompletedStep) && reason == null)
            throw new ApiException(400, "Sınav tamamlandıktan sonra yapılan not değişikliği için gerekçe yazmalısınız.") { Code = "REASON_REQUIRED" };
        if (_audit != null)
            await _audit.LogAsync("ProjectScoresChanged", "Exam", exam.Id.ToString(),
                oldValue == null ? null : $"{projectName}: {oldValue}", newValue == null ? null : $"{projectName}: {newValue}", reason, exam.Course?.DepartmentId);
        if (!GradeChangeLogic.ShouldRecord(exam.CompletedStep)) return;
        await WriteChangesAsync(exam, new() { (null, new FieldChange($"Project:{projectName}", oldValue, newValue)) }, reason, user);
    }

    public async Task<List<GradeChangeDto>> GetChangesAsync(Exam exam, string? studentNo)
    {
        // [KABUL] Toplu değişiklik bilgisi (kapsadığı alan sayısı, geri alınıp alınmadığı) süzgeçten bağımsız tüm geçmişten gelir
        var meta = await _db.GradeChanges.AsNoTracking().Where(c => c.ExamId == exam.Id)
            .Select(c => new { c.BatchId, c.UndoOfBatchId }).ToListAsync();
        var sizes = meta.Where(m => m.BatchId != null).GroupBy(m => m.BatchId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var undone = meta.Where(m => m.UndoOfBatchId != null).Select(m => m.UndoOfBatchId!.Value).ToHashSet();

        var q = _db.GradeChanges.AsNoTracking().Where(c => c.ExamId == exam.Id);
        if (!string.IsNullOrWhiteSpace(studentNo))
            q = q.Where(c => c.StudentNo == studentNo.Trim() || c.StudentNo == "");
        return (await q.OrderByDescending(c => c.At).ThenByDescending(c => c.Id).ToListAsync())
            .Select(c => new GradeChangeDto(c.Id, c.StudentNo, c.Field, c.OldValue, c.NewValue, c.UserName, c.At, c.Reason,
                c.BatchId, c.BatchId != null && sizes.TryGetValue(c.BatchId.Value, out var n) ? n : 1,
                c.UndoOfBatchId != null, c.BatchId != null && undone.Contains(c.BatchId.Value))).ToList();
    }

    /// <summary>
    /// [KABUL] Bir toplu not değişikliğini geri alır: ilgili alanlar eski değerlerine döner, notlar yeniden hesaplanır, geri alma
    /// kendisi de GradeChange + denetim kaydına yazılır. Alanlar sonradan yeniden değiştiyse 409; proje değişiklikleri için 400.
    /// </summary>
    public async Task<UndoGradeChangeResultDto> UndoGradeChangeAsync(Exam exam, Guid batchId, string? reason, System.Security.Claims.ClaimsPrincipal? user)
    {
        RequireStep(exam, 4);
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason == null || reason.Length < 3)
            throw new ApiException(400, "Geri alma için gerekçe yazmalısınız.") { Code = "REASON_REQUIRED" };

        var rows = await _db.GradeChanges.AsNoTracking().Where(c => c.ExamId == exam.Id).OrderBy(c => c.Id).ToListAsync();
        var all = rows.Select(c => new ChangeRow(c.Id, c.BatchId, c.ExamResultId, c.StudentNo, c.Field, c.OldValue, c.NewValue)).ToList();
        var batch = all.Where(c => c.BatchId == batchId).ToList();
        if (batch.Count == 0) throw ApiException.NotFound("Bu toplu değişiklik bulunamadı.");
        if (rows.Any(c => c.BatchId == batchId && c.UndoOfBatchId != null))
            throw ApiException.BadRequest("Geri alma kaydı tekrar geri alınamaz; istenen değişikliği Not düzenleme adımında yeniden yapın.");

        var results = exam.Results.ToDictionary(r => r.Id);
        int offset = exam.Method == ExamMethod.Mixed ? McCount(exam) : 0;
        string? Current(ChangeRow c)
        {
            if (c.Field == "CommonBonus") return GradeChangeLogic.Num(exam.CommonBonus);
            if (c.ExamResultId == null || !results.TryGetValue(c.ExamResultId.Value, out var r)) return null;
            switch (c.Field)
            {
                case "Bonus": return GradeChangeLogic.Num(r.Bonus);
                case "Absent": return r.Absent ? "true" : "false";
                case "ManualScore": return r.ManualScore == null ? null : GradeChangeLogic.Num(r.ManualScore.Value);
            }
            var qn = GradeUndoLogic.QuestionNo(c.Field);
            if (qn == null) return null;
            int i = qn.Value - 1 - offset;
            return i >= 0 && i < r.QuestionScores.Length ? GradeChangeLogic.Num(r.QuestionScores[i]) : null;
        }

        var plan = GradeUndoLogic.Plan(batch, all, Current);
        if (!plan.Ok)
            throw new ApiException(plan.Status, plan.Error!) { Code = plan.Status == 409 ? "UNDO_CONFLICT" : "UNDO_UNSUPPORTED" };

        var openPts = OpenPoints(exam);
        var changes = new List<(ExamResult? R, FieldChange C)>();
        foreach (var op in plan.Ops)
        {
            var r = op.ExamResultId != null ? results[op.ExamResultId.Value] : null;
            switch (op.Field)
            {
                case "CommonBonus": exam.CommonBonus = GradeUndoLogic.ParseNumber(op.Restore) ?? 0; break;
                case "Bonus": r!.Bonus = GradeUndoLogic.ParseNumber(op.Restore) ?? 0; break;
                case "Absent": r!.Absent = op.Restore == "true"; break;
                case "ManualScore": r!.ManualScore = GradeUndoLogic.ParseNumber(op.Restore); break;
                default:
                {
                    int i = GradeUndoLogic.QuestionNo(op.Field)!.Value - 1 - offset;
                    var v = GradeUndoLogic.ParseNumber(op.Restore) ?? 0;
                    if (i >= openPts.Length || v < 0 || v > openPts[i])
                        throw ApiException.BadRequest($"{op.StudentNo}: {GradeUndoLogic.Describe(op.Field)} eski değeri ({op.Restore}) geçerli aralığın dışında kaldığı için geri alınamıyor.");
                    var arr = (double[])r!.QuestionScores.Clone();
                    arr[i] = v;
                    r.QuestionScores = arr;
                    break;
                }
            }
            changes.Add((r, new FieldChange(op.Field, op.Current, op.Restore)));
        }
        Recalculate(exam);

        var fullReason = GradeUndoLogic.UndoReason(reason);
        var newBatch = await WriteChangesAsync(exam, changes, fullReason, user, batchId);
        if (_audit != null)
            await _audit.LogAsync("GradesUndone", "Exam", exam.Id.ToString(), null,
                new { UndoneBatchId = batchId, Changes = changes.Select(c => new { Student = c.R?.StudentNo, c.C.Field, From = c.C.OldValue, To = c.C.NewValue }).ToList() },
                fullReason, exam.Course?.DepartmentId);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return new UndoGradeChangeResultDto(newBatch, changes.Count);
    }

    private static void ValidateProject(Exam exam, int? projectId, ProjectMode mode, double weight, bool isActive)
    {
        if (mode == ProjectMode.None) throw ApiException.BadRequest("Proje notunun nasıl ekleneceğini seçin.");
        if (weight <= 0 || weight > 100) throw ApiException.BadRequest("Proje etkisi 1 ile 100 arasında olmalıdır.");
        if (isActive && mode == ProjectMode.Include)
        {
            var others = exam.Projects.Where(p => p.Id != projectId && p.IsActive && p.Mode == ProjectMode.Include).Sum(p => p.Weight);
            if (others + weight > 100)
                throw ApiException.BadRequest($"\"Sınava dahil et\" projelerinin toplam etkisi 100'ü geçemez (şu an {others + weight}).");
        }
    }

    /// <summary>Yeni proje notu: Excel (No, Ad Soyad, Proje Notu) + ad + yöntem + etki.</summary>
    public async Task<ProjectImportResultDto> AddProjectAsync(Exam exam, IFormFile file, string? name, ProjectMode mode, double weight,
        string? reason = null, System.Security.Claims.ClaimsPrincipal? user = null, ExamType kind = ExamType.Proje)
    {
        RequireClassList(exam);
        if (!ComponentMix.IsComponent(kind)) throw ApiException.BadRequest("Bileşen türü Proje, Ödev, Uygulama ya da Kısa Sınav olmalıdır.");
        if (string.IsNullOrWhiteSpace(name)) throw ApiException.BadRequest("Bileşen adı zorunludur.");
        if (name.Trim().Length > 80) throw ApiException.BadRequest("Bileşen adı en çok 80 karakter olabilir.");
        ValidateProject(exam, null, mode, weight, true);
        if (GradeChangeLogic.ReasonRequired(exam.CompletedStep) && string.IsNullOrWhiteSpace(reason))
            throw new ApiException(400, "Sınav tamamlandıktan sonra yapılan not değişikliği için gerekçe yazmalısınız.") { Code = "REASON_REQUIRED" };

        List<ProjectScoreRow> rows;
        await using (var s = file.OpenReadStream())
            rows = ExcelService.ReadProjectScores(s);

        var byNo = exam.Results.Select(r => r.StudentNo).ToHashSet();
        var scores = new Dictionary<string, double>();
        var unmatched = new List<string>();
        foreach (var row in rows)
        {
            if (byNo.Contains(row.StudentNo)) scores[row.StudentNo] = row.Score;
            else unmatched.Add($"{row.StudentNo} — {row.FullName}");
        }

        var project = new ExamProject
        {
            ExamId = exam.Id,
            Name = name.Trim(),
            Kind = kind,
            Mode = mode,
            Weight = weight,
            IsActive = true,
        };
        project.SetScores(scores);
        exam.Projects.Add(project);
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await RecordProjectAsync(exam, project.Name, null, $"{KindName(project.Kind)} eklendi ({scores.Count} öğrenci notu, {ModeName(project.Mode)}, etki {GradeChangeLogic.Num(weight)})", reason, user);
        await _db.SaveChangesAsync();
        return new ProjectImportResultDto(scores.Count, unmatched, ToProjectDto(project));
    }

    public async Task<ExamProjectDto> UpdateProjectAsync(Exam exam, int projectId, SaveProjectRequest req, System.Security.Claims.ClaimsPrincipal? user = null)
    {
        RequireClassList(exam);
        var p = exam.Projects.FirstOrDefault(x => x.Id == projectId) ?? throw ApiException.NotFound("Proje bulunamadı.");
        ValidateProject(exam, projectId, req.Mode, req.Weight, req.IsActive);
        var before = $"{ModeName(p.Mode)}, etki {GradeChangeLogic.Num(p.Weight)}, {(p.IsActive ? "etkin" : "devre dışı")}";
        var oldName = p.Name;
        p.Name = string.IsNullOrWhiteSpace(req.Name) ? p.Name : req.Name.Trim();
        p.Mode = req.Mode;
        p.Weight = req.Weight;
        p.IsActive = req.IsActive;
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        var after = $"{ModeName(p.Mode)}, etki {GradeChangeLogic.Num(p.Weight)}, {(p.IsActive ? "etkin" : "devre dışı")}";
        if (before != after || oldName != p.Name) await RecordProjectAsync(exam, p.Name, $"{oldName}: {before}", after, req.Reason, user);
        await _db.SaveChangesAsync();
        return ToProjectDto(p);
    }

    public async Task DeleteProjectAsync(Exam exam, int projectId, string? reason = null, System.Security.Claims.ClaimsPrincipal? user = null)
    {
        RequireClassList(exam);
        var p = exam.Projects.FirstOrDefault(x => x.Id == projectId) ?? throw ApiException.NotFound("Proje bulunamadı.");
        await RecordProjectAsync(exam, p.Name, $"{ModeName(p.Mode)}, etki {GradeChangeLogic.Num(p.Weight)}", "silindi", reason, user);
        _db.ExamProjects.Remove(p);
        exam.Projects.Remove(p);
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    // =====================================================================
    // 5) Öğrenme çıktıları
    // =====================================================================
    /// <summary>Sınavın kitapçıkları: çoktan seçmeli ve karmada cevap anahtarındaki harfler, açık uçluda yalnızca "A".</summary>
    public static List<string> BookletsOf(Exam exam)
    {
        var list = UsesOptical(exam)
            ? exam.AnswerKeys.Select(k => k.Booklet).Distinct().OrderBy(b => b).ToList()
            : new List<string>();
        return list.Count > 0 ? list : new List<string> { "A" };
    }

    /// <summary>Sınavı tüm alt kayıtlarıyla siler (anahtar, optik, sonuç, çıktı eşleştirmesi, proje — cascade).</summary>
    public async Task DeleteAsync(Exam exam)
    {
        if (_audit != null) // [KAYIT] silinmeden önce yazılır (dersi sınavdan bulunur)
            await _audit.LogAsync(AuditActions.ExamReset, "Exam", exam.Id.ToString(),
                new { exam.Type, exam.Method, exam.Title, CompletedStep = exam.CompletedStep, StudentCount = exam.Results.Count }, null, null, courseId: exam.CourseId);
        _db.Exams.Remove(exam);
        await _db.SaveChangesAsync();
    }

    /// <summary>Geçerli kitapçık ve soru aralığındaki karşılıkları bırakır (ilk kitapçık anahtar olarak yer almaz, her soru bir kez).</summary>
    /// <summary>Şık karşılıkları: yalnızca sınavın kitapçıkları, geçerli soru numaraları, A–H ya da "?" harfleri.</summary>
    public static Dictionary<string, Dictionary<int, string>> ValidOptionMaps(Exam exam, Dictionary<string, Dictionary<int, string>>? maps)
    {
        var res = new Dictionary<string, Dictionary<int, string>>();
        if (maps == null) return res;
        var booklets = BookletsOf(exam);
        foreach (var (b, m) in maps)
        {
            if (!booklets.Contains(b) || b == booklets.FirstOrDefault()) continue;
            var ok = m.Where(x => x.Key >= 1 && x.Key <= Math.Max(exam.QuestionCount, 1) && x.Value is { Length: > 0 and <= 8 }
                                  && x.Value.All(c => c == '?' || Scoring.ValidChoices.Contains(c)))
                      .ToDictionary(x => x.Key, x => x.Value);
            if (ok.Count > 0) res[b] = ok;
        }
        return res;
    }

    public static Dictionary<string, Dictionary<int, int>> ValidLinks(Exam exam, Dictionary<string, Dictionary<int, int>> links)
    {
        var booklets = BookletsOf(exam);
        int mc = McCount(exam); // karmada yalnızca çoktan seçmeli sorular kitapçığa göre değişir
        var result = new Dictionary<string, Dictionary<int, int>>();
        foreach (var (b, map) in links)
        {
            if (b == booklets[0] || !booklets.Contains(b)) continue;
            var used = new HashSet<int>();
            var clean = new Dictionary<int, int>();
            foreach (var (a, o) in map.OrderBy(x => x.Key))
                if (a >= 1 && a <= mc && o >= 1 && o <= mc && used.Add(o)) clean[a] = o;
            if (clean.Count > 0) result[b] = clean;
        }
        return result;
    }

    public async Task<OutcomesDto> GetOutcomesAsync(Exam exam)
    {
        RequireStep(exam, 5);
        var code = exam.Course.Code;
        await CourseOutcomeSync.EnsureFromCatalogAsync(_db, exam.Course);   // çıktı yoksa bölüm kataloğundan gelir
        // [YZ] 5. adım yalnızca etkin (aktif) sürümleri gösterir; eski sürümlere bağlı eşleştirmeler "Retired" olarak bilgi verilir
        var all = await _db.LearningOutcomes.Where(o => o.CourseCode == code).ToListAsync();
        var outcomes = all.Where(o => o.IsActive).OrderBy(o => o.Code).ToList();
        var activeIds = outcomes.Select(o => o.Id).ToHashSet();
        var bologna = (await BolognaCatalogService.OutcomesForCourseAsync(_db, exam.Course.DepartmentId, code)).Count;
        var booklets = BookletsOf(exam);
        var byId = all.ToDictionary(o => o.Id);
        // Sınav tamamlandıktan sonra çıktı güncellendiyse (yeni sürüm) eşleştirmeler eski sürümde kalır. Düzenlerken bunlar aynı kodlu
        // güncel çıktının üzerinde gösterilir (kaybolmuş gibi 0 görünmez); kaydedilirse güncel sürüme taşınır.
        var activeByCode = outcomes.GroupBy(o => o.Code.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        int? Current(int id) => activeIds.Contains(id) ? id
            : byId.TryGetValue(id, out var o) && activeByCode.TryGetValue(o.Code.Trim().ToUpperInvariant(), out var cur) ? cur : null;
        var map = booklets.SelectMany(b => Enumerable.Range(1, b == booklets[0] ? exam.QuestionCount : McCount(exam))
                .Select(q =>
                {
                    var rows = exam.QuestionOutcomes.Where(x => x.Booklet == b && x.QuestionNo == q)
                        .Select(x => (Row: x, Id: Current(x.LearningOutcomeId))).Where(x => x.Id != null)
                        .GroupBy(x => x.Id!.Value).Select(g => g.First()).ToList();
                    return new QuestionOutcomeMapDto(q, rows.Select(x => x.Id!.Value).ToArray(), b,
                        rows.OrderBy(x => x.Row.Priority).Select(x => new OutcomeLinkDto(x.Id!.Value, (int)x.Row.Relation, x.Row.Weight, x.Row.Rationale,
                            (int)x.Row.Source, x.Row.ApprovedAt != null, x.Row.Priority, x.Row.AiConfidence)).ToList());
                }))
            .ToList();
        var retired = exam.QuestionOutcomes.Where(x => byId.TryGetValue(x.LearningOutcomeId, out var o) && !o.IsActive && Current(x.LearningOutcomeId) == null)
            .GroupBy(x => (x.LearningOutcomeId, x.Booklet))
            .Select(g => new RetiredLinkDto(byId[g.Key.LearningOutcomeId].Code, byId[g.Key.LearningOutcomeId].Version, g.Key.Booklet,
                g.Select(x => x.QuestionNo).OrderBy(n => n).ToArray()))
            .OrderBy(r => r.Code).ThenBy(r => r.Booklet).ToList();
        return new OutcomesDto(code, exam.QuestionCount,
            outcomes.Select(o => new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive)).ToList(), bologna, map, booklets,
            ValidLinks(exam, exam.GetBookletLinks()), retired, ReadAutoMatch(exam));
    }

    private static readonly System.Text.Json.JsonSerializerOptions AutoMatchJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>[YZ] Saklanan son otomatik eşleştirme sonucu (yoksa ya da okunamazsa null).</summary>
    public static SavedAutoMatchDto? ReadAutoMatch(Exam exam)
    {
        if (string.IsNullOrWhiteSpace(exam.AutoMatchResultJson)) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<SavedAutoMatchDto>(exam.AutoMatchResultJson, AutoMatchJson); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    public static void WriteAutoMatch(Exam exam, SavedAutoMatchDto? saved) =>
        exam.AutoMatchResultJson = saved == null ? null : System.Text.Json.JsonSerializer.Serialize(saved, AutoMatchJson);

    public async Task SaveOutcomesAsync(Exam exam, SaveOutcomesRequest req, int userId = 0)
    {
        RequireStep(exam, 5);
        var code = exam.Course.Code;
        var all = await _db.LearningOutcomes.Where(o => o.CourseCode == code).ToListAsync();
        var byId = all.ToDictionary(o => o.Id);
        var validIds = all.Where(o => o.IsActive).Select(o => o.Id).ToHashSet();
        if (validIds.Count == 0)
            throw ApiException.BadRequest("En az bir öğrenme çıktısı tanımlanmalıdır.");

        var booklets = BookletsOf(exam);
        // (kitapçık, soru) → istenen bağlantılar
        var wanted = new Dictionary<(string B, int Q), List<OutcomeLinkDto>>();
        foreach (var m in req.Map)
        {
            var b = string.IsNullOrWhiteSpace(m.Booklet) ? "A" : m.Booklet.Trim().ToUpperInvariant();
            if (!booklets.Contains(b))
                throw ApiException.BadRequest($"{b} kitapçığı bu sınavın cevap anahtarında yok.");
            // Karmada açık uçlu sorular yalnızca ilk kitapçıkta eşleştirilir
            if (m.QuestionNo < 1 || m.QuestionNo > (b == booklets[0] ? exam.QuestionCount : McCount(exam))) continue;
            // Links verilmediyse (eski istemci) çıktı kimlikleri elle girilmiş birincil bağlantı sayılır
            var links = m.Links ?? m.OutcomeIds.Select(id => new OutcomeLinkDto(id, 0, null, null, 0, true)).ToList();
            var list = wanted.TryGetValue((b, m.QuestionNo), out var l) ? l : wanted[(b, m.QuestionNo)] = new();
            foreach (var link in links)
            {
                if (!validIds.Contains(link.OutcomeId)) throw ApiException.BadRequest("Geçersiz ya da eski sürümdeki öğrenme çıktısı.");
                if (link.Relation is < 0 or > 1) throw ApiException.BadRequest("Geçersiz ilişki türü.");
                if (link.Source is < 0 or > 2) throw ApiException.BadRequest("Geçersiz eşleştirme kaynağı.");
                if (link.Priority is < 1 or > 3) throw ApiException.BadRequest("Öncelik 1, 2 ya da 3 olmalıdır.");
                // [YZ] ağırlık artık öncelikten hesaplanır; istekteki ağırlık yalnızca eski gövdede önceliğe çevirmek için okunur
                if (list.All(x => x.OutcomeId != link.OutcomeId)) list.Add(link);
            }
        }
        // [YZ] Öncelik: verilmediyse (eski gövde: relation/weight ya da yalnızca çıktı kimlikleri) ilişki + ağırlıktan türetilir
        foreach (var key in wanted.Keys.ToList())
        {
            var list = wanted[key];
            int[] pri = list.All(x => x.Priority == null)
                ? OutcomePriorities.FromLegacy(list.Select(x => ((OutcomeRelation)x.Relation, x.Weight ?? 0)).ToList())
                : list.Select(x => x.Priority ?? 3).ToArray();
            if (OutcomePriorities.Validate(pri) is { } err)
                throw ApiException.BadRequest($"{(booklets.Count > 1 ? key.B + " kitapçığı " : "")}{key.Q}. soru: {err}");
            wanted[key] = list.Select((x, i) => x with { Priority = pri[i] }).ToList();
        }

        if (req.Links != null)
        {
            exam.SetBookletLinks(ValidLinks(exam, req.Links));
            // Şık karşılıkları yalnızca otomatik eşleştirme yapıldıysa gelir; gelmezse kayıtlı olanlar korunur
            if (req.OptionMaps != null) exam.SetBookletOptionMaps(ValidOptionMaps(exam, req.OptionMaps));
        }

        var existing = exam.QuestionOutcomes.ToList();
        var now = DateTime.UtcNow;
        var keep = new HashSet<QuestionOutcome>();

        // Eski (pasif) sürüme bağlı mevcut eşleştirmeler korunur (eski raporlar bozulmasın); aynı soruya aynı kodun etkin sürümü
        // seçildiyse eski bağlantı bırakılır.
        foreach (var grp in existing.Where(q => !validIds.Contains(q.LearningOutcomeId)).GroupBy(q => (q.Booklet, q.QuestionNo)))
        {
            wanted.TryGetValue(grp.Key, out var chosen);
            var chosenCodes = (chosen ?? new()).Select(c => byId[c.OutcomeId].Code).ToHashSet();
            foreach (var q in grp)
                if (!byId.TryGetValue(q.LearningOutcomeId, out var old) || !chosenCodes.Contains(old.Code)) keep.Add(q);
        }

        foreach (var ((b, qNo), links) in wanted)
        {
            var legacy = keep.Where(k => k.Booklet == b && k.QuestionNo == qNo).ToList();
            if (links.Count == 0 && legacy.Count == 0) continue;
            // [YZ] Ağırlıklar bir soru için öncelikten birlikte hesaplanır (toplam 1); eski sürüm bağlantıları çakışırsa bir alt önceliğe iner
            var priorities = OutcomePriorities.Normalize(links.Select(x => x.Priority ?? 3).Concat(legacy.Select(x => x.Priority)).ToList());
            var resolved = OutcomeWeights.FromPriorities(priorities);
            for (int i = 0; i < links.Count; i++)
            {
                var link = links[i];
                var row = existing.FirstOrDefault(e => e.Booklet == b && e.QuestionNo == qNo && e.LearningOutcomeId == link.OutcomeId);
                if (row == null)
                {
                    row = new QuestionOutcome { ExamId = exam.Id, Booklet = b, QuestionNo = qNo, LearningOutcomeId = link.OutcomeId };
                    exam.QuestionOutcomes.Add(row);
                }
                row.Priority = priorities[i];
                row.Relation = OutcomePriorities.RelationOf(priorities[i]);
                row.Weight = resolved[i];
                row.Rationale = (link.Rationale ?? "").Trim();
                row.Source = (LinkSource)link.Source;
                // [YZ] güven yalnızca yapay zekâ kaynaklı bağlantıda saklanır (elle eklenen/değiştirilen değil)
                row.AiConfidence = link.Source == (int)LinkSource.Ai && link.Confidence is int cf ? Math.Clamp(cf, 0, 100) : null;
                if (link.Approved)
                {
                    if (row.ApprovedAt == null) { row.ApprovedAt = now; row.ApprovedByUserId = userId > 0 ? userId : null; }
                }
                else { row.ApprovedAt = null; row.ApprovedByUserId = null; }
                keep.Add(row);
            }
            for (int i = 0; i < legacy.Count; i++)
            {
                legacy[i].Priority = priorities[links.Count + i];
                legacy[i].Relation = OutcomePriorities.RelationOf(legacy[i].Priority);
                legacy[i].Weight = resolved[links.Count + i];
            }
        }
        // Çıktısı hiç seçilmeyen sorularda eski sürüm bağlantıları yine korunur
        // Fark üzerinden güncelle (aynı anahtarlı kaydı silip yeniden eklemek EF'te çakışma yaratır)
        foreach (var q in existing.Where(q => !keep.Contains(q)))
        {
            _db.QuestionOutcomes.Remove(q);
            exam.QuestionOutcomes.Remove(q);
        }
        if (_audit != null)
            await _audit.LogAsync("OutcomeMappingSaved", "Exam", exam.Id.ToString(), null,
                new { Links = exam.QuestionOutcomes.Count, AiSourced = exam.QuestionOutcomes.Count(q => q.Source != 0) }, null, exam.Course?.DepartmentId);

        // Sınav girişi tamamlanırken pasif bırakılan proje notları silinir.
        foreach (var p in exam.Projects.Where(p => !p.IsActive).ToList())
        {
            _db.ExamProjects.Remove(p);
            exam.Projects.Remove(p);
        }
        // Soru puanları eşit değilse kitapçık karşılıkları puanı etkiler: yeniden hesapla
        if (!Scoring.AllEqual(McPoints(exam))) Recalculate(exam);
        // Son otomatik eşleştirme kaydedildi: artık 5. adımda yeniden yüklenmez (pencerede görünmeye devam eder)
        if (ReadAutoMatch(exam) is { Applied: false } am) WriteAutoMatch(exam, am with { Applied = true });
        bool wasCompleted = exam.CompletedStep >= 5;
        Touch(exam, 5);
        await _db.SaveChangesAsync();
        if (_audit != null && !wasCompleted)
            await _audit.LogAsync(AuditActions.ExamCompleted, "Exam", exam.Id.ToString(), null,
                new { exam.Type, StudentCount = exam.Results.Count }, null, courseId: exam.CourseId);
    }

    // =====================================================================
    // Puan hesabı
    // =====================================================================
    /// <summary>Ham puan ve nihai notu yeniden hesaplar. Sınavın AnswerKeys, OpticalRecords ve Results yüklü olmalı.</summary>
    public static void Recalculate(Exam exam)
    {
        var keys = exam.AnswerKeys.GroupBy(k => k.Booklet).ToDictionary(g => g.Key, g => g.First());
        var recs = exam.OpticalRecords.ToDictionary(r => r.Id);
        var projects = exam.Projects.Where(p => p.IsActive)
            .Select(p => new { p.Mode, p.Weight, Scores = p.GetScores() }).ToList();
        var pointCache = new Dictionary<string, double[]>();
        double[] PointsOf(string letter)
        {
            if (!pointCache.TryGetValue(letter, out var pts)) pointCache[letter] = pts = BookletPointsOf(exam, letter, out _);
            return pts;
        }

        foreach (var r in exam.Results)
        {
            double mc = 0;
            if (UsesOptical(exam))
            {
                if (r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var rec) && keys.Count > 0)
                {
                    var key = KeyFor(keys, rec.Booklet);
                    var ev = Scoring.Evaluate(rec.Answers, key.Answers);
                    r.Correct = ev.Correct;
                    r.Wrong = ev.Wrong;
                    r.Blank = ev.Blank;
                    mc = Scoring.RawScore(ev.PerQuestion, Scoring.ApplyRemoved(PointsOf(key.Booklet), key.Answers));   // iptal sorular dışarıda
                    // Karmada optik kaydı olan öğrenci girmiş sayılır
                    if (exam.Method == ExamMethod.Mixed) r.Absent = false;
                }
                else
                {
                    r.Correct = r.Wrong = r.Blank = 0;
                }
            }
            r.McScore = mc;
            r.RawScore = exam.Method switch
            {
                ExamMethod.MultipleChoice => mc,
                ExamMethod.OpenEnded => Math.Round(r.QuestionScores.Sum(), 2),
                _ => Math.Round(mc + r.QuestionScores.Sum(), 2),
            };

            r.FinalScore = r.Absent
                ? 0
                : Scoring.FinalScore(r.ManualScore ?? r.RawScore,
                    projects.Select(p => new ProjectInput(p.Mode, p.Weight,
                        p.Scores.TryGetValue(r.StudentNo, out var ps) ? ps : null)),
                    exam.CommonBonus + r.Bonus);
        }
    }

    // =====================================================================
    // Optik şablon sürümleme: yeniden ayrıştırma sınavın şablon kopyasını kullanır [SINAV]
    // =====================================================================
    /// <summary>
    /// Saklanan optik dosyayı sınavın şablon kopyasıyla (yoksa aktif şablonla) yeniden ayrıştırır ve mevcut kayıtların
    /// alanlarını (aynı satır numaralı) günceller. Satır sayısı değişmişse işlem yapılmaz (eşleşmeler bozulmasın).
    /// </summary>
    public async Task<int> ReparseOpticalAsync(Exam exam)
    {
        if (!UsesOptical(exam) || exam.OpticalFile == null) throw ApiException.BadRequest("Bu sınavda yeniden ayrıştırılacak bir optik dosya yok.");
        var active = await new OpticalLayoutService(_db).ActiveForCourseAsync(exam.CourseId)
                     ?? throw ApiException.BadRequest("Aktif optik form ayarı bulunamadı.");
        var layout = LayoutFor(exam, active);
        var parsed = OpticalParser.Parse(exam.OpticalFile, layout);
        var lines = parsed.Students.Concat(parsed.AnswerKeys).ToDictionary(l => l.LineNo);
        if (lines.Count != exam.OpticalRecords.Count || exam.OpticalRecords.Any(r => !lines.ContainsKey(r.LineNo)))
            throw ApiException.BadRequest("Optik dosya yeniden ayrıştırıldığında kayıt sayısı değişti; dosyayı yeniden yüklemeniz gerekir.");
        foreach (var r in exam.OpticalRecords)
        {
            var l = lines[r.LineNo];
            r.StudentNoRaw = l.StudentNo; r.NameRaw = l.Name; r.ExamTypeCode = l.ExamTypeCode;
            r.Booklet = l.Booklet; r.Answers = l.Answers; r.IsAnswerKey = l.IsAnswerKey;
        }
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return exam.OpticalRecords.Count;
    }

    /// <summary>Öğrencinin kitapçığına ait anahtar; bulunamazsa A (ya da ilk) kitapçık kullanılır.</summary>
    public static AnswerKey KeyFor(Dictionary<string, AnswerKey> keys, string booklet)
    {
        if (keys.TryGetValue(booklet, out var k)) return k;
        if (keys.TryGetValue("A", out k)) return k;
        return keys.Values.First();
    }

    /// <summary>Sihirbaz adımları için gerekli tüm ilişkilerle sınavı yükleyen sorgu eki.</summary>
    public static IQueryable<Exam> IncludeAll(IQueryable<Exam> q) => q
        .Include(e => e.AnswerKeys)
        .Include(e => e.OpticalRecords)
        .Include(e => e.Results)
        .Include(e => e.QuestionOutcomes)
        .Include(e => e.Projects);
}
