using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

public class TokenOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "Riflo";
    public string Audience { get; set; } = "Riflo";
}

/// <summary>Makes the signed login token (JWT) that the API accepts.</summary>
public class TokenService(IOptions<TokenOptions> options)
{
    public const string StampClaim = "stamp";
    public const string DisplayClaim = "display";
    public const string LangClaim = "lang";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    public string Create(User user)
    {
        var o = options.Value;
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(DisplayClaim, user.DisplayName),
            new Claim(LangClaim, user.Lang.Trim()),
            new Claim(StampClaim, user.SecurityStamp)
        };
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.Key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(o.Issuer, o.Audience, claims, expires: DateTime.UtcNow.Add(Lifetime), signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>A random signing key made once and kept on the server (used when Jwt:Key is not configured).</summary>
    public static string LocalKey(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "jwt.key");
        if (File.Exists(path))
        {
            string saved = File.ReadAllText(path).Trim();
            if (saved.Length >= 32) return saved;
        }
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        File.WriteAllText(path, key);
        return key;
    }
}
