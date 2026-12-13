using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

// [KAYIT] İşlem kayıtlarının görme kapsamı, ders numarası çıkarımı ve dışa aktarma biçimi: veritabanına dokunmayan saf mantık (birim testli).

/// <summary>
/// Kapsamı kurmak için gereken olgular. Rol Dekan ise FacultyId (kaydın fakültesi buna eşit olmalı; FacultyDepartmentIds eski
/// kayıtlar için yedek); Bölüm Başkanı ise
/// DepartmentId, DepartmentUserIds, DepartmentCourseIds; diğer roller için AssistantsByCourse (sorumlu olunan ders → o dersin asistanları).
/// </summary>
public record AuditScopeFacts(
    UserRole Role, int UserId, int? DepartmentId = null,
    int? FacultyId = null,
    IReadOnlyCollection<int>? FacultyDepartmentIds = null,
    IReadOnlyCollection<int>? DepartmentUserIds = null,
    IReadOnlyCollection<int>? DepartmentCourseIds = null,
    IReadOnlyDictionary<int, IReadOnlyCollection<int>>? AssistantsByCourse = null);

public static class AuditScope
{
    /// <summary>Kullanıcının görebileceği kayıtların süzgeci. Başka süzgeçler bunun içine uygulanır.</summary>
    public static Expression<Func<AuditLog, bool>> Build(AuditScopeFacts f)
    {
        var me = f.UserId;
        switch (f.Role)
        {
            case UserRole.Dean:
            {
                // Kendi işlemleri + kendi fakültesini ilgilendiren kayıtlar (fakültesi ya da fakültedeki bir bölümü).
                // Başka fakültelerin ve sistem çapındaki kayıtlar (YZ anahtarı, model sırası, genel ayarlar; fakültesiz) görünmez.
                var fid = f.FacultyId;
                var depts = (f.FacultyDepartmentIds ?? Array.Empty<int>()).ToList();
                return Or(
                    a => a.UserId == me,
                    a => fid != null && a.FacultyId == fid,
                    a => a.FacultyId == null && a.DepartmentId != null && depts.Contains(a.DepartmentId.Value));
            }
            case UserRole.DepartmentHead:
            {
                var dept = f.DepartmentId;
                var users = (f.DepartmentUserIds ?? Array.Empty<int>()).ToList();
                var courses = (f.DepartmentCourseIds ?? Array.Empty<int>()).ToList();
                return Or(
                    a => a.UserId == me,
                    a => dept != null && a.DepartmentId == dept,
                    a => a.UserId != null && users.Contains(a.UserId.Value),
                    a => a.CourseId != null && courses.Contains(a.CourseId.Value));
            }
            case UserRole.Assistant:
                // [YONETIM] asistanlar işlem kayıtlarını görmez (uç 403 döner); burada güvenli varsayılan
                return a => false;
            default:
            {
                // Öğretim elemanı: kendi işlemleri + sorumlu olduğu derste o derse atanmış asistanların işlemleri
                var parts = new List<Expression<Func<AuditLog, bool>>> { a => a.UserId == me };
                // [YONETIM] atadığı asistanların derse bağlı olmayan işlemleri (ör. şifre değişikliği) de görünür
                var allAssistants = (f.AssistantsByCourse ?? new Dictionary<int, IReadOnlyCollection<int>>()).Values.SelectMany(v => v).Distinct().ToList();
                if (allAssistants.Count > 0) parts.Add(a => a.CourseId == null && a.UserId != null && allAssistants.Contains(a.UserId.Value));
                foreach (var (courseId, assistants) in f.AssistantsByCourse ?? new Dictionary<int, IReadOnlyCollection<int>>())
                {
                    var cid = (int?)courseId;
                    var ids = assistants.ToList();
                    if (ids.Count == 0) continue;
                    parts.Add(a => a.CourseId == cid && a.UserId != null && ids.Contains(a.UserId.Value));
                }
                return Or(parts.ToArray());
            }
        }
    }

    /// <summary>Bellekte kontrol (birim testleri ve tek kayıt için).</summary>
    public static bool Allows(AuditScopeFacts f, AuditLog log) => Build(f).Compile()(log);

    /// <summary>Kapsamdaki kayıtlar yalnızca dekana ait bölüm süzgeci için: bölüm süzgeci yalnızca dekanda geçerlidir.</summary>
    public static bool CanFilterByDepartment(UserRole role) => role == UserRole.Dean;

    private static Expression<Func<AuditLog, bool>> Or(params Expression<Func<AuditLog, bool>>[] parts)
    {
        var p = Expression.Parameter(typeof(AuditLog), "a");
        Expression? body = null;
        foreach (var part in parts)
        {
            var b = new Replace(part.Parameters[0], p).Visit(part.Body)!;
            body = body == null ? b : Expression.OrElse(body, b);
        }
        return Expression.Lambda<Func<AuditLog, bool>>(body ?? Expression.Constant(false), p);
    }

    private sealed class Replace : ExpressionVisitor
    {
        private readonly ParameterExpression _from, _to;
        public Replace(ParameterExpression from, ParameterExpression to) { _from = from; _to = to; }
        protected override Expression VisitParameter(ParameterExpression node) => node == _from ? _to : base.VisitParameter(node);
    }

    // ------------------------------------------------------------------ Ders numarası çıkarımı

    /// <summary>
    /// Kaydın dersi: Course → EntityId, CourseInstructor → "courseId:userId" biçiminin ilk kısmı, Exam → sınavın dersi
    /// (examCourse: sınav numarasından ders numarası). Bulunamazsa null.
    /// </summary>
    public static int? ExtractCourseId(string entity, string? entityId, Func<int, int?>? examCourse = null)
    {
        if (string.IsNullOrWhiteSpace(entityId)) return null;
        switch (entity)
        {
            case "Course":
                return int.TryParse(entityId, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : null;
            case "CourseInstructor":
                var first = entityId.Split(':')[0];
                return int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var ci) ? ci : null;
            case "Exam":
                return int.TryParse(entityId, NumberStyles.None, CultureInfo.InvariantCulture, out var e) ? examCourse?.Invoke(e) : null;
            default:
                return null;
        }
    }
}

/// <summary>[KAYIT] Dışa aktarma biçimi: Excel Türkçe için UTF-8 BOM ve ";" ayraçlı CSV, Türkiye saati.</summary>
public static class AuditExportFormat
{
    public static readonly string[] Headers = { "Tarih", "Kullanıcı", "İşlem", "Kayıt türü", "Kayıt", "Ders", "Ayrıntı", "Gerekçe", "IP" };

    public const int MaxRows = 50_000;

    /// <summary>İstanbul saati (Türkiye sabit UTC+3).</summary>
    public static DateTime ToIstanbul(DateTime utc)
    {
        var u = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        try { return TimeZoneInfo.ConvertTimeFromUtc(u, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")); }
        catch (TimeZoneNotFoundException) { return u.AddHours(3); }
        catch (InvalidTimeZoneException) { return u.AddHours(3); }
    }

    public static string DateText(DateTime utc) => ToIstanbul(utc).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Ayrıntı satırları "Alan: önce → sonra" (yalnızca bir taraf varsa "Alan: değer"); satırlar alt alta.</summary>
    public static string DetailText(IEnumerable<(string Label, string? Old, string? New)> rows)
        => string.Join("\n", rows.Select(r => r.Old != null && r.New != null ? $"{r.Label}: {r.Old} → {r.New}" : $"{r.Label}: {r.New ?? r.Old ?? "—"}"));

    /// <summary>Tek CSV hücresi: ; " satır sonu varsa tırnaklanır; formül olarak okunabilecek başlangıçlar (= + @) önlenir.</summary>
    public static string CsvCell(string? v)
    {
        v ??= "";
        if (v.Length > 0 && v[0] is '=' or '+' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static string CsvLine(IEnumerable<string?> cells) => string.Join(";", cells.Select(CsvCell));

    /// <summary>Tüm dosya: BOM + başlık + satırlar (CRLF).</summary>
    public static byte[] Csv(IEnumerable<IEnumerable<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.Append(CsvLine(Headers)).Append("\r\n");
        foreach (var r in rows) sb.Append(CsvLine(r)).Append("\r\n");
        return new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public static string FileName(string ext, DateTime utcNow) => $"islem-kayitlari-{ToIstanbul(utcNow):yyyyMMdd}.{ext}";
}
