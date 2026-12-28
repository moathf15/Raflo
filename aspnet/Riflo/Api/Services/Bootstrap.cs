using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

/// <summary>
/// Creates the first admin account at start-up when none exists, from configuration (Bootstrap:AdminUserName and
/// Bootstrap:AdminPassword — set them as environment variables or user secrets, never in a committed file).
/// </summary>
public static class Bootstrap
{
    public static async Task EnsureAdminAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var userName = config["Bootstrap:AdminUserName"];
        var password = config["Bootstrap:AdminPassword"];
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (await db.Users.AnyAsync(u => u.Role == Roles.Admin)) return;
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("No admin account yet: open the site on this machine to create it (or set Bootstrap__AdminUserName and Bootstrap__AdminPassword).");
            return;
        }
        if (!AccountRules.ValidUserName(userName) || !AccountRules.ValidPassword(password))
        {
            logger.LogError("Bootstrap admin not created: the user name or password does not meet the account rules.");
            return;
        }
        var user = new User { UserName = userName, UserNameNormalized = AccountRules.NormalizeUserName(userName), DisplayName = "Admin", Role = Roles.Admin };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        logger.LogInformation("Admin account created.");
    }
}

public static class AccountRules
{
    public static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "admin", "administrator", "root", "riflo", "support", "system", "api", "help" };
    public static string NormalizeUserName(string s) => s.Trim().ToLowerInvariant();
    /// <summary>3–30 characters: Latin letters, digits, dot, underscore, dash; starting with a letter.</summary>
    public static bool ValidUserName(string? s) => s is not null && System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), "^[A-Za-z][A-Za-z0-9._-]{2,29}$");
    public static bool ValidPassword(string? s) => s is { Length: >= 8 and <= 128 } && s.Any(char.IsLetter) && s.Any(char.IsDigit);
    public static string? NormalizePhone(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var d = new string(RegistryLicenseVerifier.ToAsciiDigits(s).Where(char.IsAsciiDigit).ToArray());
        if (d.StartsWith("00")) d = d[2..];
        if (d.StartsWith("05") && d.Length == 10) d = "966" + d[1..];
        return d.Length is >= 8 and <= 15 ? d : null;
    }
}
