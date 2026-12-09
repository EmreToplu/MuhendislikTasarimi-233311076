using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

// [SINAV] Sınav bileşenleri, karma sınav, soru puanı, eşleştirme onayı, not geçmişi, plan ve sürümlü kurallar.

public class SinavScoringTests
{
    private static Exam McExam(int q, double total, params (string Booklet, string Key)[] keys)
    {
        var e = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = q, TotalPoints = total };
        foreach (var (b, k) in keys) e.AnswerKeys.Add(new AnswerKey { Booklet = b, Answers = k.Select(c => c.ToString()).ToArray() });
        return e;
    }

    private static ExamResult Student(Exam e, int recId, string booklet, string answers, string no = "1")
    {
        e.OpticalRecords.Add(new OpticalRecord { Id = recId, Booklet = booklet, Answers = answers });
        var r = new ExamResult { StudentNo = no, OpticalRecordId = recId, Absent = false };
        e.Results.Add(r);
        return r;
    }

    [Fact]
    public void Esit_dagitim_mevcut_davranis_korunur()
    {
        var e = McExam(4, 100, ("A", "ABCD"));
        var r = Student(e, 1, "A", "ABXD");
        ExamService.Recalculate(e);
        Assert.Equal(3, r.Correct);
        Assert.Equal(75, r.RawScore);
        Assert.Equal(75, r.FinalScore);
    }

    [Fact]
    public void Soru_basina_puan_cevap_anahtari_puanlariyla_hesaplanir()
    {
        var e = McExam(4, 100, ("A", "ABCD"));
        e.QuestionPoints = new double[] { 10, 20, 30, 40 };
        var r = Student(e, 1, "A", "AB?D"); // 1, 2 ve 4 doğru → 10+20+40
        ExamService.Recalculate(e);
        Assert.Equal(70, r.RawScore);
    }

    [Fact]
    public void Farkli_kitapcikta_puan_A_daki_karsiligindan_gelir()
    {
        // B kitapçığında sıra ters: B1 = A4 (40 puan), B4 = A1 (10 puan)
        var e = McExam(4, 100, ("A", "ABCD"), ("B", "DCBA"));
        e.QuestionPoints = new double[] { 10, 20, 30, 40 };
        e.SetBookletLinks(new() { ["B"] = new() { [1] = 4, [2] = 3, [3] = 2, [4] = 1 } });
        var a = Student(e, 1, "A", "ABCD", "1");
        var b = Student(e, 2, "B", "DCBX", "2"); // B1,B2,B3 doğru = A4,A3,A2 → 40+30+20
        ExamService.Recalculate(e);
        Assert.Equal(100, a.RawScore);
        Assert.Equal(90, b.RawScore);
    }

    [Fact]
    public void Farkli_puanli_ve_karsiligi_yoksa_uyari_verilir_esitse_verilmez()
    {
        var e = McExam(3, 60, ("A", "ABC"), ("B", "BCA"));
        e.QuestionPoints = new double[] { 10, 20, 30 };
        Assert.Single(ExamService.PointWarnings(e));

        e.SetBookletLinks(new() { ["B"] = new() { [1] = 3, [2] = 1, [3] = 2 } });
        Assert.Empty(ExamService.PointWarnings(e));

        e.QuestionPoints = Array.Empty<double>(); // eşit dağıtım
        e.SetBookletLinks(null);
        Assert.Empty(ExamService.PointWarnings(e));
        Assert.Equal(new double[] { 20, 20, 20 }, ExamService.BookletPointsOf(e, "B", out var unc));
        Assert.False(unc);
    }

    [Fact]
    public void Soru_puanlari_toplami_dogrulanir()
    {
        Assert.Null(Scoring.ValidatePoints(new double[] { 10, 20, 70 }, 3, 100));
        Assert.NotNull(Scoring.ValidatePoints(new double[] { 10, 20, 60 }, 3, 100));
        Assert.NotNull(Scoring.ValidatePoints(new double[] { 10, 0, 90 }, 3, 100));
        Assert.NotNull(Scoring.ValidatePoints(new double[] { 50, 50 }, 3, 100));
    }

    [Fact]
    public void Bos_cift_isaret_ve_gecersiz_karakter_yanlis_ya_da_bos_sayilir()
    {
        var e = McExam(4, 100, ("A", "ABCD"));
        var r = Student(e, 1, "A", "A  *"); // 1 doğru, 2-3 boş, 4: geçersiz karakter
        ExamService.Recalculate(e);
        Assert.Equal((1, 1, 2), (r.Correct, r.Wrong, r.Blank));
        Assert.Equal(25, r.RawScore);
    }

    [Fact]
    public void Karma_sinav_cs_kismi_otomatik_acik_uclu_elle_toplanir()
    {
        // 3 çoktan seçmeli (10'ar puan) + 2 açık uçlu (30 ve 40 puan)
        var e = new Exam
        {
            Method = ExamMethod.Mixed, QuestionCount = 5, McQuestionCount = 3, TotalPoints = 100,
            QuestionPoints = new double[] { 10, 10, 10, 30, 40 },
        };
        e.AnswerKeys.Add(new AnswerKey { Booklet = "A", Answers = new[] { "A", "B", "C" } });
        var withOptical = Student(e, 1, "A", "ABX", "1");
        withOptical.QuestionScores = new double[] { 25, 30 };
        var noOptical = new ExamResult { StudentNo = "2", Absent = false, QuestionScores = new double[] { 10, 0 } }; // optiği yok, açık uçlu puanı var
        e.Results.Add(noOptical);
        var nobody = new ExamResult { StudentNo = "3", Absent = true, QuestionScores = new double[] { 0, 0 } };
        e.Results.Add(nobody);

        ExamService.Recalculate(e);
        Assert.Equal(20, withOptical.McScore);
        Assert.Equal(75, withOptical.RawScore);
        Assert.Equal(75, withOptical.FinalScore);
        Assert.Equal(0, noOptical.McScore);
        Assert.Equal(10, noOptical.RawScore);
        Assert.False(noOptical.Absent);          // optik kaydı olmayıp açık uçlu puanı girilen öğrenci girmiş sayılır
        Assert.Equal(10, noOptical.FinalScore);
        Assert.True(nobody.Absent);
        Assert.Equal(0, nobody.FinalScore);
        Assert.Equal(3, ExamService.McCount(e));
        Assert.Equal(2, ExamService.OpenCount(e));
        Assert.Equal(new double[] { 30, 40 }, ExamService.OpenPoints(e));
    }

    [Fact]
    public void Acik_uclu_ve_coktan_secmeli_yontem_yardimcilari()
    {
        var open = new Exam { Method = ExamMethod.OpenEnded, QuestionCount = 4 };
        Assert.Equal(0, ExamService.McCount(open));
        Assert.Equal(4, ExamService.OpenCount(open));
        var mc = new Exam { Method = ExamMethod.MultipleChoice, QuestionCount = 4, McQuestionCount = 99 };
        Assert.Equal(4, ExamService.McCount(mc));
        Assert.Equal(0, ExamService.OpenCount(mc));
    }

    [Fact]
    public void Optik_sablon_kopyasi_sinavdan_okunur_yoksa_aktif_sablon()
    {
        var active = new OpticalLayout { StudentNoEnd = 9 };
        var e = new Exam();
        Assert.Same(active, ExamService.LayoutFor(e, active));
        e.OpticalLayoutJson = System.Text.Json.JsonSerializer.Serialize(new OpticalLayout { StudentNoEnd = 10, BookletPos = 42 });
        var used = ExamService.LayoutFor(e, active);
        Assert.Equal(10, used.StudentNoEnd);
        Assert.Equal(42, used.BookletPos);
    }

    [Fact]
    public void Optik_sinav_turu_uyarisi_yalnizca_vize_final_butunleme_icin()
    {
        var layout = new OpticalLayout();
        var students = new[] { new ParsedOpticalLine(1, "211100011", "V", "A", "A", "ABCD", false) };
        Assert.NotNull(OpticalParser.CheckExamType(students, ExamType.Final, layout)); // V yazıyor ama Final seçildi
        Assert.Null(OpticalParser.CheckExamType(students, ExamType.KisaSinav, layout));
        Assert.Null(OpticalParser.CheckExamType(students, ExamType.Proje, layout));
        Assert.Equal("Kısa Sınav", OpticalParser.ExamTypeName(ExamType.KisaSinav));
        Assert.Equal(3, (int)ExamType.Proje);
        Assert.Equal(2, (int)ExamMethod.Mixed);
    }
}

public class SinavMatchingTests
{
    private static MatchStudent S(int id, string no, string name) => new(id, no, name);
    private static MatchRecord R(int id, string no, string name) => new(id, no, name);

    [Fact]
    public void Otomatik_uygulanan_yalnizca_birebir_eslesmedir_supheliler_oneri_olur()
    {
        var students = new[] { S(1, "211100011", "EMRE TOPLU"), S(2, "211100012", "AYSE KAYA"), S(3, "211100013", "ALI VELI") };
        var records = new[] { R(10, "211100011", "EMRE TOPLU"), R(11, "21110001?", "AYSE KAYA"), R(12, "999999999", "ALI VELI") };

        var exact = StudentMatcher.MatchExact(students, records);
        Assert.Single(exact);
        Assert.Equal((1, 10), (exact[0].StudentId, exact[0].RecordId));

        var sug = StudentMatcher.Suggestions(students, records);
        Assert.Equal(2, sug.Count);
        Assert.All(sug, p => Assert.Equal(MatchStatus.Fuzzy, p.Type));
        Assert.Contains(sug, p => p.StudentId == 2 && p.RecordId == 11);   // okunamayan hane
        Assert.Contains(sug, p => p.StudentId == 3 && p.RecordId == 12);   // numara farklı, isim aynı
    }

    [Fact]
    public void Numarasi_birebir_olmayan_eslesme_onay_ister()
    {
        Assert.False(StudentMatcher.RequiresConfirmation("211100011", " 211100011 "));
        Assert.True(StudentMatcher.RequiresConfirmation("211100011", "211100012"));
        Assert.True(StudentMatcher.RequiresConfirmation("211100011", "2111000"));
    }

    [Theory]
    [InlineData("211100011", null)]
    [InlineData("21110001", "eksik")]
    [InlineData("2111000111", "fazla")]
    [InlineData("21110*011", "rakam")]
    [InlineData("2111A0011", "rakam")]
    [InlineData("", "boş")]
    public void Hatali_ogrenci_numarasi_nedeniyle_listelenir(string no, string? reasonPart)
    {
        var reason = StudentMatcher.InvalidNumberReason(no, 9);
        if (reasonPart == null) Assert.Null(reason);
        else Assert.Contains(reasonPart, reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Beklenen_numara_uzunlugu_sinif_listesinden_bulunur()
    {
        Assert.Equal(9, StudentMatcher.ExpectedNumberLength(new[] { "211100011", "211100012", "21110" }));
        Assert.Equal(9, StudentMatcher.ExpectedNumberLength(Array.Empty<string>()));
    }
}

public class SinavGradeChangeTests
{
    [Fact]
    public void Yalnizca_degisen_alanlar_kaydedilir()
    {
        var d = GradeChangeLogic.Diff(0, 5, false, true, new double[] { 10, 20 }, new double[] { 10, 25 }, 0);
        Assert.Equal(3, d.Count);
        Assert.Contains(d, c => c.Field == "Bonus" && c.OldValue == "0" && c.NewValue == "5");
        Assert.Contains(d, c => c.Field == "Absent" && c.OldValue == "false" && c.NewValue == "true");
        Assert.Contains(d, c => c.Field == "QuestionScore[2]" && c.OldValue == "20" && c.NewValue == "25");
        Assert.Empty(GradeChangeLogic.Diff(1, 1, false, false, new double[] { 3 }, new double[] { 3 }));
    }

    [Fact]
    public void Karmada_acik_uclu_soru_numarasi_cs_sorularindan_sonra_devam_eder()
    {
        var d = GradeChangeLogic.Diff(0, 0, false, false, new double[] { 0, 0 }, new double[] { 0, 12.5 }, questionOffset: 20);
        Assert.Equal("QuestionScore[22]", Assert.Single(d).Field);
        Assert.Equal("12.5", d[0].NewValue);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(3, false, false)]   // ilk girişte geçmiş tutulmaz
    [InlineData(4, true, false)]    // 4. adım geçildi: geçmiş tutulur, gerekçe isteğe bağlı
    [InlineData(5, true, true)]     // tamamlandı: gerekçe zorunlu
    public void Gecmis_ve_gerekce_kurali(int step, bool record, bool reason)
    {
        Assert.Equal(record, GradeChangeLogic.ShouldRecord(step));
        Assert.Equal(reason, GradeChangeLogic.ReasonRequired(step));
    }
}

public class SinavTermTests
{
    private static List<GradeRange> Ranges() => new()
    {
        new() { Letter = "AA", Min = 88, Max = 100, Coefficient = 4 }, new() { Letter = "BB", Min = 73, Max = 87, Coefficient = 3 },
        new() { Letter = "CC", Min = 60, Max = 72, Coefficient = 2 }, new() { Letter = "FF", Min = 0, Max = 59, Coefficient = 0 },
    };

    private static List<TermExamScore> L(params (string No, double Score, bool Absent)[] xs)
        => xs.Select(x => new TermExamScore(x.No, "Öğrenci " + x.No, x.Score, x.Absent)).ToList();

    private static TermGroupInput G(string key, params List<TermExamScore>[] exams)
        => new(key, exams.Select(e => (IReadOnlyList<TermExamScore>)e).ToList());

    [Fact]
    public void Plan_hesabi_vize_final_icin_eski_hesapla_ayni_sonucu_verir()
    {
        var mid = L(("1", 50, false), ("2", 90, false), ("3", 0, true));
        var fin = L(("1", 70, false), ("2", 80, false), ("3", 60, false));
        var mak = L(("1", 90, false));
        foreach (var rule in new[] { MakeupRule.MakeupReplacesFinal, MakeupRule.HigherOfBoth })
        {
            var old = TermCalculator.Calculate(mid, fin, mak, 40, 60, rule, Ranges());
            var plan = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) },
                new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 60 }, mak, rule, Ranges());
            Assert.Equal(old.Select(r => (r.StudentNo, r.TermScore, r.Letter, r.UsedMakeup)), plan.Select(r => (r.StudentNo, r.TermScore, r.Letter, r.UsedMakeup)));
        }
    }

    [Fact]
    public void Tek_final_ve_proje_agirlikli_dersler_hesaplanir()
    {
        var fin = L(("1", 80, false), ("2", 40, false));
        var proje = L(("1", 100, false), ("2", 60, false));
        var weights = new Dictionary<string, double> { ["Proje"] = 50, ["Final"] = 50 };
        var rows = TermCalculator.CalculatePlan(new[] { G("Proje", proje), G("Final", fin) }, weights, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal(90, rows[0].TermScore);
        Assert.Equal("AA", rows[0].Letter);
        Assert.Equal(50, rows[1].TermScore);
        Assert.Equal("FF", rows[1].Letter);

        var only = TermCalculator.CalculatePlan(new[] { G("Final", fin) }, new Dictionary<string, double> { ["Final"] = 100 }, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal(80, only[0].TermScore);
    }

    [Fact]
    public void Ayni_turden_birden_fazla_bilesen_grup_agirliginda_ortalanir()
    {
        var k1 = L(("1", 100, false), ("2", 50, false));
        var k2 = L(("1", 60, false), ("2", 0, true));   // 2 numaralı öğrenci girmedi → 0
        var k3 = L(("1", 80, false), ("2", 70, false));
        var fin = L(("1", 80, false), ("2", 80, false));
        var rows = TermCalculator.CalculatePlan(new[] { G("KisaSinav", k1, k2, k3), G("Final", fin) },
            new Dictionary<string, double> { ["KisaSinav"] = 30, ["Final"] = 70 }, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal(80, rows[0].TermScore);                 // ort 80 × 0,3 + 80 × 0,7
        Assert.Equal(80 * 0.7 + (50 + 0 + 70) / 3.0 * 0.3, rows[1].TermScore!.Value, 0.5);
        Assert.Equal(80, rows[0].Components!["KisaSinav"].Score);
    }

    [Fact]
    public void Bilesen_planinda_final_yoksa_butun_gruplarda_kaydi_olan_ogrenciye_harf_verilir()
    {
        var uyg = L(("1", 90, false), ("2", 70, false));
        var proje = L(("1", 80, false));
        var rows = TermCalculator.CalculatePlan(new[] { G("Uygulama", uyg), G("Proje", proje) },
            new Dictionary<string, double> { ["Uygulama"] = 60, ["Proje"] = 40 }, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal(86, rows[0].TermScore);
        Assert.Null(rows[1].TermScore);   // projede kaydı yok
    }

    [Fact]
    public void Derse_ozel_butunleme_kurali_sistem_kuralini_ezer()
    {
        var fin = L(("1", 90, false));
        var mak = L(("1", 50, false));
        var w = new Dictionary<string, double> { ["Final"] = 100 };
        var esas = TermCalculator.CalculatePlan(new[] { G("Final", fin) }, w, mak, MakeupRule.MakeupReplacesFinal, Ranges()).Single();
        var yuksek = TermCalculator.CalculatePlan(new[] { G("Final", fin) }, w, mak, MakeupRule.HigherOfBoth, Ranges()).Single();
        Assert.Equal(50, esas.TermScore);
        Assert.True(esas.UsedMakeup);
        Assert.Equal(90, yuksek.TermScore);
        Assert.False(yuksek.UsedMakeup);
    }

    [Fact]
    public void Plan_dogrulamasi_ve_degerlendirme_acilabilirligi()
    {
        Assert.Null(EvaluationPlans.Validate(new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 60 }));
        Assert.Null(EvaluationPlans.Validate(new Dictionary<string, double> { ["Proje"] = 50, ["Final"] = 50 }));
        Assert.NotNull(EvaluationPlans.Validate(new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 50 }));
        Assert.NotNull(EvaluationPlans.Validate(new Dictionary<string, double> { ["Bilinmeyen"] = 100 }));
        Assert.NotNull(EvaluationPlans.Validate(new Dictionary<string, double>()));

        var exams = new[]
        {
            new Exam { Type = ExamType.Proje, CompletedStep = 5, Sequence = 1 },
            new Exam { Type = ExamType.Butunleme, CompletedStep = 5 },
        };
        Assert.True(EvaluationPlans.CanEvaluate(exams, new Dictionary<string, double> { ["Proje"] = 50, ["Final"] = 50 })); // bütünleme finalin yerine
        Assert.False(EvaluationPlans.CanEvaluate(exams, new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 60 }));
        Assert.True(EvaluationPlans.IsSingle(ExamType.Final));
        Assert.False(EvaluationPlans.IsSingle(ExamType.KisaSinav));
    }

    // ----------------------------------------------------------- sürümlü kurallar

    private static RuleVersionInfo V(int id, string kind, string json, string year, Semester sem)
        => new(id, kind, json, year, sem, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(id));

    [Fact]
    public void Derse_yururlukteki_surum_uygulanir_yeni_surum_arsivdeki_donemi_etkilemez()
    {
        var versions = new[]
        {
            V(1, "Weights", "{\"Vize\":40,\"Final\":60}", "2000-2001", Semester.Guz),
            V(2, "Weights", "{\"Vize\":30,\"Final\":70}", "2026-2027", Semester.Bahar),
        };
        Assert.Equal(1, RuleVersioning.Resolve(versions, "Weights", "2025-2026", Semester.Bahar)!.Id);
        Assert.Equal(1, RuleVersioning.Resolve(versions, "Weights", "2026-2027", Semester.Guz)!.Id);   // yürürlük bahardan başlıyor
        Assert.Equal(2, RuleVersioning.Resolve(versions, "Weights", "2026-2027", Semester.Bahar)!.Id);
        Assert.Equal(2, RuleVersioning.Resolve(versions, "Weights", "2027-2028", Semester.Guz)!.Id);
        Assert.Null(RuleVersioning.Resolve(versions, "GradeScale", "2026-2027", Semester.Guz));
    }

    [Fact]
    public void Ayni_donemde_birden_fazla_surum_varsa_en_son_eklenen_gecerli()
    {
        var versions = new[]
        {
            V(1, "Weights", "a", "2026-2027", Semester.Guz),
            V(5, "Weights", "b", "2026-2027", Semester.Guz),
            V(3, "Weights", "c", "2026-2027", Semester.Guz),
        };
        Assert.Equal("b", RuleVersioning.Resolve(versions, "Weights", "2026-2027", Semester.Guz)!.JsonValue);
        Assert.Equal(1, RuleVersioning.Resolve(new[] { V(1, "Weights", "x", "2030-2031", Semester.Guz) }, "Weights", "2020-2021", Semester.Guz)!.Id); // hiçbiri uygulanmıyorsa en eski
    }

    [Fact]
    public void Kural_json_donusumleri_yuvarlak_gider()
    {
        var ranges = RuleVersioning.ParseRanges(RuleVersioning.SerializeRanges(Ranges()));
        Assert.Equal(4, ranges.Count);
        Assert.Equal("AA", ranges[0].Letter);
        Assert.Equal(MakeupRule.HigherOfBoth, RuleVersioning.ParseMakeup(RuleVersioning.SerializeMakeup(MakeupRule.HigherOfBoth)));
        var w = EvaluationPlans.ParseWeights(EvaluationPlans.SerializeWeights(new Dictionary<string, double> { ["Final"] = 50, ["Proje"] = 50 }));
        Assert.Equal(50, w["Proje"]);
    }

    // ----------------------------------------------------------- kesinleştirme

    [Fact]
    public void Kesinlesmis_sonuc_ayar_degisince_degismez_kesinlesmemis_not_duzeltmesi_istatistige_yansir()
    {
        var mid = L(("1", 50, false), ("2", 90, false));
        var fin = L(("1", 70, false), ("2", 80, false));
        var oldW = new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 60 };

        // kesinleştirme anı
        var finalized = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) }, oldW, null, MakeupRule.MakeupReplacesFinal, Ranges());
        var snapshotJson = TermSnapshots.SerializeRows(finalized);
        var planJson = TermSnapshots.SerializePlan(new TermPlanSnapshot("2026-2027", Semester.Guz, oldW, MakeupRule.MakeupReplacesFinal,
            Ranges().Select(r => new RangeJson(r.Letter, r.Min, r.Max, r.Description, r.Coefficient)).ToList(), EvaluationPlans.Components(oldW), false));

        // sonradan ağırlık ve harf aralığı değişti
        var newW = new Dictionary<string, double> { ["Vize"] = 20, ["Final"] = 80 };
        var newRanges = new List<GradeRange> { new() { Letter = "AA", Min = 95, Max = 100, Coefficient = 4 }, new() { Letter = "FF", Min = 0, Max = 94, Coefficient = 0 } };
        var liveWithNew = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) }, newW, null, MakeupRule.MakeupReplacesFinal, newRanges);
        Assert.NotEqual(finalized.Select(r => r.TermScore), liveWithNew.Select(r => r.TermScore));

        // kesinleşmiş ders snapshot'tan okunur: değişmez
        var fromSnapshot = TermSnapshots.DeserializeRows(snapshotJson);
        Assert.Equal(finalized.Select(r => (r.StudentNo, r.TermScore, r.Letter)), fromSnapshot.Select(r => (r.StudentNo, r.TermScore, r.Letter)));
        var plan = TermSnapshots.DeserializePlan(planJson)!;
        Assert.Equal(40, plan.Weights["Vize"]);
        Assert.Equal(4, plan.Ranges.Count);
        Assert.Equal(finalized[0].Components!["Final"].Score, fromSnapshot[0].Components!["Final"].Score);

        // snapshot'ın kendi planıyla canlı karşılaştırma: not değişmediyse fark yok
        var liveSame = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) }, plan.Weights, null, plan.MakeupRule,
            plan.Ranges.Select(r => new GradeRange { Letter = r.Letter, Min = r.Min, Max = r.Max, Coefficient = r.Coefficient }).ToList());
        Assert.Empty(TermSnapshots.Differences(fromSnapshot, liveSame));

        // kesinleştirmeden sonra not düzeltmesi: uyarı (fark) çıkar, kesinleşmiş değerler yine aynı kalır
        var fixedFinal = L(("1", 95, false), ("2", 80, false));
        var liveAfterFix = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fixedFinal) }, plan.Weights, null, plan.MakeupRule,
            plan.Ranges.Select(r => new GradeRange { Letter = r.Letter, Min = r.Min, Max = r.Max, Coefficient = r.Coefficient }).ToList());
        Assert.Equal(new[] { "1" }, TermSnapshots.Differences(fromSnapshot, liveAfterFix));
        Assert.Equal(finalized[0].TermScore, fromSnapshot[0].TermScore);
    }

    [Fact]
    public void Kesinlesmemis_donemde_not_duzeltmesi_istatistige_yansir()
    {
        var mid = L(("1", 50, false), ("2", 90, false));
        var fin = L(("1", 50, false), ("2", 80, false));
        var w = new Dictionary<string, double> { ["Vize"] = 40, ["Final"] = 60 };
        var before = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) }, w, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal("FF", before[0].Letter);

        fin = L(("1", 100, false), ("2", 80, false)); // not düzeltmesi
        var after = TermCalculator.CalculatePlan(new[] { G("Vize", mid), G("Final", fin) }, w, null, MakeupRule.MakeupReplacesFinal, Ranges());
        Assert.Equal(80, after[0].TermScore);
        Assert.Equal("BB", after[0].Letter);
        Assert.True(after.Average(r => r.TermScore!.Value) > before.Average(r => r.TermScore!.Value));
    }
}

/// <summary>[SINAV] Ana sınava bağlı bileşenler (proje, ödev, uygulama, kısa sınav) ve dönem hesabına etkisi.</summary>
public class ComponentMixTests
{
    private static TermExamScore S(string no, double score, bool absent = false) => new(no, no, score, absent);

    private static Exam Ex(int id, ExamType t, int step, ExamType? parent = null, double w = 0, params (string No, double Score, bool Absent)[] r)
    {
        var e = new Exam { Id = id, CourseId = 1, Type = t, CompletedStep = step, ParentType = parent, ParentWeight = w };
        foreach (var (no, sc, ab) in r) e.Results.Add(new ExamResult { StudentNo = no, FullName = no, FinalScore = sc, Absent = ab });
        return e;
    }

    [Fact]
    public void Bilesenler_ana_sinav_notunu_yuzdeleriyle_olusturur()
    {
        // Vize 60; Proje (%20) 100; Ödev (%10) 80 → 60×0,70 + 100×0,20 + 80×0,10 = 42 + 20 + 8 = 70
        var mixed = ComponentMix.Combine(new[] { S("1", 60) },
            new (double, IReadOnlyList<TermExamScore>)[] { (20, new[] { S("1", 100) }), (10, new[] { S("1", 80) }) });
        Assert.Equal(70, mixed[0].Score);
        Assert.False(mixed[0].Absent);
    }

    [Fact]
    public void Bilesene_girmeyen_0_alir_ve_sinava_girmeyen_bilesenle_G_olmaz()
    {
        var mixed = ComponentMix.Combine(new[] { S("1", 80), S("2", 0, absent: true), S("3", 0, absent: true) },
            new (double, IReadOnlyList<TermExamScore>)[] { (25, new[] { S("1", 0, absent: true), S("2", 100) }) });
        Assert.Equal(60, mixed[0].Score);        // 80×0,75 + 0
        Assert.Equal(25, mixed[1].Score);        // sınava girmedi ama projesi var: 0 + 100×0,25
        Assert.False(mixed[1].Absent);
        Assert.True(mixed[2].Absent);            // hiçbirine girmedi: G
    }

    [Fact]
    public void Bilesen_yoksa_not_aynen_kalir()
    {
        var mixed = ComponentMix.Combine(new[] { S("1", 55.5) }, Array.Empty<(double, IReadOnlyList<TermExamScore>)>());
        Assert.Equal(55.5, mixed[0].Score);
    }

    [Fact]
    public void Donem_hesabi_bilesenli_vizeyi_kullanir_ve_bilesen_bitmeden_acilmaz()
    {
        var vize = Ex(1, ExamType.Vize, 5, r: ("1", 50, false));
        var proje = Ex(2, ExamType.Proje, 5, ExamType.Vize, 40, ("1", 100, false));   // vize = 50×0,6 + 100×0,4 = 70
        var final = Ex(3, ExamType.Final, 5, r: ("1", 70, false));
        var exams = new List<Exam> { vize, proje, final };
        Assert.True(TermService.CanEvaluate(exams));
        var (rows, _) = TermService.ComputeRows(exams, EvaluationPlans.DefaultWeights, MakeupRule.MakeupReplacesFinal,
            new List<GradeRange> { new() { Letter = "AA", Min = 0, Max = 100, Coefficient = 4 } });
        Assert.Equal(70, rows[0].TermScore);     // 70×0,4 + 70×0,6

        proje.CompletedStep = 3;                 // bağlı bileşen tamamlanmadı → vize hazır sayılmaz
        Assert.False(TermService.CanEvaluate(exams));
        Assert.False(EvaluationPlans.CanEvaluate(exams, EvaluationPlans.DefaultWeights));
    }
}

/// <summary>İptal (değerlendirme dışı) ve herkese doğru sorular.</summary>
public class IptalSoruTests
{
    [Fact]
    public void Iptal_soru_puanlanmaz_kalan_sorular_uzerinden_hesaplanir()
    {
        // 25 soru × 4 puan; 3. soru iptal → 24 soru, soru başı 100/24
        var key = Enumerable.Repeat("A", 25).ToArray();
        key[2] = Scoring.RemovedKey;
        var ev = Scoring.Evaluate(new string('A', 24) + "B", key);   // 24 doğru (iptal hariç) + son soru yanlış
        Assert.Equal(AnswerStatus.Removed, ev.PerQuestion[2]);
        Assert.Equal(23, ev.Correct);                                   // 1, 2, 4…24 doğru; 25 yanlış; 3 sayılmaz
        Assert.Equal(1, ev.Wrong);
        Assert.Equal(0, ev.Blank);
        var pts = Scoring.ApplyRemoved(Scoring.EqualPoints(100, 25), key);
        Assert.Equal(0, pts[2]);
        Assert.Equal(100, pts.Sum(), 6);
        Assert.Equal(Math.Round(23 * 100.0 / 24, 2), Scoring.RawScore(ev.PerQuestion, pts));
    }

    [Fact]
    public void Herkese_dogru_25_soru_uzerinden_hesaplanir()
    {
        var key = Enumerable.Repeat("A", 25).ToArray();
        key[2] = "*";
        var ev = Scoring.Evaluate(new string('B', 25), key);   // hepsi yanlış, ama 3. soru herkese doğru
        Assert.Equal(1, ev.Correct);
        Assert.Equal(4, Scoring.RawScore(ev.PerQuestion, Scoring.ApplyRemoved(Scoring.EqualPoints(100, 25), key)));
    }
}
