using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Data;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Dtos;
using SinavDegerlendirme.Api.Logic;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// İşlem kayıtlarını okunur hâle getirir: varlık numarası yerine adı ("BIL101 Bilgisayar Müh. Giriş · Vize, 2026-2027 Güz"),
/// eski/yeni değer JSON'u yerine Türkçe etiketli satırlar. Kayıt numaraları (kullanıcı, ders, bölüm) adlarıyla gösterilir.
/// Silinmiş kayıtlarda ad, kaydın kendi içeriğinden (Ad, Kod) alınır.
/// </summary>
public class AuditPresenter
{
    private readonly AppDbContext _db;
    public AuditPresenter(AppDbContext db) => _db = db;

    /// <summary>[KAYIT] İşlem ve kayıt türü Türkçe adları (arayüzdeki lib/labels.ts ile aynı; açılır liste ve dışa aktarma için).</summary>
    public static readonly Dictionary<string, string> ActionLabels = new()
    {
        ["GradesUndone"] = "Not değişikliği geri alındı",
        ["TermFinalized"] = "Dönem notları kesinleştirildi",
        ["TermRefinalized"] = "Dönem notları yeniden kesinleştirildi",
        ["ComponentWeightChanged"] = "Bileşenin payı değiştirildi",
        ["UserCreated"] = "Kullanıcı eklendi",
        ["TempPasswordViewed"] = "Geçici şifre görüntülendi",
        ["UserUpdated"] = "Kullanıcı düzenlendi",
        ["UserDeleted"] = "Kullanıcı silindi",
        ["UserDeactivated"] = "Kullanıcı pasifleştirildi",
        ["UserActivated"] = "Kullanıcı etkinleştirildi",
        ["UserRoleChanged"] = "Rol değiştirildi",
        ["UserCoursesChanged"] = "Kullanıcının dersleri değiştirildi",
        ["PasswordResetApproved"] = "Şifre sıfırlama onaylandı",
        ["PasswordResetRejected"] = "Şifre sıfırlama reddedildi",
        ["PasswordChanged"] = "Şifre değiştirildi",
        ["LoginFailed"] = "Başarısız giriş denemesi",
        ["AssistantAssigned"] = "Asistan atandı",
        ["AssistantRemoved"] = "Asistan yetkisi kaldırıldı",
        ["InstructorsAssigned"] = "Öğretim elemanı atandı",
        ["CourseUpdated"] = "Ders bilgisi değiştirildi",
        ["CourseDeleted"] = "Ders silindi",
        ["TermOpened"] = "Dönem açıldı",
        ["TermReopened"] = "Dönem yeniden açıldı",
        ["TermClosed"] = "Dönem kapatıldı",
        ["TermArchived"] = "Dönem arşivlendi",
        ["DepartmentCreated"] = "Bölüm eklendi",
        ["DepartmentUpdated"] = "Bölüm düzenlendi",
        ["DepartmentDeleted"] = "Bölüm silindi",
        ["DepartmentHeadAssigned"] = "Bölüm başkanı atandı",
        ["FacultyUpdated"] = "Fakülte düzenlendi",
        ["BackupCreated"] = "Yedek alındı",
        ["BackupUploaded"] = "Yedek dosyası yüklendi",
        ["BackupRestored"] = "Yedek geri yüklendi",
        ["BackupScheduleChanged"] = "Otomatik yedek ayarı değişti",
        ["AnswerKeySaved"] = "Cevap anahtarı kaydedildi",
        ["GradesChanged"] = "Not değiştirildi",
        ["ProjectScoresChanged"] = "Bileşen notları değiştirildi",
        ["OutcomeMappingSaved"] = "Soru–çıktı eşleştirmesi kaydedildi",
        ["OutcomeVersioned"] = "Öğrenme çıktısı güncellendi",
        ["EvaluationPlanChanged"] = "Değerlendirme planı değiştirildi",
        ["BolognaApplied"] = "Bologna değişiklikleri uygulandı",
        ["ImprovementCreated"] = "İyileştirme kaydı eklendi",
        ["ImprovementUpdated"] = "İyileştirme kaydı düzenlendi",
        ["ImprovementDeleted"] = "İyileştirme kaydı silindi",
        ["SuggestionDecided"] = "YZ önerisi karara bağlandı",
        ["AiAnalysisGenerated"] = "YZ analizi oluşturuldu",
        ["AiSettingsChanged"] = "YZ ayarları değiştirildi",
        ["AiKeyAdded"] = "YZ API anahtarı eklendi",
        ["AiKeyDeleted"] = "YZ API anahtarı silindi",
        ["ExamCreated"] = "Sınav girişi oluşturuldu",
        ["ExamFilesUploaded"] = "Sınav dosyaları yüklendi",
        ["StudentMatchingSaved"] = "Öğrenci eşleştirmesi kaydedildi",
        ["GradesSaved"] = "Notlar kaydedildi",
        ["ExamCompleted"] = "Sınav tamamlandı",
        ["ExamReset"] = "Sınav girişi sıfırlandı",
        ["ReportDownloaded"] = "Rapor indirildi",
        ["AuditExported"] = "İşlem kayıtları indirildi",
        ["ReportSubmitted"] = "Rapor bölüm başkanlığına gönderildi",
        ["ReportRevisionRequested"] = "Rapordan revizyon istendi",
        ["ReportReturnedToDraft"] = "Rapor değişiklik nedeniyle taslağa döndü",
        ["TermReportSubmitted"] = "Dönem değerlendirmesi raporu gönderildi",
        ["TermReportRevisionRequested"] = "Dönem değerlendirmesi raporundan revizyon istendi",
        ["TermReportReturnedToDraft"] = "Dönem değerlendirmesi raporu taslağa döndü",
        ["ExemplarCountsChanged"] = "Örnek kâğıt sayıları değiştirildi",
        ["AiModelsChanged"] = "Yapay zekâ model sırası değiştirildi",
        // [YONETIM] yönetim paneli işlemleri
        ["SysAdminCreated"] = "Sistem yöneticisi eklendi",
        ["SysAdminActivated"] = "Sistem yöneticisi etkinleştirildi",
        ["SysAdminDeactivated"] = "Sistem yöneticisi pasife alındı",
        ["SysAdminPasswordReset"] = "Sistem yöneticisi şifresi sıfırlandı",
        ["SysAdminPasswordChanged"] = "Sistem yöneticisi şifresini değiştirdi",
        ["AccountLocked"] = "Hesap kilitlendi",
        ["AccountUnlocked"] = "Hesap kilidi açıldı",
        ["PasswordRequestRejected"] = "Şifre talebi reddedildi",
        ["FacultyCreated"] = "Fakülte oluşturuldu",
        ["FacultyActivated"] = "Fakülte etkinleştirildi",
        ["FacultyDeactivated"] = "Fakülte pasife alındı",
        ["PasswordPolicyChanged"] = "Şifre politikası değiştirildi",
        ["MaintenanceChanged"] = "Bakım modu veya duyuru değiştirildi",
        ["OpticalLayoutCreated"] = "Optik form düzeni eklendi",
        ["OpticalLayoutUpdated"] = "Optik form düzeni güncellendi",
        ["OpticalLayoutActivated"] = "Optik form düzeni etkinleştirildi",
        ["OpticalLayoutDeleted"] = "Optik form düzeni silindi",
        ["AiUnitChanged"] = "Birim için yapay zekâ ayarı değiştirildi",
        ["BolognaUrlChanged"] = "Bologna Birimler adresi değiştirildi",
        ["BolognaImportStarted"] = "Bologna'dan aktarım başlatıldı",
        ["BolognaOutcomesApplied"] = "Bologna öğrenim çıktıları işlendi",
        ["AiKeysReordered"] = "Yapay zekâ anahtar sırası değiştirildi",
        ["BolognaImportApplied"] = "Bologna'dan aktarım uygulandı",
        ["TempPasswordReset"] = "Yeni geçici şifre üretildi",
        ["ExamEvaluationEdited"] = "Sınav değerlendirmesi düzenlendi",
    };

    public static readonly Dictionary<string, string> EntityLabels = new()
    {
        ["User"] = "Kullanıcı",
        ["Course"] = "Ders",
        ["CourseInstructor"] = "Derse atama",
        ["Department"] = "Bölüm",
        ["Faculty"] = "Fakülte",
        ["Backup"] = "Yedek",
        ["AcademicTerm"] = "Akademik dönem",
        ["Auth"] = "Oturum",
        ["Exam"] = "Sınav",
        ["DepartmentCatalogCourse"] = "Katalog dersi",
        ["LearningOutcome"] = "Öğrenme çıktısı",
        ["ImprovementAction"] = "İyileştirme kaydı",
        ["ImprovementSuggestion"] = "YZ önerisi",
        ["AiApiKey"] = "YZ API anahtarı",
        ["SystemSettings"] = "Sistem ayarları",
        ["Bologna"] = "Bologna",
        ["SystemAdmin"] = "Sistem yöneticisi",
        ["OpticalLayout"] = "Optik form düzeni",
        ["AuditLog"] = "İşlem kayıtları",
    };

    public static string ActionLabel(string a) => ActionLabels.TryGetValue(a, out var v) ? v : a;
    public static string EntityLabel(string e) => EntityLabels.TryGetValue(e, out var v) ? v : e;

    private Dictionary<int, string> _users = new(), _courses = new(), _exams = new(), _depts = new(), _terms = new(),
        _faculties = new(), _catalog = new(), _outcomes = new();

    public async Task<List<AuditLogDto>> PresentAsync(List<AuditLog> logs)
    {
        var parsed = logs.Select(l => (Log: l, Old: Parse(l.OldValue), New: Parse(l.NewValue))).ToList();

        // Hangi kayıtların adına ihtiyaç var: varlığın kendisi + içerikteki kişi/ders/bölüm numaraları
        var ids = new Dictionary<string, HashSet<int>>();
        void Need(string kind, int? id) { if (id is > 0) (ids.TryGetValue(kind, out var s) ? s : ids[kind] = new()).Add(id.Value); }
        foreach (var (l, o, n) in parsed)
        {
            if (l.Entity == "CourseInstructor" && l.EntityId?.Split(':') is [var c, var u])
            { Need("Course", ToInt(c)); Need("User", ToInt(u)); }
            else Need(l.Entity, ToInt(l.EntityId));
            Need("Course", l.CourseId);
            foreach (var doc in new[] { o, n })
                if (doc is { } d) CollectRefs(d, Need);
        }

        async Task<Dictionary<int, string>> Load<T>(string kind, IQueryable<T> q, Func<IQueryable<T>, HashSet<int>, Task<Dictionary<int, string>>> f)
            => ids.TryGetValue(kind, out var s) && s.Count > 0 ? await f(q, s) : new();

        _users = await Load("User", _db.Users.AsNoTracking(), async (q, s) =>
            (await q.Where(x => s.Contains(x.Id)).Select(x => new { x.Id, x.Title, x.FullName }).ToListAsync())
            .ToDictionary(x => x.Id, x => string.IsNullOrWhiteSpace(x.Title) ? x.FullName : $"{x.Title!.Trim()} {x.FullName}"));
        _courses = await Load("Course", _db.Courses.AsNoTracking(), async (q, s) =>
            (await q.Where(x => s.Contains(x.Id)).Select(x => new { x.Id, x.Code, x.Name, x.AcademicYear, x.Semester }).ToListAsync())
            .ToDictionary(x => x.Id, x => $"{x.Code} {x.Name}, {x.AcademicYear} {TermGuard.Label(x.Semester)}"));
        _exams = await Load("Exam", _db.Exams.AsNoTracking(), async (q, s) =>
            (await q.Where(x => s.Contains(x.Id)).Select(x => new { x.Id, x.Title, x.Type, x.Course!.Code, x.Course.Name, x.Course.AcademicYear, x.Course.Semester }).ToListAsync())
            .ToDictionary(x => x.Id, x => $"{x.Code} {x.Name} · {(string.IsNullOrWhiteSpace(x.Title) ? OpticalParser.ExamTypeName(x.Type) : x.Title!.Trim())}, {x.AcademicYear} {TermGuard.Label(x.Semester)}"));
        _depts = await Load("Department", _db.Departments.AsNoTracking(), async (q, s) =>
            await q.Where(x => s.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        _faculties = await Load("Faculty", _db.Faculties.AsNoTracking(), async (q, s) =>
            await q.Where(x => s.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        _catalog = await Load("DepartmentCatalogCourse", _db.DepartmentCatalogCourses.AsNoTracking(), async (q, s) =>
            await q.Where(x => s.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => $"{x.Code} {x.Name}"));
        _outcomes = await Load("LearningOutcome", _db.LearningOutcomes.AsNoTracking(), async (q, s) =>
            await q.Where(x => s.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => $"{x.CourseCode} {x.Code}"));
        // Dönemin bölüm adı da gerekir: önce dönemler, sonra eksik bölümler
        if (ids.TryGetValue("AcademicTerm", out var ts) && ts.Count > 0)
        {
            var terms = await _db.AcademicTerms.AsNoTracking().Where(x => ts.Contains(x.Id)).ToListAsync();
            var missing = terms.Where(t => t.DepartmentId is { } d && !_depts.ContainsKey(d)).Select(t => t.DepartmentId!.Value).ToHashSet();
            if (missing.Count > 0)
                foreach (var d in await _db.Departments.AsNoTracking().Where(x => missing.Contains(x.Id)).ToListAsync()) _depts[d.Id] = d.Name;
            _terms = terms.ToDictionary(t => t.Id, t => $"{t.Year} {TermGuard.Label(t.Semester)} · {(t.DepartmentId is { } d && _depts.TryGetValue(d, out var dn) ? dn : "tüm bölümler")}");
        }

        // [YONETIM] kaydın bölüm adı
        var deptMissing = parsed.Where(p => p.Log.DepartmentId is { } d && !_depts.ContainsKey(d)).Select(p => p.Log.DepartmentId!.Value).Distinct().ToList();
        if (deptMissing.Count > 0)
            foreach (var d in await _db.Departments.AsNoTracking().Where(x => deptMissing.Contains(x.Id)).ToListAsync()) _depts[d.Id] = d.Name;

        return parsed.Select(p => new AuditLogDto(p.Log.Id, p.Log.At, p.Log.UserId, p.Log.UserName, p.Log.Action, p.Log.Entity, p.Log.EntityId,
            p.Log.OldValue, p.Log.NewValue, p.Log.Reason, p.Log.Ip, p.Log.DepartmentId,
            EntityName(p.Log, p.Old, p.New), Details(p.Log, p.Old, p.New),
            p.Log.CourseId, p.Log.CourseId is { } cid ? (_courses.TryGetValue(cid, out var cn) ? cn : "silinmiş ders") : null,
            p.Log.UserRole, p.Log.UserAgent, p.Log.RequestPath,
            p.Log.DepartmentId is { } did && _depts.TryGetValue(did, out var dname) ? dname : null)).ToList();
    }

    // ------------------------------------------------------------------ varlık adı

    private string? EntityName(AuditLog l, JsonElement? o, JsonElement? n)
    {
        var id = ToInt(l.EntityId);
        string? Known(Dictionary<int, string> map) => id is { } i && map.TryGetValue(i, out var v) ? v : null;
        var name = l.Entity switch
        {
            "User" => Known(_users) ?? Prop(n, o, "FullName") ?? Prop(n, o, "Email"),
            "Course" => Known(_courses) ?? Join(Prop(n, o, "Code"), Prop(n, o, "Name")),
            "Exam" => Known(_exams),
            "Department" => Known(_depts) ?? Prop(n, o, "Name"),
            "Faculty" => Known(_faculties) ?? Prop(n, o, "Name"),
            "AcademicTerm" => Known(_terms) ?? Join(Prop(n, o, "Year"), Value("Semester", Raw(n, o, "Semester"))),
            "DepartmentCatalogCourse" => Known(_catalog) ?? Join(Prop(n, o, "Code"), Prop(n, o, "Name")),
            "LearningOutcome" => Known(_outcomes) ?? Prop(n, o, "Code"),
            "CourseInstructor" => CourseInstructorName(l.EntityId, n, o),
            "Backup" => l.EntityId,
            "AiApiKey" => Prop(n, o, "Label"),
            _ => null,
        };
        if (name == null && !string.IsNullOrEmpty(l.EntityId) && l.Entity is "User" or "Course" or "Exam" or "Department" or "AcademicTerm")
            name = "silinmiş kayıt";
        return name;
    }

    private string? CourseInstructorName(string? entityId, JsonElement? n, JsonElement? o)
    {
        if (entityId?.Split(':') is not [var c, var u]) return null;
        var course = ToInt(c) is { } ci && _courses.TryGetValue(ci, out var cn) ? cn : Prop(n, o, "Code");
        var user = ToInt(u) is { } ui && _users.TryGetValue(ui, out var un) ? un : Prop(n, o, "Email");
        return Join(course, user, " · ");
    }

    // ------------------------------------------------------------------ ayrıntı satırları

    private List<AuditDetailDto> Details(AuditLog l, JsonElement? o, JsonElement? n)
    {
        var rows = new List<AuditDetailDto>();
        // Nesne değilse (dizi ya da metin): tek satır
        if (o is not { ValueKind: JsonValueKind.Object } && n is not { ValueKind: JsonValueKind.Object })
        {
            if (o == null && n == null) return rows;
            var label = l.Action is "GradesChanged" or "GradesUndone" ? "Değişiklikler" : l.Action == "ProjectScoresChanged" ? "Not bileşeni" : "Değer";
            rows.Add(new AuditDetailDto(label, Format("", o), Format("", n)));
            return rows;
        }
        var keys = new List<string>();
        foreach (var doc in new[] { n, o })
            if (doc is { ValueKind: JsonValueKind.Object } d)
                foreach (var p in d.EnumerateObject())
                    if (!keys.Contains(p.Name) && !Hidden.Contains(p.Name)) keys.Add(p.Name);
        foreach (var k in keys)
        {
            var ov = o is { ValueKind: JsonValueKind.Object } od && od.TryGetProperty(k, out var a) ? Format(k, a) : null;
            var nv = n is { ValueKind: JsonValueKind.Object } nd && nd.TryGetProperty(k, out var b) ? Format(k, b) : null;
            if (ov == null && nv == null) continue;
            // AiSourced cevap anahtarında evet/hayır, çıktı eşleştirmesinde sayıdır
            var label = k == "AiSourced" && l.Action == "OutcomeMappingSaved" ? "Yapay zekâ önerisiyle eşleştirilen" : Label(k);
            rows.Add(new AuditDetailDto(label, ov, nv));
        }
        return rows;
    }

    private static readonly HashSet<string> Hidden = new() { "Id", "UndoneBatchId" };

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["AcademicYear"] = "Akademik yıl", ["Year"] = "Akademik yıl", ["Semester"] = "Dönem", ["CurriculumSemester"] = "Yarıyıl",
        ["Code"] = "Kod", ["Codes"] = "Kodlar", ["Name"] = "Ad", ["FullName"] = "Ad soyad", ["Title"] = "Unvan", ["Email"] = "E-posta",
        ["StaffNo"] = "Personel no", ["Role"] = "Rol", ["IsActive"] = "Durum", ["Status"] = "Durum", ["MustChangePassword"] = "İlk girişte şifre değiştirmeli",
        ["DepartmentId"] = "Bölüm", ["Department"] = "Bölüm", ["HeadUserId"] = "Bölüm başkanı", ["UserId"] = "Kişi",
        ["CourseId"] = "Ders", ["CourseIds"] = "Dersler", ["Courses"] = "Dersler", ["ExamId"] = "Sınav", ["Responsible"] = "Sorumlu öğretim elemanı",
        ["Students"] = "Öğrenci sayısı", ["QuestionCount"] = "Soru sayısı", ["BookletCount"] = "Kitapçık sayısı", ["Keys"] = "Cevap anahtarı",
        ["AiSourced"] = "Yapay zekâ ile çıkarıldı", ["Approved"] = "Onaylandı", ["Links"] = "Eşleştirilen soru–çıktı sayısı",
        ["Outcomes"] = "Öğrenme çıktıları", ["Changes"] = "Değişiklikler", ["BolognaUrl"] = "Bologna adresi", ["ClassLevel"] = "Sınıf",
        ["EducationType"] = "Öğretim türü", ["MakeupRule"] = "Bütünleme kuralı", ["OutcomeThreshold"] = "Çıktı başarı eşiği (%)",
        ["Description"] = "Açıklama", ["Version"] = "Sürüm", ["Model"] = "Yapay zekâ modeli", ["ModelVersion"] = "Model sürümü",
        ["AiEnabled"] = "Yapay zekâ", ["Opened"] = "Açılan dersler", ["Accepted"] = "Kabul edilen", ["Rejected"] = "Reddedilen",
        ["Problem"] = "Sorun", ["Action"] = "Yapılacak iş", ["Hint"] = "Anahtarın son karakterleri", ["Label"] = "Ad", ["Dosya"] = "Dosya",
        ["Kaynak"] = "Kaynak", ["OncekiHal"] = "Önceki hâlin yedeği", ["Parent"] = "Ana sınav", ["ParentWeight"] = "Ana sınavdaki payı (%)",
        ["FromCatalog"] = "Katalogdan", ["KeptEdited"] = "Korunan (elle düzenlenmiş) dersler", ["OutcomeFailures"] = "Çıktısı okunamayan dersler",
        ["InstructorText"] = "Öğretim elemanının metni", ["weights"] = "Ağırlıklar", ["Student"] = "Öğrenci", ["Field"] = "Alan",
        ["From"] = "Eski", ["To"] = "Yeni", ["OldValue"] = "Eski", ["NewValue"] = "Yeni", ["Booklet"] = "Kitapçık", ["Answers"] = "Cevaplar",
        ["Order"] = "Model sırası", ["RetryDelaySeconds"] = "Hata sonrası bekleme (sn)",
        ["Report"] = "Rapor", ["Format"] = "Biçim", ["Rows"] = "Satır sayısı", ["FromDate"] = "Başlangıç tarihi", ["ToDate"] = "Bitiş tarihi",
        ["UserFilter"] = "Kullanıcı süzgeci", ["ActionFilter"] = "İşlem süzgeci", ["Type"] = "Tür", ["Method"] = "Yöntem", ["ClassListFile"] = "Sınıf listesi dosyası",
        ["OpticalFile"] = "Optik dosyası", ["ClassListStudents"] = "Sınıf listesindeki öğrenci", ["OpticalStudents"] = "Optik dosyadaki öğrenci", ["Matched"] = "Eşleşen öğrenci",
        ["Unmatched"] = "Eşleşmeyen öğrenci", ["Absent"] = "Sınava girmeyen", ["Manual"] = "Elle ya da onayla eşleşen", ["ChangedStudents"] = "Değişen öğrenci sayısı",
        ["ChangedFields"] = "Değişen alan sayısı", ["CompletedStep"] = "Tamamlanan adım", ["StudentCount"] = "Öğrenci sayısı", ["Sequence"] = "Sıra", ["ParentType"] = "Bağlı olduğu sınav",
        ["IntervalHours"] = "Sıklık (saat)", ["Time"] = "Saat", ["RetentionDays"] = "Saklama (gün)",
        // Bologna toplu aktarımı
        ["Birimler"] = "Birimler", ["Adres"] = "Adres", ["NewFaculties"] = "Yeni birim", ["NewDepartments"] = "Yeni bölüm",
        ["UpdatedDepartments"] = "Güncellenen bölüm", ["Dersler"] = "Katalog dersi", ["SilinenDersler"] = "Silinen ders",
        ["SaklananDersler"] = "Saklanan ders", ["PasifBolumler"] = "Pasife alınan bölüm", ["AktarilmayanBolumler"] = "Aktarılmayan bölüm",
        ["OnaydanSonraYazilanDersler"] = "Onaydan sonra çıktısı yazılan ders", ["OnaydanSonraYazilanCiktilar"] = "Onaydan sonra yazılan çıktı",
    };

    private static string Label(string key) => Labels.TryGetValue(key, out var v) ? v : key;

    private string? Format(string key, JsonElement? e) => e is { } v ? Format(key, v) : null;

    private string Format(string key, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined: return "—";
            case JsonValueKind.True: return key == "IsActive" ? "Aktif" : key == "AiEnabled" ? "Açık" : "Evet";
            case JsonValueKind.False: return key == "IsActive" ? "Pasif" : key == "AiEnabled" ? "Kapalı" : "Hayır";
            case JsonValueKind.Number:
                if (v.TryGetInt32(out var i) && RefName(key, i) is { } r) return r;
                return (Value(key, v.GetRawText()) ?? v.GetRawText()).Replace('.', ',');
            case JsonValueKind.String:
                return Value(key, v.GetString()) ?? "";
            case JsonValueKind.Array:
            {
                var items = v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Line(x) : Format(Singular(key), x))
                    .Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                if (items.Count == 0) return "—";
                return items.Any(x => x.Contains(':')) ? string.Join("\n", items) : string.Join(", ", items);
            }
            case JsonValueKind.Object: return Line(v);
            default: return v.GetRawText();
        }
    }

    /// <summary>Dizi elemanının anahtarı (Responsible: [5] → kişi adı).</summary>
    private static string Singular(string key) => key switch { "Responsible" => "UserId", "CourseIds" => "CourseId", _ => key };

    /// <summary>Bir nesneyi tek satıra yazar: not değişikliği "251100003 · öğrenciye özel bonus: 5 → 9", anahtar "A kitapçığı: A,B,C".</summary>
    private string Line(JsonElement o)
    {
        string? S(string k) => o.TryGetProperty(k, out var x) && x.ValueKind != JsonValueKind.Null ? (x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText()) : null;
        var field = S("Field");
        if (field != null)
        {
            var who = S("Student") is { Length: > 0 } st ? st : "Tüm sınıf";
            var from = S("OldValue") ?? S("From");
            var to = S("NewValue") ?? S("To");
            return $"{who} · {GradeUndoLogic.Describe(field)}: {ShowGrade(field, from)} → {ShowGrade(field, to)}";
        }
        if (S("Booklet") is { } bk && S("Answers") is { } ans) return $"{bk} kitapçığı: {ans.Replace("*", "Tümü").Replace("-", "İptal")}";
        return string.Join(", ", o.EnumerateObject().Where(p => !Hidden.Contains(p.Name)).Select(p => $"{Label(p.Name)}: {Format(p.Name, p.Value)}"));
    }

    private static string ShowGrade(string field, string? v)
    {
        if (string.IsNullOrEmpty(v)) return "boş";
        if (field == "Absent") return v is "true" or "True" ? "girmedi" : v is "false" or "False" ? "girdi" : v;
        return ProjectText(v.Replace('.', ','));
    }

    /// <summary>Kayıt numarasını ada çevirir (kişi, ders, sınav, bölüm).</summary>
    private string? RefName(string key, int id) => key switch
    {
        "UserId" or "HeadUserId" => _users.TryGetValue(id, out var u) ? u : $"silinmiş kullanıcı",
        "CourseId" => _courses.TryGetValue(id, out var c) ? c : "silinmiş ders",
        "ExamId" => _exams.TryGetValue(id, out var e) ? e : "silinmiş sınav",
        "DepartmentId" => _depts.TryGetValue(id, out var d) ? d : "silinmiş bölüm",
        _ => null,
    };

    /// <summary>Sabit değerlerin Türkçesi (dönem, rol, durum, bütünleme kuralı).</summary>
    private static string? Value(string key, string? v)
    {
        if (v == null) return null;
        v = v.Trim('"');
        return key switch
        {
            "Semester" => v switch { "Guz" or "0" => "Güz", "Bahar" or "1" => "Bahar", "Yaz" or "2" => "Yaz", _ => v },
            "Role" => v switch
            {
                "Dean" or "0" => "Dekanlık Yönetimi", "Instructor" or "2" => "Öğretim Elemanı", "DepartmentHead" or "3" => "Bölüm Başkanı",
                "Assistant" or "4" => "Asistan", "Responsible" => "Sorumlu", _ => v,
            },
            "Status" => v switch
            {
                "Open" or "0" => "Açık", "Closed" or "1" => "Kapalı", "Archived" or "2" => "Arşivlendi",
                "Accepted" => "Kabul edildi", "Rejected" => "Reddedildi", "Edited" => "Düzenlenerek kabul edildi", "Pending" => "Bekliyor",
                "Draft" => "Taslak", "Submitted" => "Gönderildi", "RevisionRequested" => "Revizyon istendi", _ => v,   // [RAPOR]
            },
            "MakeupRule" => v switch { "MakeupReplacesFinal" or "0" => "Bütünleme esas alınır", "HigherOfBoth" or "1" => "Yüksek olan alınır", _ => v },
            "Method" => v switch { "0" or "MultipleChoice" => "Çoktan seçmeli (optik)", "1" or "OpenEnded" => "Açık uçlu", "2" or "Mixed" => "Karma", _ => v },
            "Type" or "ParentType" => v switch
            {
                "0" or "Vize" => "Vize", "1" or "Final" => "Final", "2" or "Butunleme" => "Bütünleme", "3" or "Proje" => "Proje", "4" or "Odev" => "Ödev",
                "5" or "Uygulama" => "Uygulama", "6" or "KisaSinav" => "Kısa sınav", _ => v,
            },
            "Parent" => v switch { "Vize" => "Vize", "Final" => "Final", "Butunleme" => "Bütünleme", _ => v },
            _ => ProjectText(v),
        };
    }

    /// <summary>Eski kayıtlardaki proje yöntemi adlarını Türkçeye çevirir ("AddOnTop" → "sınava ek").</summary>
    private static string ProjectText(string v) => v.Replace("AddOnTop", "sınava ek").Replace("Include", "sınava dahil");

    // ------------------------------------------------------------------ asistanlar

    private static void CollectRefs(JsonElement e, Action<string, int?> need)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    var kind = p.Name switch
                    {
                        "UserId" or "HeadUserId" or "Responsible" => "User", "CourseId" or "CourseIds" => "Course",
                        "ExamId" => "Exam", "DepartmentId" => "Department", _ => null,
                    };
                    if (kind != null)
                    {
                        if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var i)) need(kind, i);
                        else if (p.Value.ValueKind == JsonValueKind.Array)
                            foreach (var x in p.Value.EnumerateArray()) if (x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var j)) need(kind, j);
                    }
                    else CollectRefs(p.Value, need);
                }
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) CollectRefs(x, need);
                break;
        }
    }

    private static JsonElement? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        try { return JsonDocument.Parse(s).RootElement.Clone(); }
        catch (JsonException) { return JsonDocument.Parse(JsonSerializer.Serialize(s)).RootElement.Clone(); }
    }

    private static int? ToInt(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    private static string? Raw(JsonElement? a, JsonElement? b, string key)
    {
        foreach (var d in new[] { a, b })
            if (d is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null)
                return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        return null;
    }

    private static string? Prop(JsonElement? a, JsonElement? b, string key)
        => Raw(a, b, key) is { Length: > 0 } s ? s : null;

    private static string? Join(string? a, string? b, string sep = " ")
        => a == null ? b : b == null ? a : a + sep + b;
}
