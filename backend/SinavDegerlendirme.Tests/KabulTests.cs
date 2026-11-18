using SinavDegerlendirme.Api.Logic;
using Xunit;

namespace SinavDegerlendirme.Tests;

/// <summary>[KABUL] Not değişikliğini geri alma ve yedek kuralları.</summary>
public class KabulTests
{
    private static readonly Guid B1 = Guid.NewGuid(), B2 = Guid.NewGuid();

    private static ChangeRow Row(int id, Guid b, int? rid, string no, string field, string? o, string? n) => new(id, b, rid, no, field, o, n);

    [Fact]
    public void Geri_alma_planı_eski_değerleri_verir()
    {
        var batch = new[] { Row(1, B1, 10, "101", "Bonus", "0", "5"), Row(2, B1, 10, "101", "QuestionScore[2]", "3", "8") };
        string? Cur(ChangeRow c) => c.Field == "Bonus" ? "5" : "8";
        var plan = GradeUndoLogic.Plan(batch, batch, Cur);
        Assert.True(plan.Ok);
        Assert.Equal(new[] { "0", "3" }, plan.Ops.Select(o => o.Restore).ToArray());
    }

    [Fact]
    public void Sonradan_değişen_alan_çakışma_verir()
    {
        var batch = new[] { Row(1, B1, 10, "101", "Bonus", "0", "5") };
        var all = batch.Append(Row(3, B2, 10, "101", "Bonus", "5", "7")).ToList();
        var plan = GradeUndoLogic.Plan(batch, all, _ => "7");
        Assert.False(plan.Ok);
        Assert.Equal(409, plan.Status);
        Assert.Contains("101", plan.Error);
    }

    [Fact]
    public void Başka_öğrencideki_sonraki_değişiklik_çakışma_sayılmaz()
    {
        var batch = new[] { Row(1, B1, 10, "101", "Bonus", "0", "5") };
        var all = batch.Append(Row(3, B2, 11, "102", "Bonus", "0", "2")).ToList();
        Assert.True(GradeUndoLogic.Plan(batch, all, _ => "5").Ok);
    }

    [Fact]
    public void Şu_anki_değer_beklenenden_farklıysa_çakışma()
    {
        var batch = new[] { Row(1, B1, 10, "101", "Bonus", "0", "5") };
        var plan = GradeUndoLogic.Plan(batch, batch, _ => "9");
        Assert.Equal(409, plan.Status);
    }

    [Fact]
    public void Proje_değişikliği_açık_hata_verir()
    {
        var batch = new[] { Row(1, B1, null, "", "Project:Proje 1", null, "eklendi") };
        var plan = GradeUndoLogic.Plan(batch, batch, _ => null);
        Assert.Equal(400, plan.Status);
        Assert.Contains("proje", plan.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ortak_bonus_geri_alınır_ve_sayı_biçimi_toleranslıdır()
    {
        var batch = new[] { Row(1, B1, null, "", "CommonBonus", "0", "2.5") };
        var plan = GradeUndoLogic.Plan(batch, batch, _ => "2.50");
        Assert.True(plan.Ok);
        Assert.Equal("0", plan.Ops[0].Restore);
    }

    [Fact]
    public void Geri_almanın_kendisi_aynı_alanda_sonraki_değişiklik_sayılır_ikinci_geri_alma_çakışır()
    {
        var batch = new[] { Row(1, B1, 10, "101", "Bonus", "0", "5") };
        var undo = Row(2, B2, 10, "101", "Bonus", "5", "0");
        var plan = GradeUndoLogic.Plan(batch, batch.Append(undo).ToList(), _ => "0");
        Assert.Equal(409, plan.Status);
    }

    [Theory]
    [InlineData("QuestionScore[12]", 12)]
    [InlineData("Bonus", null)]
    [InlineData("QuestionScore[x]", null)]
    public void Soru_numarası_ayrıştırılır(string field, int? expected) => Assert.Equal(expected, GradeUndoLogic.QuestionNo(field));

    [Fact]
    public void Yedek_ad_kalıbı_ve_eskilik_kuralı()
    {
        Assert.True(BackupLogic.IsBackupName("sinav_20261118_0230.dump"));
        Assert.False(BackupLogic.IsBackupName("baska.dump"));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(BackupLogic.Evaluate(now.AddHours(-35), now).Stale);
        var old = BackupLogic.Evaluate(now.AddHours(-37), now);
        Assert.True(old.Stale);
        Assert.NotNull(old.Warning);
        Assert.True(BackupLogic.Evaluate(null, now).Stale);
    }

    // ---- Kabul 8: YZ iyileştirme önerileri gerçek sayısal analizlerle tutarlıdır (sahte öneri listesi + gerçek oranlar)

    // Kabul betiğindeki sentetik sınavın (A kitapçığı) gerçek soru istatistiklerine benzer olgular.
    private static Dictionary<int, QuestionFacts> GercekOlgular() => new()
    {
        [1] = new(1, 91.7, 5.0, false),
        [3] = new(3, 91.7, 5.0, false),
        [5] = new(5, 66.7, 22.0, false),
        [7] = new(7, 47.4, 36.8, false),   // en çok seçilen yanlış şık (36,8) doğrudan (47,4) az: soru ifadesi önerisi geçersiz
        [9] = new(9, 26.3, 52.6, false),   // en çok seçilen yanlış şık doğru şıktan fazla
        [10] = new(10, 15.8, 57.9, false),
    };

    private static Dictionary<string, HashSet<int>> CikitiSorulari() => new()
    {
        ["ÖÇ1"] = new() { 1 },
        ["ÖÇ2"] = new() { 3, 5 },
        ["ÖÇ3"] = new() { 3, 7, 9, 10 },
    };

    private static SuggestionValidation Dogrula(params RawSuggestion[] raw)
        => SuggestionValidator.Validate(raw, GercekOlgular(), CikitiSorulari(), true);

    [Fact]
    public void KabulOneri_oran_gercek_oranla_tutarliysa_kabul_edilir_tutarsizsa_gercek_degerle_duzeltilir()
    {
        var v = Dogrula(
            new RawSuggestion("konu_tekrari", "ÖÇ3 ile ilişkili konulara daha fazla süre ayrılmalı.", new() { 10 }, 15.5, new() { "ÖÇ3" }),
            new RawSuggestion("ornek_soru", "ÖÇ2 için örnek soru çözümü artırılmalı.", new() { 5 }, 40.0, new() { "ÖÇ2" }));
        Assert.Equal(2, v.Accepted.Count);
        var dogru = v.Accepted.Single(a => a.QuestionNos.SequenceEqual(new[] { 10 }));
        Assert.Equal(15.5, dogru.Rate!.Value, 1);          // gerçek oran 15,8'e ±2 içinde: YZ'nin değeri korunur
        Assert.Null(dogru.Note);
        var duzeltilen = v.Accepted.Single(a => a.QuestionNos.SequenceEqual(new[] { 5 }));
        Assert.Equal(66.7, duzeltilen.Rate!.Value, 1);      // YZ %40 demişti, gerçek %66,7
        Assert.Contains("oran düzeltildi", duzeltilen.Note);
    }

    [Fact]
    public void KabulOneri_olmayan_soru_ve_baglanmamis_cikti_reddedilir()
    {
        var v = Dogrula(
            new RawSuggestion("konu_tekrari", "Sınavda olmayan 42. soru.", new() { 42 }, 10, new() { "ÖÇ1" }),
            new RawSuggestion("konu_tekrari", "ÖÇ1 başarısı düşük.", new() { 10 }, 15.8, new() { "ÖÇ1" }));   // S10 ÖÇ1'e bağlı değil
        Assert.Empty(v.Accepted);
        Assert.Equal(2, v.Rejected.Count);
    }

    [Fact]
    public void KabulOneri_soru_ifadesi_yalnizca_yanlis_sik_dogrudan_fazlaysa_kabul_edilir()
    {
        var v = Dogrula(
            new RawSuggestion("soru_ifadesi", "9. sorunun ifadesi incelenmeli; çok öğrenci aynı yanlış şıkkı seçti.", new() { 9 }, 26.3, new() { "ÖÇ3" }),
            new RawSuggestion("soru_ifadesi", "7. sorunun ifadesi incelenmeli.", new() { 7 }, 47.4, new() { "ÖÇ3" }));
        Assert.Single(v.Accepted);
        Assert.Equal(new[] { 9 }, v.Accepted[0].QuestionNos);
        Assert.Single(v.Rejected);
        Assert.Contains("yanlış şık", v.Rejected[0].Reason);
    }
}
