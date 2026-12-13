namespace SinavDegerlendirme.Api.Domain;

// [ROLLER] Organizasyon (fakülte/bölüm), akademik dönem ve denetim kaydı varlıkları.

/// <summary>Dersi veren kullanıcının dersteki rolü.</summary>
public enum CourseRole { Responsible = 0, Assistant = 1 }

public enum TermStatus { Open = 0, Closed = 1, Archived = 2 }

public class Faculty
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>[YONETIM] Pasif fakültede yeni bölüm açılmaz; veriler korunur.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>[YONETIM] Yapay zekâ bu fakültede açık mı (sistem genelinde kapalıysa yine kapalıdır).</summary>
    public bool AiEnabled { get; set; } = true;
    /// <summary>[YONETIM] Bologna Birimler sayfasından en son aktarıldığı zaman.</summary>
    public DateTime? BolognaSyncedAt { get; set; }
    public List<Department> Departments { get; set; } = new();
}

public class Department
{
    public int Id { get; set; }
    public int FacultyId { get; set; }
    public Faculty Faculty { get; set; } = null!;
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>Bölüm başkanı (kullanıcı). Atandığında kullanıcının rolü DepartmentHead olur.</summary>
    public int? HeadUserId { get; set; }
    /// <summary>Bologna "Dersler" sayfasının adresi; ders kataloğu buradan çekilir.</summary>
    public string? BolognaUrl { get; set; }
    /// <summary>Pasif bölümde yeni ders açılamaz; mevcut dersler, raporlar ve kullanıcılar korunur.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>[YONETIM] Yapay zekâ bu bölümde açık mı.</summary>
    public bool AiEnabled { get; set; } = true;
    /// <summary>[YONETIM] Bologna program türü (Lisans, Önlisans, Lisans (İngilizce)…) ve son aktarım zamanı.</summary>
    public string? ProgramType { get; set; }
    public DateTime? BolognaSyncedAt { get; set; }
}

/// <summary>[ROLLER] Bologna sayfasından çekilen bölüm ders kataloğu (kod, ad, dönem, AKTS, tür, koordinatör).</summary>
public class DepartmentCatalogCourse
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int CurriculumSemester { get; set; }
    public double Ects { get; set; }
    /// <summary>"Zorunlu" ya da "Seçmeli".</summary>
    public string CourseType { get; set; } = "";
    public string Coordinator { get; set; } = "";
    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Bologna'daki ders ayrıntısı kimliği (Dersler sayfasındaki sDgetir('…') değeri); çıktılar bununla çekilir.</summary>
    public string? BolognaId { get; set; }
    /// <summary>Bölüm başkanı elle düzenlediyse true: yeniden aktarımda (üzerine yaz seçilmedikçe) korunur.</summary>
    public bool IsEdited { get; set; }
    /// <summary>
    /// 13.12.2026: Ders açık mı. Kapalı ders dönem için açılamaz, "açılmamış ders" listesinde yalnızca "Kapalı dersler" seçilince görünür.
    /// Bölüm başkanı "Dersleri Güncelle" sayfasından açar/kapatır.
    /// </summary>
    public bool IsActive { get; set; } = true;
    /// <summary>Son Bologna aktarımında Bologna'da bulunamadı (silinmez; başkan kapatıp kapatmamaya karar verir).</summary>
    public bool MissingFromBologna { get; set; }
    public List<DepartmentCatalogOutcome> Outcomes { get; set; } = new();
}

/// <summary>[ROLLER] Katalogdaki dersin Bologna ders öğrenim çıktısı (D.Ö.Ç.1 …).</summary>
public class DepartmentCatalogOutcome
{
    public int Id { get; set; }
    public int CatalogCourseId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Bologna'daki "Katkısı" (İyi, Çok İyi …); boş olabilir.</summary>
    public string Contribution { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>İlişkili program çıktısı numaraları, virgülle ("1,2,10"); Bologna'daki DÖÇ-PÇ ilişki tablosundan.</summary>
    public string? ProgramOutcomes { get; set; }
}

/// <summary>Bölümün (programın) program çıktısı; Bologna "Program Çıktıları" sayfasından, her aktarımda yenilenir.</summary>
public class DepartmentProgramOutcome
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public int No { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>
/// Akademik dönem: yıl ("2026-2027") + yarıyıl + bölüm. Her bölüm için ayrı kayıt; kaydı olmayan dönem varsayılan olarak AÇIKTIR.
/// Kapalı/arşivli dönemde o bölümün sınav yazma işlemleri engellenir.
/// </summary>
public class AcademicTerm
{
    public int Id { get; set; }
    public string Year { get; set; } = "";
    public Semester Semester { get; set; } = Semester.Guz;
    public int? DepartmentId { get; set; }
    public TermStatus Status { get; set; } = TermStatus.Open;
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

/// <summary>Denetim kaydı: kim, ne zaman, neyi, eski/yeni değer, gerekçe. DepartmentId bölüm başkanının kapsam süzgeci içindir.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
    public string? Ip { get; set; }
    public int? DepartmentId { get; set; }
    /// <summary>Kaydın ilgili olduğu fakülte (bölümden, fakülte/bölüm/kullanıcı kaydından ya da işlemi yapandan). Dekan kapsamı buna bakar;
    /// sistem çapındaki kayıtlarda (YZ anahtarı, model sırası, genel ayarlar) boştur ve yalnızca yönetim panelinde görünür.</summary>
    public int? FacultyId { get; set; }
    /// <summary>[KAYIT] Kaydın ilgili olduğu ders (öğretim elemanı kapsamı ve ders süzgeci için).</summary>
    public int? CourseId { get; set; }
    /// <summary>[YONETIM] İşlemi yapanın rolü (o anki), tarayıcı bilgisi ve istek adresi.</summary>
    public string? UserRole { get; set; }
    public string? UserAgent { get; set; }
    public string? RequestPath { get; set; }
}
