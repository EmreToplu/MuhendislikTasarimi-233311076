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
    public ExamService(AppDbContext db) => _db = db;

    public static readonly string[] BookletLetters = { "A", "B", "C", "D" };

    public static ExamDto ToDto(Exam e) => new(
        e.Id, e.CourseId, e.Course.Code, e.Course.Name, e.Course.AcademicYear,
        e.Type, e.Method, e.CompletedStep, e.TotalPoints, e.QuestionCount, e.BookletCount,
        e.QuestionPoints, e.CommonBonus,
        e.OpticalFileName, e.ClassListFileName, e.ExamTypeWarning);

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
        if (exam.Method == ExamMethod.MultipleChoice && (optical == null || optical.Length == 0))
            throw ApiException.BadRequest("Optik dosyası (.txt) yüklenmelidir.");

        List<ListStudent> students;
        await using (var s = classList.OpenReadStream())
            students = ExcelService.ReadStudentList(s);

        OpticalParseResult? parsed = null;
        byte[]? opticalBytes = null;
        var layout = await _db.OpticalLayouts.FirstOrDefaultAsync(l => l.IsActive)
                     ?? throw ApiException.BadRequest("Aktif optik form ayarı bulunamadı. Yöneticinize başvurun.");

        if (exam.Method == ExamMethod.MultipleChoice)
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

        // Otomatik eşleştirme
        if (parsed != null)
        {
            var pairs = StudentMatcher.Match(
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
        exam.ExamTypeWarning = parsed == null ? null : OpticalParser.CheckExamType(parsed.Students, exam.Type, layout);
        if (parsed != null)
        {
            exam.QuestionCount = parsed.DetectedQuestionCount;
            exam.BookletCount = Math.Clamp(parsed.AnswerKeys.Select(k => k.Booklet).Where(b => b.Length > 0).Distinct().Count(), 1, 4);
        }
        _db.ExamProjects.RemoveRange(_db.ExamProjects.Where(x => x.ExamId == exam.Id));
        exam.ProjectMode = ProjectMode.None;
        exam.ProjectWeight = 0;
        exam.CommonBonus = 0;
        exam.CompletedStep = 1;
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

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
                .Select(b => new BookletKeyDto(b, Enumerable.Repeat("", exam.QuestionCount).ToArray()))
                .ToList();

        var detected = opticalKeys.Count > 0 ? opticalKeys.Max(k => k.Answers.Length) : exam.QuestionCount;
        // Şık sayısı: optikteki tüm satırlarda (öğrenci + anahtar) ve kayıtlı anahtarda geçen en büyük şık
        var choiceCount = Scoring.DetectChoiceCount(
            exam.OpticalRecords.Select(r => r.Answers).Concat(exam.AnswerKeys.SelectMany(k => k.Answers.Where(a => a != "*"))));
        return new AnswerKeyDto(exam.TotalPoints, exam.QuestionCount, exam.BookletCount, keys, opticalKeys,
            exam.QuestionPoints, detected, choiceCount, null, exam.AnswerKeyAiSourced, exam.AnswerKeyApprovedAt);
    }

    public async Task SaveAnswerKeyAsync(Exam exam, SaveAnswerKeyRequest req, int userId = 0)
    {
        RequireStep(exam, 2);
        if (req.QuestionCount < 1 || req.QuestionCount > 200)
            throw ApiException.BadRequest("Soru sayısı 1 ile 200 arasında olmalıdır.");

        if (exam.Method == ExamMethod.MultipleChoice)
        {
            if (req.TotalPoints <= 0) throw ApiException.BadRequest("Toplam puan 0'dan büyük olmalıdır.");
            if (req.BookletCount < 1 || req.BookletCount > 4) throw ApiException.BadRequest("Kitapçık sayısı 1 ile 4 arasında olmalıdır.");

            var expected = BookletLetters.Take(req.BookletCount).ToList();
            var newKeys = new List<AnswerKey>();
            foreach (var letter in expected)
            {
                var k = req.Keys.FirstOrDefault(x => x.Booklet == letter)
                        ?? throw ApiException.BadRequest($"{letter} kitapçığının cevap anahtarı girilmedi.");
                if (k.Answers.Length != req.QuestionCount)
                    throw ApiException.BadRequest($"{letter} kitapçığında {req.QuestionCount} soru için cevap olmalıdır.");

                var normalized = new string[req.QuestionCount];
                for (int i = 0; i < req.QuestionCount; i++)
                {
                    var a = (k.Answers[i] ?? "").Trim().ToUpperInvariant();
                    if (a == "*") { normalized[i] = "*"; continue; }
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
            exam.TotalPoints = req.TotalPoints;
            exam.BookletCount = req.BookletCount;
            exam.QuestionPoints = Array.Empty<double>();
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
        foreach (var q in exam.QuestionOutcomes.Where(q => q.QuestionNo > req.QuestionCount || !keptBooklets.Contains(q.Booklet)).ToList())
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
        // TODO-AUDIT: cevap anahtarı kaydı/onayı (kullanıcı, kaynak: elle/YZ)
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

        var rows = exam.Results.OrderBy(r => r.StudentNo).Select(r =>
        {
            OpticalRecord? rec = r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var x) ? x : null;
            var suggestions = rec == null
                ? StudentMatcher.Suggest(new MatchStudent(r.Id, r.StudentNo, r.FullName), unusedMatch)
                    .Select(m => ToRecordDto(recs[m.Id])).ToList()
                : new List<OpticalRecordDto>();
            var status = rec == null ? MatchStatus.None : r.MatchStatus;
            var note = status == MatchStatus.Fuzzy && rec != null ? StudentMatcher.Explain(r.StudentNo, rec.StudentNoRaw) : null;
            return new MatchingRowDto(r.Id, r.StudentNo, r.FullName, rec?.Id, status,
                rec?.StudentNoRaw, rec?.NameRaw, note, suggestions);
        }).ToList();

        return new MatchingDto(
            rows.Count,
            rows.Count(r => r.MatchType == MatchStatus.Exact),
            rows.Count(r => r.MatchType == MatchStatus.Fuzzy),
            rows.Count(r => r.MatchType == MatchStatus.Manual),
            rows.Count(r => r.RecordId == null),
            rows, unusedDto, recs.Values.OrderBy(r => r.StudentNoRaw).Select(ToRecordDto).ToList());
    }

    private static OpticalRecordDto ToRecordDto(OpticalRecord r) => new(r.Id, r.StudentNoRaw, r.NameRaw, r.Booklet);

    public async Task SaveMatchingAsync(Exam exam, SaveMatchingRequest req)
    {
        RequireStep(exam, 3);
        if (exam.Method == ExamMethod.MultipleChoice)
        {
            var recIds = exam.OpticalRecords.Where(r => !r.IsAnswerKey).Select(r => r.Id).ToHashSet();
            var results = exam.Results.ToDictionary(r => r.Id);
            foreach (var m in req.Matches)
            {
                if (!results.TryGetValue(m.ResultId, out var res)) throw ApiException.BadRequest("Geçersiz öğrenci kaydı.");
                if (m.RecordId != null && !recIds.Contains(m.RecordId.Value)) throw ApiException.BadRequest("Geçersiz optik kaydı.");
                if (res.OpticalRecordId == m.RecordId) continue;

                res.OpticalRecordId = m.RecordId;
                res.MatchStatus = m.RecordId == null ? MatchStatus.None : MatchStatus.Manual;
                res.Absent = m.RecordId == null;
            }

            var dup = exam.Results.Where(r => r.OpticalRecordId != null)
                .GroupBy(r => r.OpticalRecordId).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
                throw ApiException.BadRequest($"Aynı optik kaydı birden fazla öğrenciye atanamaz ({string.Join(", ", dup.Select(d => d.StudentNo))}).");
        }

        Recalculate(exam);
        Touch(exam, 3);
        await _db.SaveChangesAsync();
    }

    // =====================================================================
    // 4) Not düzenleme
    // =====================================================================
    public static ExamProjectDto ToProjectDto(ExamProject p) => new(p.Id, p.Name, p.Mode, p.Weight, p.IsActive, p.GetScores().Count);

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
            r.FinalScore, r.QuestionScores)).ToList();
        return new GradesDto(exam.Method, exam.QuestionCount, exam.QuestionPoints, exam.TotalPoints,
            exam.CommonBonus, projects.Select(ToProjectDto).ToList(), rows);
    }

    public async Task SaveGradesAsync(Exam exam, SaveGradesRequest req)
    {
        RequireStep(exam, 4);
        if (req.CommonBonus < -100 || req.CommonBonus > 100)
            throw ApiException.BadRequest("Ortak bonus puanı geçersiz.");

        var results = exam.Results.ToDictionary(r => r.Id);
        foreach (var e in req.Rows)
        {
            if (!results.TryGetValue(e.ResultId, out var r)) throw ApiException.BadRequest("Geçersiz öğrenci kaydı.");
            if (e.Bonus < -100 || e.Bonus > 100)
                throw ApiException.BadRequest($"{r.StudentNo}: bonus puanı geçersiz.");

            r.Bonus = e.Bonus;
            if (e.Absent != null) r.Absent = e.Absent.Value;

            if (exam.Method == ExamMethod.OpenEnded && e.QuestionScores != null)
            {
                if (e.QuestionScores.Length != exam.QuestionCount)
                    throw ApiException.BadRequest($"{r.StudentNo}: her soru için puan girilmelidir.");
                for (int i = 0; i < e.QuestionScores.Length; i++)
                    if (e.QuestionScores[i] < 0 || e.QuestionScores[i] > exam.QuestionPoints[i])
                        throw ApiException.BadRequest($"{r.StudentNo}: {i + 1}. soru puanı 0 ile {exam.QuestionPoints[i]} arasında olmalıdır.");
                r.QuestionScores = e.QuestionScores;
            }
        }

        exam.CommonBonus = req.CommonBonus;
        Recalculate(exam);
        Touch(exam, 4);
        await _db.SaveChangesAsync();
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
    public async Task<ProjectImportResultDto> AddProjectAsync(Exam exam, IFormFile file, string? name, ProjectMode mode, double weight)
    {
        RequireStep(exam, 4);
        ValidateProject(exam, null, mode, weight, true);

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
            Name = string.IsNullOrWhiteSpace(name) ? $"Proje {exam.Projects.Count + 1}" : name.Trim(),
            Mode = mode,
            Weight = weight,
            IsActive = true,
        };
        project.SetScores(scores);
        exam.Projects.Add(project);
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return new ProjectImportResultDto(scores.Count, unmatched, ToProjectDto(project));
    }

    public async Task<ExamProjectDto> UpdateProjectAsync(Exam exam, int projectId, SaveProjectRequest req)
    {
        RequireStep(exam, 4);
        var p = exam.Projects.FirstOrDefault(x => x.Id == projectId) ?? throw ApiException.NotFound("Proje bulunamadı.");
        ValidateProject(exam, projectId, req.Mode, req.Weight, req.IsActive);
        p.Name = string.IsNullOrWhiteSpace(req.Name) ? p.Name : req.Name.Trim();
        p.Mode = req.Mode;
        p.Weight = req.Weight;
        p.IsActive = req.IsActive;
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return ToProjectDto(p);
    }

    public async Task DeleteProjectAsync(Exam exam, int projectId)
    {
        RequireStep(exam, 4);
        var p = exam.Projects.FirstOrDefault(x => x.Id == projectId) ?? throw ApiException.NotFound("Proje bulunamadı.");
        _db.ExamProjects.Remove(p);
        exam.Projects.Remove(p);
        Recalculate(exam);
        exam.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    // =====================================================================
    // 5) Öğrenme çıktıları
    // =====================================================================
    /// <summary>Sınavın kitapçıkları: çoktan seçmelide cevap anahtarındaki harfler, açık uçluda yalnızca "A".</summary>
    public static List<string> BookletsOf(Exam exam)
    {
        var list = exam.Method == ExamMethod.MultipleChoice
            ? exam.AnswerKeys.Select(k => k.Booklet).Distinct().OrderBy(b => b).ToList()
            : new List<string>();
        return list.Count > 0 ? list : new List<string> { "A" };
    }

    /// <summary>Sınavı tüm alt kayıtlarıyla siler (anahtar, optik, sonuç, çıktı eşleştirmesi, proje — cascade).</summary>
    public async Task DeleteAsync(Exam exam)
    {
        _db.Exams.Remove(exam);
        await _db.SaveChangesAsync();
    }

    /// <summary>Geçerli kitapçık ve soru aralığındaki karşılıkları bırakır (ilk kitapçık anahtar olarak yer almaz, her soru bir kez).</summary>
    public static Dictionary<string, Dictionary<int, int>> ValidLinks(Exam exam, Dictionary<string, Dictionary<int, int>> links)
    {
        var booklets = BookletsOf(exam);
        var result = new Dictionary<string, Dictionary<int, int>>();
        foreach (var (b, map) in links)
        {
            if (b == booklets[0] || !booklets.Contains(b)) continue;
            var used = new HashSet<int>();
            var clean = new Dictionary<int, int>();
            foreach (var (a, o) in map.OrderBy(x => x.Key))
                if (a >= 1 && a <= exam.QuestionCount && o >= 1 && o <= exam.QuestionCount && used.Add(o)) clean[a] = o;
            if (clean.Count > 0) result[b] = clean;
        }
        return result;
    }

    public async Task<OutcomesDto> GetOutcomesAsync(Exam exam)
    {
        RequireStep(exam, 5);
        var code = exam.Course.Code;
        // [YZ] 5. adım yalnızca etkin (aktif) sürümleri gösterir; eski sürümlere bağlı eşleştirmeler "Retired" olarak bilgi verilir
        var all = await _db.LearningOutcomes.Where(o => o.CourseCode == code).ToListAsync();
        var outcomes = all.Where(o => o.IsActive).OrderBy(o => o.Code).ToList();
        var activeIds = outcomes.Select(o => o.Id).ToHashSet();
        var bologna = await _db.BolognaOutcomes.CountAsync(b => b.CourseCode == code);
        var booklets = BookletsOf(exam);
        var map = booklets.SelectMany(b => Enumerable.Range(1, exam.QuestionCount)
                .Select(q =>
                {
                    var rows = exam.QuestionOutcomes.Where(x => x.Booklet == b && x.QuestionNo == q && activeIds.Contains(x.LearningOutcomeId)).ToList();
                    return new QuestionOutcomeMapDto(q, rows.Select(x => x.LearningOutcomeId).ToArray(), b,
                        rows.Select(x => new OutcomeLinkDto(x.LearningOutcomeId, (int)x.Relation, x.Weight, x.Rationale, (int)x.Source, x.ApprovedAt != null)).ToList());
                }))
            .ToList();
        var byId = all.ToDictionary(o => o.Id);
        var retired = exam.QuestionOutcomes.Where(x => byId.TryGetValue(x.LearningOutcomeId, out var o) && !o.IsActive)
            .GroupBy(x => (x.LearningOutcomeId, x.Booklet))
            .Select(g => new RetiredLinkDto(byId[g.Key.LearningOutcomeId].Code, byId[g.Key.LearningOutcomeId].Version, g.Key.Booklet,
                g.Select(x => x.QuestionNo).OrderBy(n => n).ToArray()))
            .OrderBy(r => r.Code).ThenBy(r => r.Booklet).ToList();
        return new OutcomesDto(code, exam.QuestionCount,
            outcomes.Select(o => new OutcomeDto(o.Id, o.Code, o.Description, o.Version, o.IsActive)).ToList(), bologna, map, booklets,
            ValidLinks(exam, exam.GetBookletLinks()), retired);
    }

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
            if (m.QuestionNo < 1 || m.QuestionNo > exam.QuestionCount) continue;
            // Links verilmediyse (eski istemci) çıktı kimlikleri elle girilmiş birincil bağlantı sayılır
            var links = m.Links ?? m.OutcomeIds.Select(id => new OutcomeLinkDto(id, 0, null, null, 0, true)).ToList();
            var list = wanted.TryGetValue((b, m.QuestionNo), out var l) ? l : wanted[(b, m.QuestionNo)] = new();
            foreach (var link in links)
            {
                if (!validIds.Contains(link.OutcomeId)) throw ApiException.BadRequest("Geçersiz ya da eski sürümdeki öğrenme çıktısı.");
                if (link.Relation is < 0 or > 1) throw ApiException.BadRequest("Geçersiz ilişki türü.");
                if (link.Source is < 0 or > 2) throw ApiException.BadRequest("Geçersiz eşleştirme kaynağı.");
                if (link.Weight is { } w && (double.IsNaN(w) || w < 0 || w > 1)) throw ApiException.BadRequest("Ağırlık 0 ile 1 arasında olmalıdır.");
                if (list.All(x => x.OutcomeId != link.OutcomeId)) list.Add(link);
            }
        }

        if (req.Links != null) exam.SetBookletLinks(ValidLinks(exam, req.Links));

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
            // Ağırlıklar bir soru için birlikte normalize edilir (toplam 1)
            var relations = links.Select(x => (OutcomeRelation)x.Relation).Concat(legacy.Select(x => x.Relation)).ToList();
            var weights = links.Select(x => x.Weight).Concat(legacy.Select(x => (double?)x.Weight)).ToList();
            var resolved = OutcomeWeights.Resolve(relations, weights);
            for (int i = 0; i < links.Count; i++)
            {
                var link = links[i];
                var row = existing.FirstOrDefault(e => e.Booklet == b && e.QuestionNo == qNo && e.LearningOutcomeId == link.OutcomeId);
                if (row == null)
                {
                    row = new QuestionOutcome { ExamId = exam.Id, Booklet = b, QuestionNo = qNo, LearningOutcomeId = link.OutcomeId };
                    exam.QuestionOutcomes.Add(row);
                }
                row.Relation = (OutcomeRelation)link.Relation;
                row.Weight = resolved[i];
                row.Rationale = (link.Rationale ?? "").Trim();
                row.Source = (LinkSource)link.Source;
                if (link.Approved)
                {
                    if (row.ApprovedAt == null) { row.ApprovedAt = now; row.ApprovedByUserId = userId > 0 ? userId : null; }
                }
                else { row.ApprovedAt = null; row.ApprovedByUserId = null; }
                keep.Add(row);
            }
            for (int i = 0; i < legacy.Count; i++) legacy[i].Weight = resolved[links.Count + i];
        }
        // Çıktısı hiç seçilmeyen sorularda eski sürüm bağlantıları yine korunur
        // Fark üzerinden güncelle (aynı anahtarlı kaydı silip yeniden eklemek EF'te çakışma yaratır)
        foreach (var q in existing.Where(q => !keep.Contains(q)))
        {
            _db.QuestionOutcomes.Remove(q);
            exam.QuestionOutcomes.Remove(q);
        }
        // TODO-AUDIT: soru–çıktı eşleştirmesi kaydı (YZ önerisinin kabulü/düzenlenmesi/silinmesi)

        // Sınav girişi tamamlanırken pasif bırakılan proje notları silinir.
        foreach (var p in exam.Projects.Where(p => !p.IsActive).ToList())
        {
            _db.ExamProjects.Remove(p);
            exam.Projects.Remove(p);
        }
        Touch(exam, 5);
        await _db.SaveChangesAsync();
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

        foreach (var r in exam.Results)
        {
            if (exam.Method == ExamMethod.MultipleChoice)
            {
                if (r.OpticalRecordId != null && recs.TryGetValue(r.OpticalRecordId.Value, out var rec) && keys.Count > 0)
                {
                    var key = KeyFor(keys, rec.Booklet);
                    var ev = Scoring.Evaluate(rec.Answers, key.Answers);
                    r.Correct = ev.Correct;
                    r.Wrong = ev.Wrong;
                    r.Blank = ev.Blank;
                    r.RawScore = Scoring.RawScore(ev.Correct, exam.TotalPoints, exam.QuestionCount);
                }
                else
                {
                    r.Correct = r.Wrong = r.Blank = 0;
                    r.RawScore = 0;
                }
            }
            else
            {
                r.RawScore = Math.Round(r.QuestionScores.Sum(), 2);
            }

            r.FinalScore = r.Absent
                ? 0
                : Scoring.FinalScore(r.ManualScore ?? r.RawScore,
                    projects.Select(p => new ProjectInput(p.Mode, p.Weight,
                        p.Scores.TryGetValue(r.StudentNo, out var ps) ? ps : null)),
                    exam.CommonBonus + r.Bonus);
        }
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
