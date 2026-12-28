using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

public sealed record LicenseCheck(bool Found, string Number, string? CompanyNameAr, string? CompanyNameEn, string? Kind);

/// <summary>
/// Checks an Umrah company's licence number. No public government API for this exists (checked: Nusuk, Masar and the
/// open-data portal publish none), so the check runs against the LicensedCompanies table the admin keeps from the
/// Ministry's published lists. Another implementation (an official API, if one is opened) can replace this one.
/// </summary>
public interface ILicenseVerifier
{
    Task<LicenseCheck> CheckAsync(string number, CancellationToken ct = default);
}

public class RegistryLicenseVerifier(ApplicationDbContext db) : ILicenseVerifier
{
    public static string Normalize(string? number) => new((number ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public async Task<LicenseCheck> CheckAsync(string number, CancellationToken ct = default)
    {
        var n = Normalize(ToAsciiDigits(number));
        if (n.Length == 0) return new LicenseCheck(false, n, null, null, null);
        var c = await db.LicensedCompanies.AsNoTracking().FirstOrDefaultAsync(x => x.LicenseNumber == n, ct);
        return c is null ? new LicenseCheck(false, n, null, null, null) : new LicenseCheck(true, n, c.NameAr, c.NameEn, c.Kind);
    }

    /// <summary>Arabic-Indic and Persian digits to ASCII, so «١٢٣» and «123» are the same number.</summary>
    public static string ToAsciiDigits(string? s) => new((s ?? "").Select(ch => ch is >= '٠' and <= '٩' ? (char)('0' + (ch - '٠')) : ch is >= '۰' and <= '۹' ? (char)('0' + (ch - '۰')) : ch).ToArray());
}
