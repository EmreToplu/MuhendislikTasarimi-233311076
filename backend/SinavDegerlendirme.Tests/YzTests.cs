using Microsoft.EntityFrameworkCore;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Logic;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Tests;

// [YZ] Bologna sürümleme, çıktı ağırlıkları/başarısı, iyileştirme önerisi doğrulaması, kimliksizleştirme, YZ cevap anahtarı.

public class OutcomeWeightsTests
{
    // [YZ] Ağırlıklar öncelikten hesaplanır (eski ilişki/ağırlık varsayılanları yerine)
    [Fact]
    public void Yalniz_1_oncelik_tam_agirlik()
    {
        Assert.Equal(new[] { 1.0 }, OutcomeWeights.FromPriorities(new[] { 1 }));
        Assert.Empty(OutcomeWeights.FromPriorities(Array.Empty<int>()));
    }

    [Fact]
    public void Bir_ve_iki_06_04()
    {
        var w = OutcomeWeights.FromPriorities(new[] { 2, 1 });
        Assert.Equal(0.4, w[0], 4);
        Assert.Equal(0.6, w[1], 4);
    }

    [Fact]
    public void Bir_ve_ucler_07_03_ucler_esit()
    {
        var w = OutcomeWeights.FromPriorities(new[] { 1, 3, 3 });
        Assert.Equal(0.7, w[0], 4);
        Assert.Equal(0.15, w[1], 4);
        Assert.Equal(0.15, w[2], 4);
        Assert.Equal(new[] { 0.7, 0.3 }, OutcomeWeights.FromPriorities(new[] { 1, 3 }));
    }

    [Fact]
    public void Bir_iki_ucler_05_03_02()
    {
        var w = OutcomeWeights.FromPriorities(new[] { 3, 1, 2, 3 });
        Assert.Equal(0.1, w[0], 4);
        Assert.Equal(0.5, w[1], 4);
        Assert.Equal(0.3, w[2], 4);
        Assert.Equal(0.1, w[3], 4);
        Assert.Equal(1.0, w.Sum(), 9);
    }

    [Fact]
    public void Bir_yoksa_oncelikler_yukari_kayar()
    {
        Assert.Equal(new[] { 0.6, 0.4 }, OutcomeWeights.FromPriorities(new[] { 2, 3 }));
        Assert.Equal(new[] { 1.0 }, OutcomeWeights.FromPriorities(new[] { 3 }));
        var w = OutcomeWeights.FromPriorities(new[] { 3, 3, 3 });
        Assert.All(w, x => Assert.InRange(x, 0.333, 0.334));
        Assert.Equal(1.0, w.Sum(), 9);
        var w2 = OutcomeWeights.FromPriorities(new[] { 2, 3, 3 });   // → 1 + 2'ler: 0,6 / 0,2 / 0,2
        Assert.Equal(0.6, w2[0], 4);
        Assert.Equal(0.2, w2[1], 4);
    }
}

public class OutcomePriorityTests
{
    private static readonly OutcomeRelation P = OutcomeRelation.Primary, S = OutcomeRelation.Secondary;

    [Fact]
    public void Eski_veri_donusumu_birincillerden_en_agir_1_sonraki_2_digerleri_3()
    {
        // birincil 0,35 / birincil 0,35 / ikincil 0,3 → ilk birincil 1, ikinci birincil 2, ikincil 3
        Assert.Equal(new[] { 1, 2, 3 }, OutcomePriorities.FromLegacy(new[] { (P, 0.35), (P, 0.35), (S, 0.3) }));
        // birincil 0,7 / ikincil 0,1 / ikincil 0,2 → en ağır ikincil 2
        Assert.Equal(new[] { 1, 3, 2 }, OutcomePriorities.FromLegacy(new[] { (P, 0.7), (S, 0.1), (S, 0.2) }));
        // ağırlığı daha yüksek birincil 1 olur
        Assert.Equal(new[] { 2, 1 }, OutcomePriorities.FromLegacy(new[] { (P, 0.2), (P, 0.8) }));
        // birincil yoksa en ağır ikincil 1
        Assert.Equal(new[] { 2, 1, 3 }, OutcomePriorities.FromLegacy(new[] { (S, 0.3), (S, 0.5), (S, 0.2) }));
        Assert.Empty(OutcomePriorities.FromLegacy(Array.Empty<(OutcomeRelation, double)>()));
    }

    [Fact]
    public void Oncelik_dogrulamasi()
    {
        Assert.Null(OutcomePriorities.Validate(new[] { 1, 2, 3, 3 }));
        Assert.NotNull(OutcomePriorities.Validate(new[] { 1, 1 }));
        Assert.NotNull(OutcomePriorities.Validate(new[] { 1, 2, 2 }));
        Assert.NotNull(OutcomePriorities.Validate(new[] { 0 }));
        Assert.NotNull(OutcomePriorities.Validate(new[] { 4 }));
    }

    [Fact]
    public void Yz_kod_sirasi_oncelige_cevrilir()
    {
        Assert.Equal(new[] { 1, 2, 3, 3 }, Enumerable.Range(0, 4).Select(OutcomePriorities.FromOrder).ToArray());
        Assert.Equal(OutcomeRelation.Primary, OutcomePriorities.RelationOf(1));
        Assert.Equal(OutcomeRelation.Secondary, OutcomePriorities.RelationOf(2));
        Assert.Equal(OutcomeRelation.Secondary, OutcomePriorities.RelationOf(3));
    }

    [Fact]
    public void Normalize_fazla_1_ve_2_alt_onceligine_iner()
    {
        Assert.Equal(new[] { 1, 2, 3, 3 }, OutcomePriorities.Normalize(new[] { 1, 1, 2, 3 }));
        Assert.Equal(new[] { 1, 2, 3 }, OutcomePriorities.Normalize(new[] { 1, 2, 2 }));
    }

    [Fact]
    public void Soru_listesi_oncelikli_yazilir()
    {
        Assert.Equal("1(1), 5(2), 9(3)", OutcomePriorities.QuestionList(new[] { 1, 5, 9 }, new[] { 1, 2, 3 }));
        Assert.Equal("1, 5", OutcomePriorities.QuestionList(new[] { 1, 5 }, null));
    }
}

public class OutcomeCalculatorTests
{
    private static OutcomeQuestionInput Q(string b, int no, double w, double pts, double rate, OutcomeRelation r = OutcomeRelation.Primary) => new(b, no, r, w, pts, rate);
    private static readonly OutcomeBookletInfo[] A30 = { new("A", 30) };

    [Fact]
    public void Agirlikli_formul_uygulanir()
    {
        // S1: 10 puan, ağırlık 1, %80; S2: 10 puan, ağırlık 0.3, %40 → (10*1*80 + 10*.3*40) / (10 + 3) = 920/13
        var r = OutcomeCalculator.Calculate(new[] { Q("A", 1, 1, 10, 80), Q("A", 2, 0.3, 10, 40, OutcomeRelation.Secondary) }, A30);
        Assert.Equal(Math.Round(920.0 / 13, 1), r.SuccessRate);
        Assert.Equal(2, r.MeasuringQuestionCount);
        Assert.Equal(13, r.TotalPoints);
        Assert.Equal(30, r.RelatedStudentCount);
        Assert.Equal(OutcomeStatus.Ok, r.Status);
        Assert.Equal(2, r.Rows.Count);
        Assert.Equal(Math.Round(10 * 0.3 * 40 / 100, 3), r.Rows[1].Contribution);
    }

    [Fact]
    public void Oncelikten_gelen_agirliklarla_sonuc()
    {
        // S1 (10 puan, %50): ÖÇ1 1. öncelik, ÖÇ2 2. öncelik → 0,6 / 0,4. S2 (10 puan, %100): ÖÇ1 tek → 1,0
        var w1 = OutcomeWeights.FromPriorities(new[] { 1, 2 });
        var oc1 = OutcomeCalculator.Calculate(new[]
        {
            new OutcomeQuestionInput("A", 1, OutcomeRelation.Primary, w1[0], 10, 50, 1),
            new OutcomeQuestionInput("A", 2, OutcomeRelation.Primary, 1.0, 10, 100, 1),
        }, A30);
        // (10*0,6*50 + 10*1*100) / (6 + 10) = 1300/16 = 81,25
        Assert.Equal(Math.Round(1300.0 / 16, 1), oc1.SuccessRate);
        Assert.Equal(16, oc1.TotalPoints);
        var oc2 = OutcomeCalculator.Calculate(new[] { new OutcomeQuestionInput("A", 1, OutcomeRelation.Secondary, w1[1], 10, 50, 2) }, A30);
        Assert.Equal(50, oc2.SuccessRate);
        Assert.Equal(4, oc2.TotalPoints);
        Assert.Equal(2, oc2.Rows[0].Priority);
    }

    [Fact]
    public void Hic_olculmeyen_cikti_olculmedi_az_ogrenci_yetersiz_veri()
    {
        Assert.Equal(OutcomeStatus.NotMeasured, OutcomeCalculator.Calculate(Array.Empty<OutcomeQuestionInput>(), A30).Status);
        Assert.Null(OutcomeCalculator.Calculate(Array.Empty<OutcomeQuestionInput>(), A30).SuccessRate);
        var few = OutcomeCalculator.Calculate(new[] { Q("A", 1, 1, 5, 50) }, new[] { new OutcomeBookletInfo("A", 4) });
        Assert.Equal(OutcomeStatus.InsufficientData, few.Status);
        Assert.Equal(50, few.SuccessRate);
        Assert.Equal(OutcomeStatus.Ok, OutcomeCalculator.Calculate(new[] { Q("A", 1, 1, 5, 50) }, new[] { new OutcomeBookletInfo("A", 5) }).Status);
    }

    [Fact]
    public void Kitapciklar_ogrenci_sayisiyla_agirliklandirilir()
    {
        var r = OutcomeCalculator.Calculate(new[] { Q("A", 1, 1, 5, 100), Q("B", 7, 1, 5, 0) },
            new[] { new OutcomeBookletInfo("A", 30), new OutcomeBookletInfo("B", 10) });
        Assert.Equal(75, r.SuccessRate);
        Assert.Equal(40, r.RelatedStudentCount);
    }

    [Fact]
    public void Cift_sayim_olmaz_sorunun_agirliklari_toplami_1_ise_puan_bir_kez_sayilir()
    {
        // S1 (10 puan) iki çıktıya 0.7 / 0.3 bağlı; S2 (10 puan) yalnız bir çıktıya.
        var q1a = Q("A", 1, 0.7, 10, 60); var q1b = Q("A", 1, 0.3, 10, 60, OutcomeRelation.Secondary); var q2 = Q("A", 2, 1, 10, 100);
        var oc1 = OutcomeCalculator.Calculate(new[] { q1a, q2 }, A30);
        var oc2 = OutcomeCalculator.Calculate(new[] { q1b }, A30);
        // çıktılara dağıtılan toplam puan = soruların puanı toplamı (20); fazlası yok
        Assert.Equal(20, oc1.TotalPoints + oc2.TotalPoints);
        // katkılar toplamı = soruların gerçekte kazanılan puanı (10*0.6 + 10*1.0 = 16)
        Assert.Equal(16, Math.Round(oc1.Rows.Sum(x => x.Contribution) + oc2.Rows.Sum(x => x.Contribution), 6));
    }
}

public class BolognaDiffTests
{
    private static LearningOutcome O(int id, string course, string code, string desc, int v = 1, bool active = true) =>
        new() { Id = id, CourseCode = course, Code = code, Description = desc, Version = v, IsActive = active };

    private static BolognaOutcomeRow S(string c, string code, string d) => new(c, code, d);

    private static BolognaDiffResult Compute(List<LearningOutcome> existing, params BolognaOutcomeRow[] src) =>
        BolognaDiff.Compute(Array.Empty<BolognaCourse>(), src, Array.Empty<ExistingCourseInfo>(), existing);

    [Fact]
    public void Yeni_degisen_kaldirilan_bulunur()
    {
        var existing = new List<LearningOutcome> { O(1, "BIL101", "ÖÇ1", "eski"), O(2, "BIL101", "ÖÇ2", "aynı"), O(3, "BIL101", "ÖÇ9", "kalkacak") };
        var diff = Compute(existing,
            S("BIL101", "ÖÇ1", "yeni açıklama"), S("BIL101", "ÖÇ2", "aynı"), S("BIL101", "ÖÇ3", "tamamen yeni"));
        Assert.Contains(diff.Outcomes, o => o.OutcomeCode == "ÖÇ1" && o.Kind == DiffKind.Changed && o.OldDescription == "eski" && o.NewDescription == "yeni açıklama");
        Assert.Contains(diff.Outcomes, o => o.OutcomeCode == "ÖÇ3" && o.Kind == DiffKind.New);
        Assert.Contains(diff.Outcomes, o => o.OutcomeCode == "ÖÇ9" && o.Kind == DiffKind.Removed);
        Assert.DoesNotContain(diff.Outcomes, o => o.OutcomeCode == "ÖÇ2");
    }

    [Fact]
    public void Kaynakta_cikti_olmayan_dersin_ciktilari_kaldirilmis_sayilmaz()
    {
        var diff = Compute(new() { O(1, "XYZ999", "ÖÇ1", "elle girilmiş") }, S("BIL101", "ÖÇ1", "x"));
        Assert.DoesNotContain(diff.Outcomes, o => o.CourseCode == "XYZ999");
    }

    [Fact]
    public void Degisiklik_eski_kaydi_bozmaz_eski_pasif_yeni_surum_eklenir()
    {
        var old = O(1, "BIL101", "ÖÇ1", "eski açıklama");
        var existing = new List<LearningOutcome> { old };
        // sınav bağlantısı eski kayda bağlı (id 1)
        var examLinkOutcomeId = old.Id;
        var diff = Compute(existing, S("BIL101", "ÖÇ1", "yeni açıklama"));
        var added = BolognaDiff.ApplyOutcomes(existing, diff.Outcomes, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal("eski açıklama", old.Description);           // yerinde güncellenmedi
        Assert.Equal(1, old.Version);
        Assert.False(old.IsActive);                                  // pasif oldu
        Assert.Equal(examLinkOutcomeId, existing.Single(x => x.Id == examLinkOutcomeId).Id);
        var nv = Assert.Single(added);
        Assert.Equal(2, nv.Version);
        Assert.True(nv.IsActive);
        Assert.Equal("yeni açıklama", nv.Description);

        // aynı değişiklik ikinci kez uygulanınca (bayat) bir şey eklenmez
        existing.AddRange(added);
        Assert.Empty(BolognaDiff.ApplyOutcomes(existing, diff.Outcomes, DateTime.UtcNow));
        Assert.Equal(1, existing.Count(x => x.IsActive));
    }

    [Fact]
    public void Kaldirilan_silinmez_pasiflestirilir_ve_sonra_yeniden_gelirse_surum_artar()
    {
        var o = O(5, "BIL101", "ÖÇ4", "x");
        var existing = new List<LearningOutcome> { o };
        var diff = Compute(existing, S("BIL101", "ÖÇ1", "baska"));
        BolognaDiff.ApplyOutcomes(existing, diff.Outcomes.Where(d => d.Kind == DiffKind.Removed), DateTime.UtcNow);
        Assert.False(o.IsActive);
        Assert.Contains(existing, e => e.Id == 5);

        var again = Compute(existing, S("BIL101", "ÖÇ4", "x"));
        var added = BolognaDiff.ApplyOutcomes(existing, again.Outcomes, DateTime.UtcNow);
        Assert.Equal(2, Assert.Single(added).Version);
    }

    [Fact]
    public void Sinavda_kullanilan_cikti_isaretlenir()
    {
        var existing = new List<LearningOutcome> { O(1, "BIL101", "ÖÇ1", "eski") };
        var diff = BolognaDiff.Compute(Array.Empty<BolognaCourse>(), new[] { new BolognaOutcomeRow("BIL101", "ÖÇ1", "yeni") },
            Array.Empty<ExistingCourseInfo>(), existing, new HashSet<int> { 1 });
        Assert.True(diff.Outcomes.Single().UsedInExams);
    }

    [Fact]
    public void Ders_bilgisi_alan_bazinda_eski_yeni_karsilastirilir()
    {
        var src = new[] { new BolognaCourse("BIL101", "Giriş", 1, 3, 5), new BolognaCourse("MAT101", "Matematik", 1, 4, 6) };
        var ex = new[] { new ExistingCourseInfo("BIL101", "Eski Ad", "2026-2027", null, 5, null) };
        var diff = BolognaDiff.Compute(src, Array.Empty<BolognaOutcomeRow>(), ex, new List<LearningOutcome>());
        var changed = diff.Courses.Single(c => c.CourseCode == "BIL101");
        Assert.Equal(DiffKind.Changed, changed.Kind);
        Assert.Contains(changed.Fields, f => f.Field == "Ders adı" && f.Old == "Eski Ad" && f.New == "Giriş");
        Assert.Contains(changed.Fields, f => f.Field == "Kredi" && f.Old == "—" && f.New == "3");
        Assert.DoesNotContain(changed.Fields, f => f.Field == "AKTS");
        var nw = diff.Courses.Single(c => c.CourseCode == "MAT101");
        Assert.Equal(DiffKind.New, nw.Kind);
        Assert.False(nw.Applicable);
    }

    [Fact]
    public void Elle_duzenleme_kullanildiysa_yeni_surum_kullanilmadiysa_yerinde()
    {
        var a = O(1, "BIL101", "ÖÇ1", "eski");
        var (cur, created) = BolognaDiff.EditOutcome(a, "ÖÇ1", "değişti", usedInCompletedExam: false, maxVersionOfChain: 1, DateTime.UtcNow);
        Assert.False(created);
        Assert.Same(a, cur);
        Assert.Equal("değişti", a.Description);

        var b = O(2, "BIL101", "ÖÇ2", "eski");
        var (cur2, created2) = BolognaDiff.EditOutcome(b, "ÖÇ2", "yeni", usedInCompletedExam: true, maxVersionOfChain: 1, DateTime.UtcNow);
        Assert.True(created2);
        Assert.Equal("eski", b.Description);
        Assert.False(b.IsActive);
        Assert.Equal(2, cur2.Version);
        Assert.Equal("yeni", cur2.Description);

        var (same, c3) = BolognaDiff.EditOutcome(cur2, "ÖÇ2", "yeni", true, 2, DateTime.UtcNow);
        Assert.False(c3);
        Assert.Same(cur2, same);
    }

    [Fact]
    public void Csv_okuyucu_ders_ve_cikti_satirlarini_okur()
    {
        var courses = CsvBolognaSource.ParseCourses(new[] { "DersKodu;DersAdı;Yarıyıl;Kredi;AKTS", "bil101;Giriş;1;3;5", "bozuk;x", "MAT;Mat;2;3,5;6" });
        Assert.Equal(2, courses.Count);
        Assert.Equal("BIL101", courses[0].CourseCode);
        Assert.Equal(3.5, courses[1].Credit);
        var outs = CsvBolognaSource.ParseOutcomes(new[] { "DersKodu;OCKodu;Aciklama", "BIL101;ÖÇ1;a;b" });
        Assert.Equal("a;b", outs.Single().Description);
    }
}

public class SuggestionValidatorTests
{
    private static Dictionary<int, QuestionFacts> Facts() => new()
    {
        [7] = new(7, 32, 45, false),   // yanlış şık doğru şıktan fazla
        [12] = new(12, 40, 20, false),
        [3] = new(3, 90, 5, false),
        [5] = new(5, 100, 0, true),    // iptal
    };
    private static Dictionary<string, HashSet<int>> Oc() => new() { ["ÖÇ2"] = new() { 7, 12 }, ["ÖÇ3"] = new() { 3 } };

    private static SuggestionValidation V(params RawSuggestion[] raw) => SuggestionValidator.Validate(raw, Facts(), Oc(), true);
    private static RawSuggestion R(string kind, double? rate, int[] qs, params string[] codes) => new(kind, "Metin", qs.ToList(), rate, codes.ToList());

    [Fact]
    public void Gecerli_oneri_kabul_edilir()
    {
        var v = V(R("konu_tekrari", 32, new[] { 7 }, "ÖÇ2"));
        var a = Assert.Single(v.Accepted);
        Assert.Equal(32, a.Rate);
        Assert.Null(a.Note);
    }

    [Fact]
    public void Olmayan_soru_numarasi_atilir()
    {
        var v = V(R("konu_tekrari", 30, new[] { 99 }));
        Assert.Empty(v.Accepted);
        Assert.Contains("99", Assert.Single(v.Rejected).Reason);
    }

    [Fact]
    public void Oran_2_puandan_fazla_saparsa_gercek_degerle_duzeltilir()
    {
        var v = V(R("ornek_soru", 50, new[] { 7, 12 }, "ÖÇ2"));
        var a = Assert.Single(v.Accepted);
        Assert.Equal(36, a.Rate);                       // (32 + 40) / 2
        Assert.Contains("oran düzeltildi", a.Note);
        // ±2 içinde ise olduğu gibi kalır
        Assert.Null(Assert.Single(V(R("ornek_soru", 37.5, new[] { 7, 12 }, "ÖÇ2")).Accepted).Note);
    }

    [Fact]
    public void Soru_ifadesi_yalniz_yanlis_sik_dogrudan_fazlaysa_kabul_edilir()
    {
        Assert.Single(V(R("soru_ifadesi", 32, new[] { 7 })).Accepted);
        var v = V(R("soru_ifadesi", 40, new[] { 12 }));      // yanlış %20 < doğru %40
        Assert.Empty(v.Accepted);
        Assert.Single(v.Rejected);
        // açık uçluda hiç kabul edilmez
        Assert.Empty(SuggestionValidator.Validate(new[] { R("soru_ifadesi", 32, new[] { 7 }) }, Facts(), Oc(), false).Accepted);
    }

    [Fact]
    public void Cikti_kodu_o_sorulara_bagli_degilse_atilir()
    {
        var v = V(R("konu_tekrari", 32, new[] { 7 }, "ÖÇ3"));   // ÖÇ3 yalnız S3'e bağlı
        Assert.Empty(v.Accepted);
        Assert.Contains("ÖÇ3", v.Rejected[0].Reason);
        Assert.Empty(V(R("konu_tekrari", 32, new[] { 7 }, "ÖÇ9")).Accepted);
    }

    [Fact]
    public void Iptal_soru_bos_metin_ve_tekrar_atilir_tur_bilinmiyorsa_diger()
    {
        Assert.Empty(V(R("konu_tekrari", 100, new[] { 5 })).Accepted);
        Assert.Empty(V(new RawSuggestion("diger", "  ", new(), null, new())).Accepted);
        var v = V(R("konu_tekrari", 32, new[] { 7 }), R("konu_tekrari", 32, new[] { 7 }));
        Assert.Single(v.Accepted);
        Assert.Single(v.Rejected);
        var d = Assert.Single(V(R("uydurma_tur", 90, new[] { 3 })).Accepted);
        Assert.Equal("diger", d.Kind);
        Assert.Empty(V(R("konu_tekrari", 90, Array.Empty<int>())).Accepted);   // soru gerekli
        Assert.Single(V(R("diger", null, Array.Empty<int>())).Accepted);        // genel öneri
    }

    [Fact]
    public void Eksik_oran_gercek_degerle_doldurulur()
    {
        var a = Assert.Single(V(R("konu_tekrari", null, new[] { 3 }, "ÖÇ3")).Accepted);
        Assert.Equal(90, a.Rate);
        Assert.NotNull(a.Note);
    }
}

public class AnonymizerTests
{
    [Fact]
    public void Ogrenci_numaralari_temizlenir()
    {
        Assert.Equal("Öğrenci [NO] ve [NO] başarılı; 1234567 kalır, 2024 de.", Anonymizer.Clean("Öğrenci 201912345 ve 20191234567 başarılı; 1234567 kalır, 2024 de."));
    }

    [Fact]
    public void Sinif_listesindeki_adlar_her_siralamada_ve_buyuk_kucuk_harf_farkiyla_temizlenir()
    {
        var names = new[] { "Ayşe Yılmaz", "IŞIK DEMİR" };
        var r = Anonymizer.Clean("ayşe yılmaz sınavda, YILMAZ AYŞE de; Işık Demir ve ışık demir", names);
        Assert.DoesNotContain("yılmaz", r, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Demir", r, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[ÖĞRENCİ]", r);
        Assert.Equal(4, r.Split("[ÖĞRENCİ]").Length - 1);
    }

    [Fact]
    public void Tek_sozcuk_ve_ortak_kelimeler_dokunulmaz()
    {
        var r = Anonymizer.Clean("Can ve Deniz sorusu: deniz suyu nedir?", new[] { "Can Deniz" });
        Assert.Equal("Can ve Deniz sorusu: deniz suyu nedir?", r);   // "Can Deniz" ardışık değil → eşleşmez; tek sözcük silinmez
        Assert.Equal("[ÖĞRENCİ] başarılı", Anonymizer.Clean("Can Deniz başarılı", new[] { "Can Deniz" }));
    }

    [Fact]
    public void Bos_ve_isimsiz_metin_bozulmaz()
    {
        Assert.Equal("", Anonymizer.Clean(""));
        Assert.Equal("S1: %32 doğru", Anonymizer.Clean("S1: %32 doğru", Array.Empty<string>()));
    }
}

public class AiAnswerKeyTests
{
    private static AiKeyRawQuestion Raw(int? no, string? correct, double? pts = null, bool unreadable = false, params string[] opts) =>
        new(no, "metin", opts.ToList(), correct, pts, unreadable, unreadable ? "bulanık" : null);

    [Fact]
    public void Gecerli_cevap_ve_puan_korunur_gecersiz_null_yapilir_ve_uyarilir()
    {
        var (qs, warns) = AiAnswerKey.Normalize(new[]
        {
            Raw(1, "c", 5, false, "a", "b", "c", "d"),
            Raw(2, "Z", -3, false, "a", "b"),
            Raw(3, "E", null, false, "a", "b", "c", "d"),   // şık sayısını aşıyor
            Raw(4, null, null, false, "a", "b"),
        }, 4);
        Assert.Equal("C", qs[0].Correct);
        Assert.Equal(5, qs[0].Points);
        Assert.Null(qs[1].Correct);
        Assert.Null(qs[1].Points);
        Assert.NotNull(qs[1].Warning);
        Assert.Null(qs[2].Correct);
        Assert.Null(qs[3].Correct);          // belgede yoksa tahmin edilmez
        Assert.Null(qs[3].Warning);
        Assert.Empty(warns);
    }

    [Fact]
    public void Okunamayan_sorunun_cevabi_guvenilmez_eksik_numaralar_sari_satir_olarak_eklenir()
    {
        var (qs, warns) = AiAnswerKey.Normalize(new[] { Raw(1, "A", null, true, "a", "b"), Raw(1, "B"), Raw(null, "A"), Raw(4, "D", 2, false, "a", "b", "c", "d") }, 5);
        Assert.Equal(5, qs.Count);
        Assert.True(qs[0].Unreadable);
        Assert.Null(qs[0].Correct);
        Assert.NotNull(qs[0].Warning);
        Assert.All(new[] { 1, 2, 4 }, i => Assert.True(qs[i].Unreadable));   // 2., 3. ve 5. soru belgede yok
        Assert.False(qs[3].Unreadable);
        Assert.Contains(warns, w => w.Contains("birden fazla"));
        Assert.Contains(warns, w => w.Contains("bulunamadı"));
    }

    [Fact]
    public void Fazla_numarali_sorular_icin_uyari()
    {
        var (_, warns) = AiAnswerKey.Normalize(new[] { Raw(1, "A"), Raw(2, "B") }, 1);
        Assert.Contains(warns, w => w.Contains("fazla"));
    }

    [Fact]
    public void Docx_metninde_gorsel_denklem_tablo_ve_kod_yer_tutuculari_korunur()
    {
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"";
        var body = "<w:p><w:r><w:t>1. Şekle bakınız</w:t></w:r><w:r><w:drawing/></w:r></w:p>" +
                   "<w:p><w:r><w:t>2. Değer: </w:t></w:r><m:oMath><m:r><m:t>x</m:t></m:r><m:r><m:t>+1</m:t></m:r></m:oMath></w:p>" +
                   "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>a</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>b</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
                   "<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Consolas\"/></w:rPr><w:t>int x = 5;</w:t></w:r></w:p>";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), new UTF8Encoding(false));
            w.Write($"<?xml version=\"1.0\"?><w:document {ns}><w:body>{body}</w:body></w:document>");
        }
        var text = DocxQuestionParser.ExtractText(ms.ToArray());
        Assert.Contains("[GÖRSEL]", text);
        Assert.Contains("[DENKLEM: x+1]", text);
        Assert.Contains("[TABLO] a", text);
        Assert.Contains("[KOD] int x = 5;", text);
    }
}

public class YzGeminiTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public string? LastBody;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            LastBody = r.Content == null ? null : await r.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"ok\":true}"}]}}],"modelVersion":"gemini-3.8-flash-001"}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FakeSupport : AiSupport
    {
        public bool Enabled = true;
        public List<(string Feature, string Model, string? Version, int PromptChars, int ResponseChars, bool Ok, string? Code)> Logs = new();
        public List<string?> Keys = new();
        public FakeSupport() : base(null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AiSupport>.Instance) { }
        public override Task<bool> IsEnabledAsync() => Task.FromResult(Enabled);
        public override Task LogAsync(string feature, string model, string? modelVersion, int promptChars, int responseChars, bool success, string? errorCode,
            long durationMs = 0, string? errorMessage = null, string? apiKey = null)
        {
            Logs.Add((feature, model, modelVersion, promptChars, responseChars, success, errorCode));
            Keys.Add(apiKey);
            return Task.CompletedTask;
        }
    }

    private static (GeminiService, FakeHandler, FakeSupport) Make()
    {
        var h = new FakeHandler();
        var sup = new FakeSupport();
        var svc = new GeminiService(new HttpClient(h), new GeminiOptions { ApiKey = "k", FallbackModels = "" },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GeminiService>.Instance, sup);
        return (svc, h, sup);
    }

    private static readonly JsonObject Schema = new() { ["type"] = "OBJECT" };

    [Fact]
    public async Task Istem_gonderilmeden_once_kimliksizlestirilir()
    {
        var (svc, h, _) = Make();
        await svc.GenerateJsonAsync("Öğrenci 201912345 (Ayşe Yılmaz) için", Schema, studentNames: new[] { "Ayşe Yılmaz" });
        var sent = JsonNode.Parse(h.LastBody!)!["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>();
        Assert.Equal("Öğrenci [NO] ([ÖĞRENCİ]) için", sent);
    }

    [Fact]
    public async Task Her_cagri_model_ve_surumle_kaydedilir()
    {
        var (svc, _, sup) = Make();
        var res = await svc.GenerateJsonAsync("istem", Schema, feature: "sinav_analizi");
        var log = Assert.Single(sup.Logs);
        Assert.Equal("sinav_analizi", log.Feature);
        Assert.Equal("gemini-3.8-flash", log.Model);
        Assert.Equal("gemini-3.8-flash-001", log.Version);
        Assert.Equal("gemini-3.8-flash-001", res.ModelVersion);
        Assert.True(log.Ok);
        Assert.Equal(5, log.PromptChars);
        Assert.True(log.ResponseChars > 0);
    }

    [Fact]
    public async Task Yz_kapaliysa_istek_gitmez_ve_AI_DISABLED_doner()
    {
        var (svc, h, sup) = Make();
        sup.Enabled = false;
        var ex = await Assert.ThrowsAsync<ApiException>(() => svc.GenerateJsonAsync("x", Schema));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("AI_DISABLED", ex.Code);
        Assert.Equal(0, h.Calls);
    }

    [Fact]
    public async Task Pdf_eki_inline_data_olarak_gonderilir()
    {
        var (svc, h, _) = Make();
        await svc.GenerateJsonAsync("x", Schema, attachments: new[] { new GeminiAttachment("application/pdf", new byte[] { 1, 2, 3 }) });
        Assert.Contains("\"inline_data\":{\"mime_type\":\"application/pdf\",\"data\":\"AQID\"}", h.LastBody);
    }
}

public class YzGuvenceTests
{
    /// <summary>Yapay zekâ servisleri not alanlarını okumaz/değiştirmez: hiçbiri puan, not ya da yeniden hesaplama çağrısı içermez.</summary>
    [Fact]
    public void Yapay_zeka_kodu_notlara_dokunmaz()
    {
        var root = AppContext.BaseDirectory;
        while (root != null && !Directory.Exists(Path.Combine(root, "SinavDegerlendirme.Api", "Services"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var forbidden = new[] { "FinalScore", "RawScore", "ManualScore", "QuestionScores", ".Bonus", "Recalculate(", "CommonBonus", "TotalPoints =", "QuestionPoints =" };
        var files = new[]
        {
            "Services/GeminiService.cs", "Services/AutoMatchService.cs", "Services/ExamAnalysisService.cs", "Services/AnswerKeyAiService.cs",
            "Services/AiSupport.cs", "Logic/SuggestionValidator.cs", "Logic/AiAnswerKey.cs", "Logic/Anonymizer.cs", "Logic/OutcomeCalculator.cs",
        };
        foreach (var f in files)
        {
            var text = File.ReadAllText(Path.Combine(root!, "SinavDegerlendirme.Api", f));
            foreach (var word in forbidden)
                Assert.False(text.Contains(word), $"{f} not alanına dokunuyor gibi görünüyor: {word}");
        }
    }
}

public class YzSemaTests
{
    /// <summary>EF modeli kurulabilir ve yeni tablo/sütunların hepsi SchemaUpgrade'de (EF adlarıyla birebir) tanımlıdır.</summary>
    [Fact]
    public void Yeni_tablo_ve_sutunlar_SchemaUpgrade_ile_ayni_adlarda()
    {
        var opts = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<SinavDegerlendirme.Api.Data.AppDbContext>()
            .UseNpgsql("Host=localhost;Database=x").Options;
        using var db = new SinavDegerlendirme.Api.Data.AppDbContext(opts);
        var model = db.Model;
        var field = typeof(SinavDegerlendirme.Api.Data.SchemaUpgrade).GetField("Statements", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var sql = string.Join("\n", (string[])field.GetValue(null)!);

        foreach (var type in new[] { typeof(AiRequestLog), typeof(ImprovementSuggestion) })
        {
            var et = model.FindEntityType(type)!;
            Assert.Contains($"CREATE TABLE IF NOT EXISTS \"{et.GetTableName()}\"", sql);
            foreach (var p in et.GetProperties())
                Assert.True(sql.Contains($"\"{p.GetColumnName()}\""), $"{et.GetTableName()}.{p.GetColumnName()} SchemaUpgrade'de yok");
        }
        var added = new (Type T, string[] Props)[]
        {
            (typeof(Course), new[] { "Credit", "Ects", "CurriculumSemester", "OutcomeThreshold" }),
            (typeof(LearningOutcome), new[] { "Version", "ValidFrom", "IsActive" }),
            (typeof(QuestionOutcome), new[] { "Priority", "Relation", "Weight", "Rationale", "Source", "ApprovedByUserId", "ApprovedAt" }),
            (typeof(Exam), new[] { "AnswerKeyAiSourced", "AnswerKeyApprovedAt", "AnswerKeyApprovedBy", "InstructorEvaluation" }),
            (typeof(SystemSettings), new[] { "OutcomeThreshold", "AiEnabled" }),
        };
        foreach (var (t, props) in added)
        {
            var et = model.FindEntityType(t)!;
            foreach (var name in props)
            {
                Assert.NotNull(et.FindProperty(name));
                Assert.Contains($"ALTER TABLE \"{et.GetTableName()}\" ADD COLUMN IF NOT EXISTS \"{name}\"", sql);
            }
        }
    }
}
