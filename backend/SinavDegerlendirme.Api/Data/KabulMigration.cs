using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;
using SinavDegerlendirme.Api.Services;

namespace SinavDegerlendirme.Api.Data;

/// <summary>
/// [KABUL] Tek seferlik veri taşıması. Eski sürüm bulanık (Fuzzy: numara farkı 1 / isim) eşleşmeleri kullanıcı onayı olmadan
/// uyguluyordu. Yeni sürümde bu eşleşmeler 3. adımda öneri olarak sunulur ve onay bekler. Tamamlanmamış (CompletedStep &lt; 5)
/// sınavlardaki Fuzzy eşleşmeler çözülür; öneri bir sonraki 3. adım görünümünde kendiliğinden yeniden üretilir.
/// Tamamlanmış sınavlara dokunulmaz (arşiv sonuçları değişmez). Yeni kodun hiçbir yolu Fuzzy yazmaz (yalnızca Exact/Manual).
/// </summary>
public static class KabulMigration
{
    public static async Task RunAsync(AppDbContext db, ILogger logger)
    {
        const string name = "2026-11-kabul-fuzzy-unconfirmed";
        var done = await db.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM "__SchemaMarkers" WHERE "Name" = {0}""", name).SingleAsync();
        if (done > 0) return;

        var exams = await ExamService.IncludeAll(db.Exams)
            .Where(e => e.CompletedStep < 5 && e.Results.Any(r => r.MatchStatus == MatchStatus.Fuzzy))
            .ToListAsync();
        int n = 0;
        foreach (var exam in exams)
        {
            foreach (var r in exam.Results.Where(r => r.MatchStatus == MatchStatus.Fuzzy))
            {
                r.OpticalRecordId = null;
                r.MatchStatus = MatchStatus.None;
                // 3. adım (SaveMatchingAsync) ile aynı kural: karmada açık uçlu puanı olan öğrenci girmiş sayılır
                r.Absent = !(exam.Method == ExamMethod.Mixed && r.QuestionScores.Any(x => x != 0));
                n++;
            }
            ExamService.Recalculate(exam);
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""INSERT INTO "__SchemaMarkers" ("Name") VALUES ({0})""", name);
        logger.LogInformation("Tek seferlik düzeltme uygulandı: {Name} ({Count} eşleşme onay bekliyor)", name, n);
    }
}
