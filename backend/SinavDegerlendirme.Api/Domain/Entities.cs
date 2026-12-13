namespace SinavDegerlendirme.Api.Domain;

// ---------------------------------------------------------------------------
// Kullanıcılar ve yetki
// ---------------------------------------------------------------------------

public enum UserRole
{
    Dean = 0,             // Dekanlık Yönetimi: dönem, bölüm, optik/not/yapay zekâ ayarları, raporlar. Dersi varsa Ders Panosu da görünür.
    Instructor = 2,       // Öğretim Elemanı: kendi dersleri (sorumlu)
    DepartmentHead = 3,   // Bölüm Başkanı: Bölüm Yönetimi (dersler, atamalar, hesaplar, Bologna), Bölüm Raporları, varsa Ders Panosu
    Assistant = 4         // Asistan: yalnızca kendisine atanmış dersler (sorumlu ile aynı işlemler)
}

public class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string StaffNo { get; set; } = "";
    /// <summary>Akademik unvan (örn. "Dr. Öğr. Üyesi"). Raporlarda adın önüne yazılır.</summary>
    public string Title { get; set; } = "";
    /// <summary>Ekranda gösterilen ad: unvan + ad soyad ("Prof. Dr. Emre Toplu"). Veritabanına yazılmaz.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? FullName : $"{Title.Trim()} {FullName}";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Instructor;
    public bool MustChangePassword { get; set; } = true;
    /// <summary>
    /// Yöneticinin ürettiği geçici şifre (DataProtection ile şifreli). Kullanıcı şifresini değiştirene kadar bölüm başkanı
    /// "Şifre bekliyor" etiketinden yeniden görebilir; şifre değişince silinir.
    /// </summary>
    public string? TempPasswordProtected { get; set; }
    /// <summary>[SIFRE] Geçici şifrenin son geçerlilik zamanı (UTC). Null: süresiz (ilk kurulum hesapları).</summary>
    public DateTime? TempPasswordExpiresAt { get; set; }
    /// <summary>[SIFRE] Bu zamandan önce açılmış oturumlar geçersizdir (şifre sıfırlama/değiştirme). Null: kısıt yok.</summary>
    public DateTime? SessionsValidAfter { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>[YONETIM] Art arda hatalı giriş sayısı; şifre politikasındaki eşiğe ulaşınca hesap kilitlenir.</summary>
    public int FailedLoginCount { get; set; }
    /// <summary>[YONETIM] Hesabın kilitlendiği an (null: kilitli değil). Kilidi yalnızca sistem yöneticisi açar.</summary>
    public DateTime? LockedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>[ROLLER] Kullanıcının bölümü / fakültesi (Bölüm Başkanı ve fakülte kapsamı için).</summary>
    public int? DepartmentId { get; set; }
    public int? FacultyId { get; set; }

    public List<CourseInstructor> Courses { get; set; } = new();
}

public enum ResetStatus { Pending = 0, Approved = 1, Rejected = 2 }

public class PasswordResetRequest
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public ResetStatus Status { get; set; } = ResetStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
}

// ---------------------------------------------------------------------------
// Dersler
// ---------------------------------------------------------------------------

public enum Semester { Guz = 0, Bahar = 1, Yaz = 2 }

public class Course
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string AcademicYear { get; set; } = "";   // örn. "2026-2027"
    public Semester Semester { get; set; } = Semester.Guz;
    public string Department { get; set; } = "";     // örn. "Bilgisayar Mühendisliği"
    public string EducationType { get; set; } = "";  // örn. "Normal Öğretim / İkinci Öğretim"
    public string ClassLevel { get; set; } = "";     // örn. "1"
    /// <summary>[ROLLER] Bölüm kaydı (nullable). Department metni geriye uyum için kalır ve bölüm adıyla eşitlenir.</summary>
    public int? DepartmentId { get; set; }
    // [YZ] Bologna'dan dolan ders bilgisi (yoksa null) ve derse özel çıktı başarı eşiği (null = sistem varsayılanı)
    public double? Credit { get; set; }
    public double? Ects { get; set; }
    public int? CurriculumSemester { get; set; }
    public double? OutcomeThreshold { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // [RAPOR] Dönem değerlendirmesi raporunun gönderim akışı. Sınav raporlarının hepsi gönderildikten sonra gönderilebilir;
    // gönderilmeden bölüm başkanlığı/dekanlık dönem notlarını ve dönem raporunu görmez (bkz. Logic/ReportFlow.cs).
    public ReportStatus TermReportStatus { get; set; } = ReportStatus.Draft;
    public DateTime? TermReportSubmittedAt { get; set; }
    public int? TermReportSubmittedByUserId { get; set; }
    public string? TermReportReviewNote { get; set; }
    public DateTime? TermReportReviewedAt { get; set; }
    public int? TermReportReviewedByUserId { get; set; }

    public List<CourseInstructor> Instructors { get; set; } = new();
    public List<Exam> Exams { get; set; } = new();
}

/// <summary>Ders erişim kuralının kaynağı: öğretim üyesi sadece burada kayıtlı olduğu derse erişir.</summary>
public class CourseInstructor
{
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    /// <summary>[ROLLER] 0 = Sorumlu, 1 = Asistan.</summary>
    public CourseRole Role { get; set; } = CourseRole.Responsible;
    public int? AssignedByUserId { get; set; }
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
}

// ---------------------------------------------------------------------------
// Sınavlar
// ---------------------------------------------------------------------------

// [SINAV] Sınav bileşenleri: Vize/Final/Bütünleme bir derste tek kalır; Proje/Ödev/Uygulama/Kısa sınav birden fazla olabilir.
public enum ExamType { Vize = 0, Final = 1, Butunleme = 2, Proje = 3, Odev = 4, Uygulama = 5, KisaSinav = 6 }
// [SINAV] Karma: ilk K soru çoktan seçmeli (optikten), kalan sorular açık uçlu (elle puan).
public enum ExamMethod { MultipleChoice = 0, OpenEnded = 1, Mixed = 2 }
public enum ProjectMode { None = 0, AddOnTop = 1, Include = 2 }
public enum MatchStatus { None = 0, Exact = 1, Fuzzy = 2, Manual = 3 }

/// <summary>[RAPOR] Sınav raporunun bölüm başkanlığına gönderim durumu.</summary>
public enum ReportStatus { Draft = 0, Submitted = 1, RevisionRequested = 2 }

public class Exam
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public ExamType Type { get; set; }
    public ExamMethod Method { get; set; }

    /// <summary>Tamamlanan son adım (0 = hiçbiri, 5 = sınav girişi bitti).</summary>
    public int CompletedStep { get; set; }

    public double TotalPoints { get; set; } = 100;
    public int QuestionCount { get; set; }
    public int BookletCount { get; set; } = 1;

    /// <summary>
    /// Soru başına puanlar. Açık uçluda her soru için; karmada tüm sorular için (ilk K çoktan seçmeli);
    /// çoktan seçmelide boşsa puanlar eşit dağıtılır (TotalPoints / soru sayısı), doluysa soru başına puan [SINAV].
    /// </summary>
    public double[] QuestionPoints { get; set; } = Array.Empty<double>();

    // [SINAV] Bileşen adı ("Kısa Sınav 1"), aynı türden bileşenlerin sırası ve karma sınavda çoktan seçmeli soru sayısı (K).
    public string? Title { get; set; }
    public int Sequence { get; set; }
    /// <summary>
    /// [SINAV] Bileşenin (proje, ödev, uygulama, kısa sınav) bağlı olduğu ana sınav (Vize / Final / Bütünleme) ve o sınavın
    /// notunun yüzde kaçını oluşturduğu. Ana sınavlarda ve eski (bağımsız) bileşenlerde null. Bkz. <see cref="Logic.ComponentMix"/>.
    /// </summary>
    public ExamType? ParentType { get; set; }
    public double ParentWeight { get; set; }
    public int McQuestionCount { get; set; }
    /// <summary>[SINAV] Yükleme anında kullanılan optik şablonun anlık kopyası (JSON); yeniden hesaplama/ayrıştırmada bu kullanılır.</summary>
    public string? OpticalLayoutJson { get; set; }

    // Eski sürümden kalan tekli proje alanları (yalnızca veri taşıma için okunur).
    public ProjectMode ProjectMode { get; set; } = ProjectMode.None;
    public double ProjectWeight { get; set; }

    /// <summary>Herkese verilen ortak bonus. Öğrenciye özel bonus bunun üzerine eklenir.</summary>
    public double CommonBonus { get; set; }

    /// <summary>Sınav tarihi (henüz girilmiyor; raporda XX-XX-XXXX yazılır).</summary>
    public string? ExamDate { get; set; }

    public string? OpticalFileName { get; set; }
    public byte[]? OpticalFile { get; set; }
    public string? ClassListFileName { get; set; }
    public string? ExamTypeWarning { get; set; }

    /// <summary>
    /// Kitapçıklar arası soru karşılıkları (Sınav ile Otomatik Eşleştir'den): kitapçık → (ilk kitapçıktaki soru no → o kitapçıktaki soru no).
    /// Ör. {"B": {"1": 10, "2": 17}}. 5. adımda A'daki değişikliği diğer kitapçıklara yansıtmak ve rapordaki "Tümü" için kullanılır.
    /// </summary>
    public string? BookletLinksJson { get; set; }

    /// <summary>Yapay zekâ sınav analizi: genel değerlendirme (1–2 cümle). Öğretim üyesi düzenleyebilir; Excel'e de yazılır.</summary>
    public string? AiSummary { get; set; }
    /// <summary>Yapay zekâ sınav analizi: en düşük oranda cevaplanan sorulara göre iyileştirme (1–2 cümle).</summary>
    public string? AiAction { get; set; }
    /// <summary>Analizin oluşturulduğu an. Sınav sonradan değişirse (UpdatedAt daha yeni) arayüz "güncel değil" uyarısı verir.</summary>
    public DateTime? AiGeneratedAt { get; set; }
    public bool AiEdited { get; set; }
    /// <summary>[YZ] Genel değerlendirme: beş bölümün JSON'u (genelBasari, zorlanilanKonular, basariliCiktilar, eksikKazanimlar, iyilestirmeOnerileri). Yoksa AiSummary/AiAction kullanılır.</summary>
    public string? EvaluationJson { get; set; }
    /// <summary>"ai" | "ai_edited" | "manual"</summary>
    public string? EvaluationSource { get; set; }
    // [YZ] Cevap anahtarı onayı: YZ kaynaklı anahtar onaylanmadan 3. adıma geçilemez (elle girilen anahtar kaydedilince onaylı sayılır).
    public bool AnswerKeyAiSourced { get; set; }
    public DateTime? AnswerKeyApprovedAt { get; set; }
    public int? AnswerKeyApprovedBy { get; set; }
    // [YZ] Öğretim üyesinin kendi değerlendirmesi (raporda ve Excel'de gösterilir)
    public string? InstructorEvaluation { get; set; }
    /// <summary>Analizi üreten model (ör. "Gemini 3.6 Flash").</summary>
    public string? AiModel { get; set; }

    public Dictionary<string, Dictionary<int, int>> GetBookletLinks()
    {
        if (string.IsNullOrWhiteSpace(BookletLinksJson)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, int>>>(BookletLinksJson) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    public void SetBookletLinks(Dictionary<string, Dictionary<int, int>>? links) =>
        BookletLinksJson = links == null || links.All(l => l.Value.Count == 0) ? null : System.Text.Json.JsonSerializer.Serialize(links);

    /// <summary>
    /// Kitapçıklar arası şık karşılıkları: kitapçık → (o kitapçıktaki soru no → şık eşlemesi). Eşleme, o kitapçığın şıklarının
    /// sırasıyla ilk kitapçıktaki harfleridir ("CADB": bu kitapçığın A şıkkı ilk kitapçığın C şıkkı …; bilinmeyen "?").
    /// Yalnızca harf saklanır, soru ya da şık metni saklanmaz. Raporun "Tümü" şık dağılımında kullanılır.
    /// </summary>
    public string? BookletOptionMapsJson { get; set; }

    /// <summary>
    /// [YZ] Son "Sınav ile Otomatik Eşleştir" sonucu (JSON, <c>SavedAutoMatchDto</c>): soru no → çıktı kodları, gerekçe, model, zaman.
    /// Soru metni içermez. Yapay zekâ bir kez çalıştıysa sonuç kaybolmasın diye istek biter bitmez yazılır; 5. adım kaydedilince
    /// Applied = true olur. Dosya yeniden yüklenince silinir.
    /// </summary>
    public string? AutoMatchResultJson { get; set; }

    public Dictionary<string, Dictionary<int, string>> GetBookletOptionMaps()
    {
        if (string.IsNullOrWhiteSpace(BookletOptionMapsJson)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, string>>>(BookletOptionMapsJson) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    public void SetBookletOptionMaps(Dictionary<string, Dictionary<int, string>>? maps) =>
        BookletOptionMapsJson = maps == null || maps.All(l => l.Value.Count == 0) ? null : System.Text.Json.JsonSerializer.Serialize(maps);

    // [RAPOR] Gönderim akışı: Taslak sınav raporu bölüm başkanı/dekanlık tarafından görülmez (bkz. Logic/ReportFlow.cs).
    public ReportStatus ReportStatus { get; set; } = ReportStatus.Draft;
    public DateTime? ReportSubmittedAt { get; set; }
    public int? ReportSubmittedByUserId { get; set; }
    public string? ReportReviewNote { get; set; }
    public DateTime? ReportReviewedAt { get; set; }
    public int? ReportReviewedByUserId { get; set; }
    // [RAPOR] Örnek kâğıt sayıları (yüksek / orta / düşük başarı grubundan, 0-5). 0 olan grup raporda gösterilmez.
    public int ReportExemplarHigh { get; set; } = 1;
    public int ReportExemplarMid { get; set; } = 1;
    public int ReportExemplarLow { get; set; } = 1;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<AnswerKey> AnswerKeys { get; set; } = new();
    public List<OpticalRecord> OpticalRecords { get; set; } = new();
    public List<ExamResult> Results { get; set; } = new();
    public List<QuestionOutcome> QuestionOutcomes { get; set; } = new();
    public List<ExamProject> Projects { get; set; } = new();
}

/// <summary>
/// Sınava eklenen bir proje notu. Birden fazla olabilir; her birinin yöntemi ve etkisi ayrıdır.
/// Pasif proje hesaba katılmaz; sınav girişi tamamlanırken pasif projeler silinir.
/// </summary>
public class ExamProject
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string Name { get; set; } = "";
    public ProjectMode Mode { get; set; } = ProjectMode.AddOnTop;
    public double Weight { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Bileşen türü: Proje, Ödev, Uygulama ya da Kısa Sınav (hepsi aynı biçimde: öğrenci no, ad soyad, not).</summary>
    public ExamType Kind { get; set; } = ExamType.Proje;
    /// <summary>Öğrenci no → proje notu (100 üzerinden), JSON olarak saklanır.</summary>
    public string ScoresJson { get; set; } = "{}";

    public Dictionary<string, double> GetScores()
        => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(ScoresJson) ?? new();

    public void SetScores(Dictionary<string, double> scores)
        => ScoresJson = System.Text.Json.JsonSerializer.Serialize(scores);
}

public class AnswerKey
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string Booklet { get; set; } = "A";

    /// <summary>
    /// Her soru için doğru kabul edilen şıklar: "A", iptal sorularda "AC" gibi birden fazla,
    /// herkese doğru sayılacaksa "*". Boş ("") = henüz girilmedi.
    /// </summary>
    public string[] Answers { get; set; } = Array.Empty<string>();
}

/// <summary>Optik dosyadaki bir öğrenci satırı (cevap anahtarı satırları da IsAnswerKey ile tutulur).</summary>
public class OpticalRecord
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public int LineNo { get; set; }
    public string StudentNoRaw { get; set; } = "";
    public string NameRaw { get; set; } = "";
    public string ExamTypeCode { get; set; } = "";
    public string Booklet { get; set; } = "";
    public string Answers { get; set; } = "";
    public bool IsAnswerKey { get; set; }
}

/// <summary>Bir öğrencinin bir sınavdaki sonucu. Sınıf listesindeki her öğrenci için bir satır.</summary>
public class ExamResult
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string StudentNo { get; set; } = "";
    public string FullName { get; set; } = "";

    public int? OpticalRecordId { get; set; }
    public MatchStatus MatchStatus { get; set; } = MatchStatus.None;
    public bool Absent { get; set; } = true;

    public int Correct { get; set; }
    public int Wrong { get; set; }
    public int Blank { get; set; }

    public double RawScore { get; set; }
    /// <summary>[SINAV] Karma sınavda çoktan seçmeli kısmın puanı (otomatik).</summary>
    public double McScore { get; set; }
    public double? ManualScore { get; set; }
    public string? ManualNote { get; set; }
    /// <summary>Öğrenciye özel bonus (ortak bonusa ek olarak). Negatif olabilir.</summary>
    public double Bonus { get; set; }
    public double? ProjectScore { get; set; } // eski sürüm alanı
    public double FinalScore { get; set; }

    /// <summary>Açık uçlu sınavlarda soru-soru verilen puanlar.</summary>
    public double[] QuestionScores { get; set; } = Array.Empty<double>();
}

// ---------------------------------------------------------------------------
// Öğrenme çıktıları
// ---------------------------------------------------------------------------

/// <summary>Ders koduna bağlıdır; böylece sonraki dönemlerde aynı ders için hazır gelir.</summary>
public class LearningOutcome
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    // [YZ] Sürümleme: açıklaması değişen çıktı yerinde güncellenmez; eski kayıt pasif olur, yeni sürüm eklenir.
    // Eski sınavların soru bağlantıları eski kayda bağlı kalır (eski raporlar bozulmaz).
    public int Version { get; set; } = 1;
    public DateTime ValidFrom { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
}

/// <summary>Soru ↔ öğrenme çıktısı. Kitapçıklarda soru sırası farklı olabildiği için her kitapçık ayrı eşleştirilir.</summary>
public class QuestionOutcome
{
    public int ExamId { get; set; }
    /// <summary>Kitapçık harfi (A–D). Açık uçlu sınavlarda ve tek kitapçıkta "A".</summary>
    public string Booklet { get; set; } = "A";
    public int QuestionNo { get; set; }
    public int LearningOutcomeId { get; set; }
    public LearningOutcome LearningOutcome { get; set; } = null!;

    // [YZ] Öncelik (1 en çok eşleşen, 2 ikinci, 3 diğer); ilişki türü geriye uyum için öncelikten türetilir (1 → Birincil),
    // ağırlık öncelikten hesaplanır (OutcomeWeights.FromPriorities, bir sorunun çıktı ağırlıkları toplamı 1); gerekçe ve kaynak/onay bilgisi
    public int Priority { get; set; } = 1;
    public OutcomeRelation Relation { get; set; } = OutcomeRelation.Primary;
    public double Weight { get; set; } = 1;
    public string Rationale { get; set; } = "";
    /// <summary>[YZ] Yapay zekâ önerisinin güveni (0-100); elle eşleştirmede null.</summary>
    public int? AiConfidence { get; set; }
    public LinkSource Source { get; set; } = LinkSource.Manual;
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
}

public class BolognaOutcome
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

// ---------------------------------------------------------------------------
// Sistem ayarları
// ---------------------------------------------------------------------------

public class GradingScheme
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; }
    public List<GradeRange> Ranges { get; set; } = new();
}

public class GradeRange
{
    public int Id { get; set; }
    public int GradingSchemeId { get; set; }
    public string Letter { get; set; } = "";
    public int Min { get; set; }
    public int Max { get; set; }
    public string Description { get; set; } = "";
    public double Coefficient { get; set; }
}

public enum MakeupRule
{
    MakeupReplacesFinal = 0, // Bütünleme esas alınır (varsayılan)
    HigherOfBoth = 1         // Final ve bütünlemeden yüksek olan alınır
}

/// <summary>Tek satırlık ayar tablosu (Id = 1).</summary>
public class SystemSettings
{
    public int Id { get; set; } = 1;
    public double MidtermWeight { get; set; } = 40;
    public double FinalWeight { get; set; } = 60;
    public MakeupRule MakeupRule { get; set; } = MakeupRule.MakeupReplacesFinal;
    // [YZ] Öğrenme çıktısı başarı eşiği (%); dersin kendi eşiği varsa o kullanılır
    public double OutcomeThreshold { get; set; } = 60;
    // [YZ] Yapay zekâ özellikleri açık mı (kapalıysa YZ uçları 409 AI_DISABLED döner)
    public bool AiEnabled { get; set; } = true;
    // [YZ] Hata sonrası aynı modeli yeniden denemeden önce bekleme (sn, 0–60)
    public int AiRetryDelaySeconds { get; set; } = 8;
    // [KABUL] Otomatik yedek: kaç saatte bir (6, 12, 24, 48, 168) ve hangi saatte (Türkiye saati, "SS:dd"); kaç gün saklanır
    public int BackupIntervalHours { get; set; } = 24;
    public string BackupTime { get; set; } = "02:30";
    /// <summary>[YONETIM] Bologna "Birimler" sayfası (fakülte ve bölümlerin listesi).</summary>
    public string BolognaUnitsUrl { get; set; } = "https://bologna.selcuk.edu.tr/tr/Birimler";
    public int BackupRetentionDays { get; set; } = 14;
    // [YONETIM] Şifre politikası (yönetim panelinden değişir)
    public int PasswordMinLength { get; set; } = 8;
    public int TempPasswordHours { get; set; } = 72;
    /// <summary>Art arda bu kadar hatalı girişte hesap kilitlenir (0: kilitleme kapalı).</summary>
    public int LockoutThreshold { get; set; } = 5;
    /// <summary>Yerleşik listeye ek yaygın şifreler (satır başına bir şifre).</summary>
    public string ExtraCommonPasswords { get; set; } = "";
    // [YONETIM] Bakım modu ve duyuru
    public bool MaintenanceMode { get; set; }
    public string MaintenanceMessage { get; set; } = "";
    public string Announcement { get; set; } = "";
}

/// <summary>Optik dosyasındaki alanların yerleri (1 tabanlı, başlangıç ve bitiş dahil).</summary>
public class OpticalLayout
{
    public int Id { get; set; }
    /// <summary>[YONETIM] Düzenin ait olduğu fakülte (null: eski genel kayıt; ilk açılışta varsayılan fakülteye bağlanır).</summary>
    public int? FacultyId { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; }

    public int StudentNoStart { get; set; } = 1;
    public int StudentNoEnd { get; set; } = 9;
    public int ExamTypePos { get; set; } = 10;
    public int NameStart { get; set; } = 11;
    public int NameEnd { get; set; } = 40;
    public int BookletPos { get; set; } = 41;
    public int AnswersStart { get; set; } = 42;

    public string AnswerKeyMarker { get; set; } = "CEVAPANAHTARI";
    public string MidtermCode { get; set; } = "V";
    public string FinalCode { get; set; } = "F";
    public string MakeupCode { get; set; } = "B";
    /// <summary>Ayar ekranındaki önizleme satırı (kullanıcının yapıştırdığı optik satırı); sınavın şablon kopyasına yazılmaz.</summary>
    public string? SampleLine { get; set; }
}
