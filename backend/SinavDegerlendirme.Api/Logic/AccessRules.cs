using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

// [ROLLER] Rol ve erişim kararları: veritabanına dokunmayan saf kurallar (birim testli).
// CourseAccessService, AdminController vb. gerekli olguları (rol, bölüm, ders rolü) yükleyip bu kurallara sorar.

/// <summary>Karar verilen (ya da hedef) kullanıcı: rol ve bölüm/fakülte bağı.</summary>
public readonly record struct Subject(UserRole Role, int UserId, int? DepartmentId, int? FacultyId);

/// <summary>Bir dersin kapsamı: bölümü, fakültesi ve kullanıcının dersteki rolü (dersle ilgisi yoksa null).</summary>
public readonly record struct CourseScope(int? DepartmentId, int? FacultyId, CourseRole? MyRole);

public static class AccessRules
{
    /// <summary>Dekanlık Yönetimi.</summary>
    public static bool IsDean(UserRole r) => r is UserRole.Dean;

    /// <summary>Derse atanabilen roller. Dekan ve bölüm başkanı da ders verebilir; asistan yalnızca asistan olarak atanır.</summary>
    public static bool CanTeach(UserRole r) => r is UserRole.Instructor or UserRole.Dean or UserRole.DepartmentHead or UserRole.Assistant;

    /// <summary>Sorumlu öğretim elemanı olarak atanabilen roller (asistan hesabı sorumlu olamaz).</summary>
    public static bool CanBeResponsible(UserRole r) => r is UserRole.Instructor or UserRole.Dean or UserRole.DepartmentHead;
    /// <summary><see cref="CanBeResponsible"/> rolleri (sorgularda).</summary>
    public static readonly UserRole[] ResponsibleRoles = { UserRole.Instructor, UserRole.Dean, UserRole.DepartmentHead };

    // ------------------------------------------------------------------ Ders erişimi

    /// <summary>Yazma (sınav girişi, puanlama, eşleştirme): yalnızca dersin sorumlusu ya da asistanı.</summary>
    public static bool CanWrite(Subject s, CourseScope c) => c.MyRole != null && CanTeach(s.Role);

    public static bool IsResponsible(Subject s, CourseScope c) => CanWrite(s, c) && c.MyRole == CourseRole.Responsible;

    /// <summary>
    /// Okuma (ders detayı, rapor, dönem, Excel): yazabilenler + kendi bölümünün dersleri için Bölüm Başkanı +
    /// kendi fakültesindeki dersler için Dekanlık (raporlama amaçlı).
    /// </summary>
    public static bool CanView(Subject s, CourseScope c)
    {
        if (CanWrite(s, c)) return true;
        if (s.Role == UserRole.DepartmentHead)
            return s.DepartmentId != null && s.DepartmentId == c.DepartmentId;
        if (IsDean(s.Role))
            return s.FacultyId != null && s.FacultyId == c.FacultyId;
        return false;
    }

    /// <summary>
    /// [ROLLER] 13.12.2026: Ders sayfası (sınav listesi, değerlendirme planı, çıktılar, dönem kesinleştirme geçmişi) yalnızca dersi
    /// verenlere ve fakültenin dekanlığına açıktır. Bölüm başkanı başkasının dersini açamaz; gönderilen sınav ve dönem raporlarını
    /// Bölüm Yönetimi'nin rapor sayfasından görür (rapor uçları CanView ile kalır).
    /// </summary>
    public static bool CanOpenCoursePage(Subject s, CourseScope c)
        => CanWrite(s, c) || (IsDean(s.Role) && s.FacultyId != null && s.FacultyId == c.FacultyId);

    /// <summary>Ders bilgilerini değiştirme / silme: yalnızca sorumlu (asistan değil).</summary>
    public static bool CanEditCourseInfo(Subject s, CourseScope c) => IsResponsible(s, c);

    /// <summary>
    /// Asistan atama / yetkisini kaldırma: dersin sorumlu öğretim elemanı ya da dersin bölümünün başkanı.
    /// Asistan (Assistant) başka asistan atayamaz.
    /// </summary>
    public static bool CanManageAssistants(Subject s, CourseScope c)
        => (s.Role == UserRole.DepartmentHead && s.DepartmentId != null && s.DepartmentId == c.DepartmentId)
           || IsResponsible(s, c);

    /// <summary>Bölüm başkanı yalnızca kendi bölümündeki derslere öğretim elemanı atayabilir.</summary>
    public static bool CanAssignInstructors(Subject s, int? courseDepartmentId)
        => s.Role == UserRole.DepartmentHead && s.DepartmentId != null && s.DepartmentId == courseDepartmentId;

    /// <summary>Hata varsa açıklaması, yoksa null.</summary>
    public static string? CheckAssistantAssignment(Subject actor, CourseScope course, Subject target, bool targetActive, CourseRole? targetCurrentRole)
    {
        if (!CanManageAssistants(actor, course))
            return "Derse asistanı dersin sorumlu öğretim elemanı ya da bölüm başkanı atar.";
        if (target.UserId == actor.UserId) return "Kendinizi asistan olarak atayamazsınız.";
        if (!targetActive) return "Pasif bir kullanıcı asistan olarak atanamaz.";
        if (target.Role != UserRole.Assistant) return "Derse asistan olarak yalnızca Asistan hesabı atanabilir.";
        if (targetCurrentRole == CourseRole.Responsible) return "Bu kullanıcı zaten dersin sorumlu öğretim elemanı.";
        if (targetCurrentRole == CourseRole.Assistant) return "Bu kullanıcı zaten dersin asistanı.";
        return null;
    }

    // ------------------------------------------------------------------ Kullanıcı yönetimi

    private static bool SameFacultyOrUnknown(Subject a, Subject b) => a.FacultyId == null || b.FacultyId == null || a.FacultyId == b.FacultyId;

    /// <summary>
    /// Kullanıcı yönetimi: Dekanlık hesap yönetmez (bölüm başkanına bırakıldı). Bölüm Başkanı yalnızca kendi bölümündeki
    /// öğretim elemanı ve asistan hesaplarını yönetir. allowSelf: kullanıcı kendi bilgilerini düzenleyebilir.
    /// </summary>
    public static bool CanManageUser(Subject actor, Subject target, bool allowSelf = false)
    {
        if (allowSelf && actor.UserId == target.UserId && actor.Role is UserRole.DepartmentHead or UserRole.Dean) return true;
        return actor.Role switch
        {
            UserRole.DepartmentHead => target.Role is UserRole.Instructor or UserRole.Assistant
                                       && actor.DepartmentId != null && target.DepartmentId == actor.DepartmentId,
            _ => false
        };
    }

    /// <summary>Bir bölüm başkanı olarak atanabilecek roller (dekanlık hesapları başkan yapılamaz).</summary>
    public static bool CanBecomeDepartmentHead(UserRole r) => r is UserRole.Instructor or UserRole.DepartmentHead;

    // ------------------------------------------------------------------ Bölüm paneli / denetim

    /// <summary>Bölüm panosunu görme: kendi bölümü (başkan) ya da kendi fakültesindeki bölümler (dekanlık).</summary>
    public static bool CanViewDepartment(Subject s, int departmentId, int departmentFacultyId)
    {
        if (s.Role == UserRole.DepartmentHead) return s.DepartmentId == departmentId;
        if (IsDean(s.Role)) return s.FacultyId == null || s.FacultyId == departmentFacultyId;
        return false;
    }

    /// <summary>İşlem kayıtları yalnızca dekanlık tarafından izlenir.</summary>
    public static bool CanViewAuditEntry(Subject s, int? entryDepartmentId) => IsDean(s.Role);

    // ------------------------------------------------------------------ Akademik dönem

    /// <summary>Yalnızca açık dönemde sınav oluşturulur ve not değiştirilir.</summary>
    public static bool IsTermWritable(TermStatus status) => status == TermStatus.Open;

    /// <summary>Açık → Kapalı → (yeniden Açık) ; Açık/Kapalı → Arşiv. Arşivden geri dönüş yoktur.</summary>
    public static bool CanTransition(TermStatus from, TermStatus to) => (from, to) switch
    {
        (TermStatus.Open, TermStatus.Closed) => true,
        (TermStatus.Closed, TermStatus.Open) => true,
        (TermStatus.Open, TermStatus.Archived) => true,
        (TermStatus.Closed, TermStatus.Archived) => true,
        _ => false
    };
}

/// <summary>Bölüm kodu üretimi (saf).</summary>
public static class OrgRules
{
    /// <summary>"Bilgisayar Mühendisliği Bölümü" → "BMB"; Türkçe harfler ASCII'ye çevrilir. Çakışırsa sayı eklenir.</summary>
    public static string MakeCode(string name, IEnumerable<string> existing)
    {
        const string tr = "çğıöşüÇĞİÖŞÜ", ascii = "cgiosuCGIOSU";
        var letters = (name ?? "").Split(new[] { ' ', '-', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w[0])
            .Select(ch => { var i = tr.IndexOf(ch); return i >= 0 ? ascii[i] : ch; })
            .Where(ch => ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
            .Select(char.ToUpperInvariant).Take(6).ToArray();
        var baseCode = letters.Length == 0 ? "BOL" : new string(letters);
        var used = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        var code = baseCode;
        for (int n = 2; used.Contains(code); n++) code = baseCode + n;
        return code;
    }

    /// <summary>Bölüm adı karşılaştırma anahtarı: boşluk ve büyük/küçük harf duyarsız.</summary>
    public static string NameKey(string name)
        => string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
