using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Services;

public class JwtOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "SinavDegerlendirme";
    public int ExpiresHours { get; set; } = 8;
}

public class TokenService
{
    public const string MustChangeClaim = "mcp";
    // [YONETIM] Yönetim paneli oturumları ayrı bir şema ile doğrulanır: farklı hedef (audience) ve ana anahtardan türetilmiş
    // ayrı imza anahtarı. Ana sitenin belirteci panelde, panelin belirteci ana sitede geçmez.
    public const string SysAdminScheme = "SysAdmin";
    public const string SysAdminIdClaim = "sa_id";
    public static string SysAdminAudience(JwtOptions o) => o.Issuer + ".Yonetim";
    public static byte[] SysAdminKey(JwtOptions o) =>
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(o.Key + "|yonetim-paneli"));

    /// <summary>[YONETIM] Yönetim paneli belirteci (akademik kullanıcı kimliği taşımaz; NameIdentifier yoktur).</summary>
    public string CreateSysAdmin(SystemAdmin a)
    {
        var claims = new List<Claim>
        {
            new(SysAdminIdClaim, a.Id.ToString()),
            new(ClaimTypes.Name, "Sistem yöneticisi: " + (string.IsNullOrWhiteSpace(a.FullName) ? a.Username : a.FullName)),
            new(MustChangeClaim, a.MustChangePassword ? "1" : "0"),
            new(JwtRegisteredClaimNames.Iat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: SysAdminAudience(_options),
            claims: claims,
            expires: DateTime.UtcNow.AddHours(_options.ExpiresHours),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(SysAdminKey(_options)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
    private readonly JwtOptions _options;

    public TokenService(JwtOptions options) => _options = options;

    public string Create(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(MustChangeClaim, user.MustChangePassword ? "1" : "0"),
            // [KABUL] Veritabanı geri yüklendiğinde eski oturumlar bu zamana göre geçersiz sayılır
            new(JwtRegisteredClaimNames.Iat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Issuer,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(_options.ExpiresHours),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
