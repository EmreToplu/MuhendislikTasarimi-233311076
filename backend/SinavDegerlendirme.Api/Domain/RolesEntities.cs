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
}
