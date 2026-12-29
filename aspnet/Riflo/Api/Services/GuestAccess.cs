using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

/// <summary>
/// Guests: a pilgrim joins a verified campaign with its join code and a display name, and nothing else.
/// The phone keeps a random 256-bit key (cookie; also inside the personal link). The database keeps only its SHA-256 hash.
/// The key opens that one rider's pages, and stops working when the campaign removes the rider, issues a new link,
/// the rider makes an account, or seven days after the trip ends.
/// </summary>
public static class GuestAccess
{
    public const string Scheme = "Guest";
    public const string Header = "X-Riflo-Guest";
    public const string CookieName = "riflo.guest";
    public const string MemberClaim = "member", TripClaim = "trip";
    public const int DaysAfterTrip = 7;
    /// <summary>Links a campaign may have sent one rider at once; older ones are revoked.</summary>
    public const int MaxLiveKeys = 5;

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
    public static DateOnly LastDay(AgencyTrip t) => t.EndDate.AddDays(DaysAfterTrip);
    /// <summary>The end of the last day, Makkah/Madinah time: when the cookie expires.</summary>
    public static DateTimeOffset ExpiresAt(DateOnly lastDay) => new(lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3));

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("riflo-guest:" + token)));

    /// <summary>Only the characters a key is made of, and its length.</summary>
    public static bool LooksValid(string? token) => token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The guest rider this key opens, with the trip and agency; null when the key is unknown, revoked or ended.</summary>
    public static async Task<TripMember?> FindAsync(ApplicationDbContext db, string? token)
    {
        if (!LooksValid(token)) return null;
        string hash = Hash(token!);
        var m = await db.GuestTokens.AsNoTracking().Where(k => k.TokenHash == hash && k.RevokedAt == null)
            .Join(db.TripMembers.Include(x => x.Trip!).ThenInclude(t => t.Agency), k => k.MemberId, x => x.Id, (k, x) => x)
            .FirstOrDefaultAsync();
        if (m is null || m.Status != "Active" || m.UserId is not null || m.GuestName is null) return null;
        if (m.Trip!.Agency!.LicenseStatus != LicenseStatuses.Verified || Today > LastDay(m.Trip)) return null;
        return m;
    }

    /// <summary>A new key for the rider (kept as a hash). With <paramref name="revokeOthers"/>, every earlier key stops at once.</summary>
    public static async Task<string> IssueAsync(ApplicationDbContext db, int memberId, bool revokeOthers)
    {
        var live = await db.GuestTokens.Where(k => k.MemberId == memberId && k.RevokedAt == null).OrderByDescending(k => k.CreatedAt).ThenByDescending(k => k.Id).ToListAsync();
        foreach (var k in revokeOthers ? live : live.Skip(MaxLiveKeys - 1)) k.RevokedAt = DateTime.UtcNow;
        string token = NewToken();
        db.GuestTokens.Add(new GuestToken { MemberId = memberId, TokenHash = Hash(token) });
        await db.SaveChangesAsync();
        return token;
    }

    public static Task RevokeAllAsync(ApplicationDbContext db, int memberId) =>
        db.GuestTokens.Where(k => k.MemberId == memberId && k.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, DateTime.UtcNow));
}

/// <summary>The API's "Guest" sign-in: the key in the X-Riflo-Guest header becomes a rider of one trip, role Guest.</summary>
public class GuestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ApplicationDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? token = Request.Headers[GuestAccess.Header];
        if (string.IsNullOrEmpty(token)) return AuthenticateResult.NoResult();
        var m = await GuestAccess.FindAsync(db, token);
        if (m is null) return AuthenticateResult.Fail("The guest key is unknown, revoked or ended.");
        var claims = new[]
        {
            new Claim(ClaimTypes.Role, Roles.Guest), new Claim(GuestAccess.MemberClaim, m.Id.ToString()), new Claim(GuestAccess.TripClaim, m.TripId.ToString()),
            new Claim(TokenService.DisplayClaim, m.GuestName!)
        };
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, GuestAccess.Scheme)), GuestAccess.Scheme));
    }
}
