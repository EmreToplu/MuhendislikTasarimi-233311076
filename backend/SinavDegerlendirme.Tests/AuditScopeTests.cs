using System.Text;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [KAYIT] İşlem kayıtlarının görme kapsamı, ders numarası çıkarımı ve CSV biçimi.
public class AuditScopeTests
{
    // Bölüm 1: başkan 5, öğretim elemanı 6 (ders 100 sorumlusu), asistanlar 7 (ders 100) ve 8 (ders 200, başka sorumlu). Bölüm 2: öğretim elemanı 9, ders 300.
    private static readonly int[] Dept1Users = { 5, 6, 7, 8 };
    private static readonly int[] Dept1Courses = { 100, 200 };

    private static AuditLog L(int? user, int? dept = null, int? course = null) => new() { UserId = user, DepartmentId = dept, CourseId = course };

    private static readonly AuditLog[] All =
    {
        L(5, 1), L(6, 1, 100), L(7, 1, 100), L(7, 1, 200), L(8, 1, 200), L(9, 2, 300), L(null, null), L(9, 2, null), L(null, 2, 300),
    };

    private static List<AuditLog> Visible(AuditScopeFacts f) => All.Where(a => AuditScope.Allows(f, a)).ToList();

    [Fact]
    public void Dekan_yalniz_kendi_fakultesini_ilgilendiren_kayitlari_gorur()
    {
        // Fakülte 10: bölüm 1; fakülte 20: bölüm 2. Dekan 900 (fakülte 10), dekan 901 (fakülte 20).
        var logs = new[]
        {
            new AuditLog { UserId = 6, DepartmentId = 1, FacultyId = 10 },          // fakülte 10 bölüm işlemi
            new AuditLog { UserId = 900, FacultyId = 10 },                          // dekan 900'ün kendi işlemi
            new AuditLog { UserId = 901, FacultyId = 20 },                          // öbür dekanın işlemi
            new AuditLog { UserId = 9, DepartmentId = 2, FacultyId = 20 },          // öbür fakültenin bölümü
            new AuditLog { UserId = null, Entity = "AiApiKey" },                    // sistem çapında (YZ anahtarı): fakültesiz
            new AuditLog { UserId = null, Entity = "Faculty", FacultyId = 10 },     // panelin fakülte 10 için yaptığı işlem
            new AuditLog { UserId = 6, DepartmentId = 1 },                          // eski kayıt: fakülte yazılmamış, bölümden
        };
        var f = new AuditScopeFacts(UserRole.Dean, 900, FacultyId: 10, FacultyDepartmentIds: new[] { 1 });
        var v = logs.Where(a => AuditScope.Allows(f, a)).ToList();
        Assert.Equal(new[] { logs[0], logs[1], logs[5], logs[6] }, v);

        // Fakültesi tanımsız dekan yalnızca kendi işlemlerini görür (eskiden hepsini görüyordu)
        var none = logs.Where(a => AuditScope.Allows(new AuditScopeFacts(UserRole.Dean, 901), a)).ToList();
        Assert.Equal(new[] { logs[2] }, none);
    }

    [Fact]
    public void Bolum_baskani_yalniz_kendi_bolumunu_gorur()
    {
        var f = new AuditScopeFacts(UserRole.DepartmentHead, 5, 1, DepartmentUserIds: Dept1Users, DepartmentCourseIds: Dept1Courses);
        var v = Visible(f);
        Assert.Equal(5, v.Count);
        Assert.All(v, a => Assert.True(a.DepartmentId == 1));
        Assert.Contains(v, a => a.UserId == 5); // kendi işlemi
        // bölümü yazılmamış ama kullanıcısı / dersi bölümde olan kayıtlar
        Assert.True(AuditScope.Allows(f, L(6, null, null)));
        Assert.True(AuditScope.Allows(f, L(null, null, 200)));
        Assert.False(AuditScope.Allows(f, L(9, null, 300)));
    }

    [Fact]
    public void Ogretim_elemani_kendi_ve_kendi_dersindeki_yardimcinin_kaydini_gorur()
    {
        var f = new AuditScopeFacts(UserRole.Instructor, 6,
            AssistantsByCourse: new Dictionary<int, IReadOnlyCollection<int>> { [100] = new[] { 7 } });
        var v = Visible(f);
        Assert.Equal(2, v.Count);
        Assert.Contains(v, a => a.UserId == 6);
        Assert.Contains(v, a => a.UserId == 7 && a.CourseId == 100);
        // asistanın başka (sorumlusu olmadığım) dersteki kaydı görünmez
        Assert.DoesNotContain(v, a => a.UserId == 7 && a.CourseId == 200);
        // başka öğretim elemanı hiç görünmez
        Assert.DoesNotContain(v, a => a.UserId == 9);
    }

    [Fact]
    public void Ogretim_elemani_yardimcisi_olmayan_kisinin_kendi_dersindeki_kaydini_gormez()
    {
        var f = new AuditScopeFacts(UserRole.Instructor, 6,
            AssistantsByCourse: new Dictionary<int, IReadOnlyCollection<int>> { [100] = new[] { 7 } });
        Assert.False(AuditScope.Allows(f, L(8, 1, 100)));
        Assert.False(AuditScope.Allows(f, L(null, 1, 100)));
    }

    [Fact]
    public void Asistan_islem_kaydi_gormez()
    {
        Assert.Empty(Visible(new AuditScopeFacts(UserRole.Assistant, 7)));
    }

    [Fact]
    public void Ogretim_elemani_asistaninin_dersten_bagimsiz_kaydini_gorur()
    {
        var f = new AuditScopeFacts(UserRole.Instructor, 6,
            AssistantsByCourse: new Dictionary<int, IReadOnlyCollection<int>> { [100] = new[] { 7 } });
        Assert.True(AuditScope.Allows(f, L(7, 1, null)));
        Assert.False(AuditScope.Allows(f, L(9, 1, null)));
    }

    [Fact]
    public void Kapsam_EF_ifadesi_olarak_sorgulanabilir()
    {
        var f = new AuditScopeFacts(UserRole.Instructor, 6,
            AssistantsByCourse: new Dictionary<int, IReadOnlyCollection<int>> { [100] = new[] { 7 } });
        Assert.Equal(2, All.AsQueryable().Where(AuditScope.Build(f)).Count());
    }

    [Fact]
    public void CourseId_cikarimi()
    {
        Assert.Equal(12, AuditScope.ExtractCourseId("Course", "12"));
        Assert.Equal(12, AuditScope.ExtractCourseId("CourseInstructor", "12:34"));
        Assert.Equal(77, AuditScope.ExtractCourseId("Exam", "5", id => id == 5 ? 77 : null));
        Assert.Null(AuditScope.ExtractCourseId("Exam", "6", id => null));
        Assert.Null(AuditScope.ExtractCourseId("User", "12"));
        Assert.Null(AuditScope.ExtractCourseId("Course", null));
        Assert.Null(AuditScope.ExtractCourseId("Course", "abc"));
    }

    [Fact]
    public void Csv_hucre_ve_satir_bicimi()
    {
        Assert.Equal("a;\"b;c\";\"x\"\"y\";\"s1\ns2\"", AuditExportFormat.CsvLine(new[] { "a", "b;c", "x\"y", "s1\ns2" }));
        Assert.Equal("'=1+1", AuditExportFormat.CsvCell("=1+1"));
        Assert.Equal("", AuditExportFormat.CsvCell(null));
    }

    [Fact]
    public void Csv_dosyasi_BOM_ve_baslik_icerir()
    {
        var bytes = AuditExportFormat.Csv(new[] { new string?[] { "01.01.2027 10:00:00", "Ali", "Not değiştirildi", "Sınav", "", "", "Bonus: 1 → 2", "", "" } });
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Tarih;Kullanıcı;İşlem;Kayıt türü;Kayıt;Ders;Ayrıntı;Gerekçe;IP", lines[0]);
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public void Tarih_istanbul_saatiyle_ve_ayrinti_birlesik()
    {
        Assert.Equal("01.07.2027 15:30:00", AuditExportFormat.DateText(new DateTime(2027, 7, 1, 12, 30, 0, DateTimeKind.Utc)));
        Assert.Equal("Bonus: 1 → 2\nDurum: Aktif", AuditExportFormat.DetailText(new (string, string?, string?)[] { ("Bonus", "1", "2"), ("Durum", null, "Aktif") }));
        Assert.Equal("islem-kayitlari-20270701.csv", AuditExportFormat.FileName("csv", new DateTime(2027, 7, 1, 12, 0, 0, DateTimeKind.Utc)));
    }
}
