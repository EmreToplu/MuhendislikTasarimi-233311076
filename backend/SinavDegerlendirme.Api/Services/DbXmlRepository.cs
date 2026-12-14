using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace SinavDegerlendirme.Api.Services;

/// <summary>
/// [CANLI] DataProtection anahtar halkasını veritabanında ("DataProtectionKeys" tablosu) tutar.
/// Diski kalıcı olmayan barındırmalarda (Render ücretsiz servis gibi) yeniden başlatmada anahtar halkası kaybolmasın,
/// panelden girilen YZ anahtarları ve geçici şifreler okunabilir kalsın diye kullanılır.
/// DataProtection:KeysDirectory verilmişse (Docker Compose) klasör kullanılır, bu sınıf devreye girmez.
/// </summary>
public sealed class DbXmlRepository : IXmlRepository
{
    private readonly string _connectionString;
    private readonly object _lock = new();
    private bool _tableReady;

    public DbXmlRepository(string connectionString) => _connectionString = connectionString;

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(_connectionString);
        c.Open();
        if (!_tableReady)
        {
            lock (_lock)
            {
                using var cmd = new NpgsqlCommand(
                    """CREATE TABLE IF NOT EXISTS "DataProtectionKeys" ("Id" serial PRIMARY KEY, "FriendlyName" text, "Xml" text NOT NULL)""", c);
                cmd.ExecuteNonQuery();
                _tableReady = true;
            }
        }
        return c;
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("""SELECT "Xml" FROM "DataProtectionKeys" ORDER BY "Id" """, c);
        using var r = cmd.ExecuteReader();
        var list = new List<XElement>();
        while (r.Read()) list.Add(XElement.Parse(r.GetString(0)));
        return list;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("""INSERT INTO "DataProtectionKeys" ("FriendlyName", "Xml") VALUES (@n, @x)""", c);
        cmd.Parameters.AddWithValue("n", (object?)friendlyName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("x", element.ToString(SaveOptions.DisableFormatting));
        cmd.ExecuteNonQuery();
    }
}
