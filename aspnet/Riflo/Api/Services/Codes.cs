using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Riflo.Api.Services;

public static class Codes
{
    private const string Alphabet = "abcdefghijkmnpqrstuvwxyz23456789";

    /// <summary>A random, unguessable public id for a campaign link (24 characters, ~120 bits).</summary>
    public static string PublicId()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return new string(bytes.Select(b => Alphabet[b % Alphabet.Length]).ToArray());
    }

    /// <summary>
    /// A join code that reads well from the organization's name: the English name when there is one
    /// (e.g. "Al Noor Travel" → "ALNOOR-27"), otherwise the Arabic name (e.g. «النور للعمرة» → «النور-27»), plus the year.
    /// </summary>
    public static string SuggestJoinCode(string nameAr, string? nameEn, DateOnly start, int attempt = 0)
    {
        string Word(string s) => s;
        string baseName;
        var en = Regex.Replace((nameEn ?? "").ToUpperInvariant(), "[^A-Z ]", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("TRAVEL" or "TRAVELS" or "TOURS" or "TOURISM" or "UMRAH" or "HAJJ" or "COMPANY" or "CO" or "AND" or "FOR" or "THE" or "GROUP" or "AGENCY" or "SERVICES" or "LTD"))
            .ToList();
        if (en.Count > 0)
        {
            baseName = string.Concat(en.Take(2));
            if (baseName.Length > 10) baseName = baseName[..10];
        }
        else
        {
            var stop = new HashSet<string> { "شركة", "مؤسسة", "للعمرة", "العمرة", "عمرة", "للحج", "والعمرة", "والحج", "للسياحة", "السياحة", "و", "حملة", "حملات", "مجموعة", "وكالة", "لخدمات", "خدمات" };
            var words = Regex.Replace(nameAr.Normalize(NormalizationForm.FormC), @"[^\p{L} ]", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !stop.Contains(w)).ToList();
            baseName = words.Count > 0 ? Word(words[0]) : "RIFLO";
            if (baseName.Length > 10) baseName = baseName[..10];
        }
        var suffix = (start.Year % 100).ToString("00");
        return attempt == 0 ? $"{baseName}-{suffix}" : $"{baseName}-{suffix}{attempt + 1}";
    }

    /// <summary>A join code as typed: trimmed, upper case, Arabic digits made ASCII, inner spaces as dashes.</summary>
    public static string NormalizeJoinCode(string? code)
    {
        var s = RegistryLicenseVerifier.ToAsciiDigits(code).Trim().ToUpperInvariant();
        s = Regex.Replace(s, @"\s+", "-");
        return s;
    }

    public static bool ValidJoinCode(string code) => Regex.IsMatch(code, @"^[\p{L}\p{N}][\p{L}\p{N}-]{2,38}$");
}
