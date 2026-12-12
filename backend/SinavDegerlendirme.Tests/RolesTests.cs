using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

// [ROLLER] Rol / erişim kararları (kabul kriterleri 1 ve 2) ve şifre üretici testleri.
public class AccessRulesTests
{
    private const int DeptBil = 1, DeptEle = 2, Faculty1 = 10, Faculty2 = 20;

    private static Subject Instr(int id, int? dept = DeptBil) => new(UserRole.Instructor, id, dept, Faculty1);
    private static Subject Head(int id, int dept = DeptBil) => new(UserRole.DepartmentHead, id, dept, Faculty1);
    private static Subject Dean(int id = 900, int faculty = Faculty1) => new(UserRole.Dean, id, null, faculty);
    private static Subject DeanInstr(int id = 901) => new(UserRole.Dean, id, null, Faculty1);

    private static CourseScope Course(CourseRole? mine, int dept = DeptBil, int faculty = Faculty1) => new(dept, faculty, mine);

    // ---- Kabul kriteri 1: öğretim elemanı başkasının dersine, bölüm başkanı başka bölüme erişemez
    [Fact]
    public void Ogretim_elemani_kendi_dersine_yazar_ve_gorur()
    {
        var s = Instr(1);
        var c = Course(CourseRole.Responsible);
        Assert.True(AccessRules.CanWrite(s, c));
        Assert.True(AccessRules.CanView(s, c));
    }

    [Fact]
    public void Ogretim_elemani_baskasinin_dersine_erisemez_ayni_bolum_olsa_bile()
    {
        var s = Instr(1);
        var c = Course(null, DeptBil);   // dersin kaydı yok
        Assert.False(AccessRules.CanWrite(s, c));
        Assert.False(AccessRules.CanView(s, c));
        Assert.False(AccessRules.CanView(s, Course(null, DeptEle)));
    }

    [Fact]
    public void Bolum_baskani_kendi_bolumunun_dersini_gorur_ama_yazamaz()
    {
        var h = Head(5);
        var c = Course(null, DeptBil);   // dersi vermiyor
        Assert.True(AccessRules.CanView(h, c));
        Assert.False(AccessRules.CanWrite(h, c));
        Assert.False(AccessRules.IsResponsible(h, c));
        Assert.True(AccessRules.CanManageAssistants(h, c));                 // yardımcıyı bölüm başkanı atar
        Assert.False(AccessRules.CanManageAssistants(Head(6, DeptEle), c)); // başka bölümün başkanı atayamaz
    }

    [Fact]
    public void Bolum_baskani_baska_bolume_erisemez()
    {
        var h = Head(5, DeptBil);
        Assert.False(AccessRules.CanView(h, Course(null, DeptEle)));
        Assert.False(AccessRules.CanWrite(h, Course(null, DeptEle)));
        Assert.False(AccessRules.CanAssignInstructors(h, DeptEle));
        Assert.True(AccessRules.CanAssignInstructors(h, DeptBil));
    }

    [Fact]
    public void Bolumu_olmayan_ders_baskana_gorunmez()
    {
        var c = new CourseScope(null, Faculty1, null);
        Assert.False(AccessRules.CanView(Head(5), c));
        Assert.False(AccessRules.CanAssignInstructors(Head(5), null));
    }

    [Fact]
    public void Bolum_baskani_kendi_dersini_veriyorsa_ogretim_elemani_gibi_yazar()
    {
        var h = Head(5);
        var own = Course(CourseRole.Responsible);
        Assert.True(AccessRules.CanWrite(h, own));
        Assert.True(AccessRules.IsResponsible(h, own));
    }

    [Fact]
    public void Dekanlik_kendi_fakultesini_gorur_baska_fakulteyi_gormez_yazamaz()
    {
        var c = Course(null, DeptEle, Faculty1);
        Assert.True(AccessRules.CanView(Dean(), c));
        Assert.True(AccessRules.CanView(DeanInstr(), c));
        Assert.False(AccessRules.CanWrite(Dean(), c));
        Assert.False(AccessRules.CanWrite(DeanInstr(), c));
        Assert.False(AccessRules.CanView(Dean(faculty: Faculty2), c));
    }

    [Fact]
    public void Dekan_dersi_yoksa_yazamaz_dersi_varsa_yazabilir()
    {
        Assert.False(AccessRules.CanWrite(Dean(), Course(null)));
        Assert.True(AccessRules.CanWrite(Dean(), Course(CourseRole.Responsible)));
    }

    [Fact]
    public void Dekanlik_ogretim_elemani_kendi_dersine_yazabilir()
        => Assert.True(AccessRules.CanWrite(DeanInstr(), Course(CourseRole.Responsible)));

    // ---- Kabul kriteri 2: yardımcı atanabilir ve yetkisi kaldırılabilir
    [Fact]
    public void Bolum_baskani_yardimci_atayabilir_sorumlu_atayamaz()
    {
        var head = Head(5);
        var target = new Subject(UserRole.Assistant, 2, DeptBil, Faculty1);   // yardımcı yalnızca Yardımcı hesabıdır
        Assert.Null(AccessRules.CheckAssistantAssignment(head, Course(null), target, true, null));
        Assert.NotNull(AccessRules.CheckAssistantAssignment(head, Course(null), Instr(2), true, null));     // öğretim elemanı yardımcı olamaz
    }

    [Fact]
    public void Sorumlu_kendi_dersine_yardimci_atayabilir()
    {
        var target = new Subject(UserRole.Assistant, 2, DeptBil, Faculty1);
        var scope = Course(CourseRole.Responsible);
        Assert.True(AccessRules.CanManageAssistants(Instr(1), scope));
        Assert.Null(AccessRules.CheckAssistantAssignment(Instr(1), scope, target, true, null));
        Assert.NotNull(AccessRules.CheckAssistantAssignment(Instr(1), scope, Instr(3), true, null));   // yalnızca Yardımcı hesabı
    }

    [Fact]
    public void Baska_dersin_sorumlusu_yardimci_atayamaz()
    {
        var target = new Subject(UserRole.Assistant, 2, DeptBil, Faculty1);
        var scope = Course(null);   // bu derste kaydı yok
        Assert.False(AccessRules.CanManageAssistants(Instr(1), scope));
        Assert.NotNull(AccessRules.CheckAssistantAssignment(Instr(1), scope, target, true, null));
    }

    [Fact]
    public void Yardimci_hesabi_baska_yardimci_atayamaz()
    {
        var helper = new Subject(UserRole.Assistant, 7, DeptBil, Faculty1);
        var scope = Course(CourseRole.Assistant);
        Assert.False(AccessRules.CanManageAssistants(helper, scope));
        Assert.NotNull(AccessRules.CheckAssistantAssignment(helper, scope, new Subject(UserRole.Assistant, 8, DeptBil, Faculty1), true, null));
    }

    [Fact]
    public void Yardimci_atandiktan_sonra_yazar_gorur_kaldirilinca_erisemez()
    {
        var helper = Instr(2);
        Assert.False(AccessRules.CanWrite(helper, Course(null)));       // öncesi

        var assigned = Course(CourseRole.Assistant);                     // atandı
        Assert.True(AccessRules.CanWrite(helper, assigned));
        Assert.True(AccessRules.CanView(helper, assigned));

        var removed = Course(null);                                      // yetkisi kaldırıldı
        Assert.False(AccessRules.CanWrite(helper, removed));
        Assert.False(AccessRules.CanView(helper, removed));
    }

    [Fact]
    public void Yardimci_baska_yardimci_atayamaz_ders_bilgisini_degistiremez()
    {
        var helper = Instr(2);
        var scope = Course(CourseRole.Assistant);
        Assert.False(AccessRules.CanManageAssistants(helper, scope));
        Assert.False(AccessRules.CanEditCourseInfo(helper, scope));
        Assert.NotNull(AccessRules.CheckAssistantAssignment(helper, scope, Instr(3), true, null));
    }

    [Fact]
    public void Baska_bolumun_baskani_yardimci_atayamaz()
        => Assert.NotNull(AccessRules.CheckAssistantAssignment(Head(5, DeptEle), Course(null), new Subject(UserRole.Assistant, 3, DeptBil, Faculty1), true, null));

    [Fact]
    public void Yardimci_atama_gecersiz_durumlari_reddeder()
    {
        var owner = Head(1);
        var scope = Course(null);
        Assert.NotNull(AccessRules.CheckAssistantAssignment(owner, scope, owner, true, null));                       // kendisi
        Assert.NotNull(AccessRules.CheckAssistantAssignment(owner, scope, Instr(2), false, null));                   // pasif
        Assert.NotNull(AccessRules.CheckAssistantAssignment(owner, scope, Dean(), true, null));                      // yönetici
        Assert.NotNull(AccessRules.CheckAssistantAssignment(owner, scope, Instr(2), true, CourseRole.Assistant));    // zaten yardımcı
        Assert.NotNull(AccessRules.CheckAssistantAssignment(owner, scope, Instr(2), true, CourseRole.Responsible));  // zaten sorumlu
    }

    [Fact]
    public void Ders_bilgisini_yalnizca_sorumlu_degistirir()
    {
        Assert.True(AccessRules.CanEditCourseInfo(Instr(1), Course(CourseRole.Responsible)));
        Assert.False(AccessRules.CanEditCourseInfo(Instr(1), Course(CourseRole.Assistant)));
        Assert.False(AccessRules.CanEditCourseInfo(Head(5), Course(null)));
    }

    // ---- Kullanıcı yönetimi (bölüm başkanı kurumsal kimlik servisi yokken hesapları yönetir)
    [Fact]
    public void Bolum_baskani_yalnizca_kendi_bolumundeki_ogretim_elemanlarini_yonetir()
    {
        var h = Head(5, DeptBil);
        Assert.True(AccessRules.CanManageUser(h, Instr(2, DeptBil)));
        Assert.False(AccessRules.CanManageUser(h, Instr(3, DeptEle)));
        Assert.False(AccessRules.CanManageUser(h, Instr(4, null)));
        Assert.False(AccessRules.CanManageUser(h, Head(6, DeptBil)));       // başka başkan
        Assert.False(AccessRules.CanManageUser(h, Dean()));
        Assert.True(AccessRules.CanManageUser(h, h, allowSelf: true));
        Assert.False(AccessRules.CanManageUser(h, h));
    }

    [Fact]
    public void Hesap_yonetimi_bolum_baskanindadir()
    {
        // Dekanlık hesap yönetmez
        Assert.False(AccessRules.CanManageUser(Dean(), Instr(2)));
        Assert.False(AccessRules.CanManageUser(Dean(), Head(6)));
        // Bölüm başkanı kendi bölümündeki öğretim elemanı ve yardımcı hesaplarını yönetir
        Assert.True(AccessRules.CanManageUser(Head(5, DeptBil), Instr(2)));
        Assert.True(AccessRules.CanManageUser(Head(5, DeptBil), new Subject(UserRole.Assistant, 3, DeptBil, Faculty1)));
        Assert.False(AccessRules.CanManageUser(Head(5, DeptBil), Instr(2, DeptEle)));
        Assert.False(AccessRules.CanManageUser(Head(5, DeptBil), Head(6)));
        Assert.False(AccessRules.CanManageUser(Instr(1), Instr(2)));
    }

    [Fact]
    public void Dekanlik_hesabi_bolum_baskani_yapilamaz()
    {
        Assert.True(AccessRules.CanBecomeDepartmentHead(UserRole.Instructor));
        Assert.False(AccessRules.CanBecomeDepartmentHead(UserRole.Dean));
        Assert.False(AccessRules.CanBecomeDepartmentHead(UserRole.Dean));
    }

    // ---- Bölüm paneli, denetim, dönem
    [Fact]
    public void Bolum_paneli_ve_islem_kayitlari_kapsami()
    {
        Assert.True(AccessRules.CanViewDepartment(Head(5, DeptBil), DeptBil, Faculty1));
        Assert.False(AccessRules.CanViewDepartment(Head(5, DeptBil), DeptEle, Faculty1));
        Assert.True(AccessRules.CanViewDepartment(Dean(), DeptEle, Faculty1));
        Assert.False(AccessRules.CanViewDepartment(Instr(1), DeptBil, Faculty1));

        // İşlem kayıtları yalnızca dekanlıkta
        Assert.True(AccessRules.CanViewAuditEntry(Dean(), null));
        Assert.False(AccessRules.CanViewAuditEntry(Head(5, DeptBil), DeptBil));
        Assert.False(AccessRules.CanViewAuditEntry(Head(5, DeptBil), null));
        Assert.False(AccessRules.CanViewAuditEntry(Instr(1), DeptBil));
    }

    [Fact]
    public void Donem_durum_gecisleri()
    {
        Assert.True(AccessRules.IsTermWritable(TermStatus.Open));
        Assert.False(AccessRules.IsTermWritable(TermStatus.Closed));
        Assert.False(AccessRules.IsTermWritable(TermStatus.Archived));
        Assert.True(AccessRules.CanTransition(TermStatus.Open, TermStatus.Closed));
        Assert.True(AccessRules.CanTransition(TermStatus.Closed, TermStatus.Open));
        Assert.True(AccessRules.CanTransition(TermStatus.Closed, TermStatus.Archived));
        Assert.True(AccessRules.CanTransition(TermStatus.Open, TermStatus.Archived));
        Assert.False(AccessRules.CanTransition(TermStatus.Archived, TermStatus.Open));
        Assert.False(AccessRules.CanTransition(TermStatus.Archived, TermStatus.Closed));
        Assert.False(AccessRules.CanTransition(TermStatus.Open, TermStatus.Open));
    }

    [Fact]
    public void Rol_sayisal_degerleri_korunur()
    {
        Assert.Equal(0, (int)UserRole.Dean);
        Assert.Equal(2, (int)UserRole.Instructor);
        Assert.Equal(3, (int)UserRole.DepartmentHead);
        Assert.Equal(4, (int)UserRole.Assistant);
        Assert.Equal(0, (int)CourseRole.Responsible);
        Assert.Equal(1, (int)CourseRole.Assistant);
    }

    [Fact]
    public void Bolum_kodu_uretimi()
    {
        Assert.Equal("BMB", OrgRules.MakeCode("Bilgisayar Mühendisliği Bölümü", Array.Empty<string>()));
        Assert.Equal("EEM2", OrgRules.MakeCode("Elektrik Elektronik Mühendisliği", new[] { "EEM" }));
        Assert.Equal("CB", OrgRules.MakeCode("Çevre Bölümü", Array.Empty<string>()));
        Assert.Equal("BOL", OrgRules.MakeCode("123", Array.Empty<string>()));
        Assert.Equal(OrgRules.NameKey("Bilgisayar  Mühendisliği"), OrgRules.NameKey(" bilgisayar mühendisliği "));
    }
}

public class PasswordGeneratorTests
{
    [Fact]
    public void Gecici_sifre_12_karakter_ve_karisan_karakter_icermez()
    {
        for (int i = 0; i < 500; i++)
        {
            var p = PasswordRules.GenerateTemporaryPassword();
            Assert.Equal(12, p.Length);
            Assert.DoesNotContain(p, ch => "0Ol1I".Contains(ch));
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.Null(PasswordRules.Validate(p));    // üretilen şifre kendi kuralını sağlar
        }
    }

    [Fact]
    public void Gecici_sifreler_tekrar_etmez()
    {
        var set = Enumerable.Range(0, 1000).Select(_ => PasswordRules.GenerateTemporaryPassword()).ToHashSet();
        Assert.Equal(1000, set.Count);
    }

    [Fact]
    public void Gecici_sifre_en_az_8_karakter_ister()
        => Assert.Throws<ArgumentOutOfRangeException>(() => PasswordRules.GenerateTemporaryPassword(7));

    [Theory]
    [InlineData("kisa1", false)]
    [InlineData("sadeceharfler", false)]
    [InlineData("12345678", false)]
    [InlineData("kalem4731", true)]
    [InlineData("Sifre2026x", true)]
    [InlineData("        ", false)]
    public void Sifre_kurali_en_az_8_karakter_harf_ve_rakam(string pw, bool ok)
        => Assert.Equal(ok, PasswordRules.Validate(pw) == null);
}
