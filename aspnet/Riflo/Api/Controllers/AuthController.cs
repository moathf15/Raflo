using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Models;
using Riflo.Services;

namespace Riflo.Api.Controllers
{
    public sealed record LoginRequest(string? UserName, string? Password);
    public sealed record PasswordRequest(string? Current, string? Password, string? Confirm);
    public sealed record LangRequest(string? Lang);
    public sealed record SetupRequest(string? UserName, string? Password, string? ConfirmPassword);

    /// <summary>What a successful sign-in returns: the token and who it belongs to.</summary>
    public sealed record LoginResult(string Token, int UserId, string UserName, string DisplayName, string Role, string Lang);

    // Accounts: sign up (person or campaign), sign in, sign out, password, language
    // URL: api/Auth
    [Route("api/[controller]")]
    public class AuthController(ApplicationDbContext db, ILicenseVerifier licenses, TokenService tokens, InternalCall internalCall) : ApiBase
    {
        private static readonly PasswordHasher<User> Hasher = new();

        // after this many wrong passwords in a row the account is locked for a while
        // (stops password guessing from many different addresses)
        public const int MaxFailedLogins = 5;
        public static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(5);

        private LoginResult Result(User u) => new(tokens.Create(u), u.Id, u.UserName, u.DisplayName, u.Role, u.Lang.Trim());

        // ===================== Is the user name free? =====================
        // GET api/Auth/UsernameAvailable?userName=ali  →  { available, reason: invalid | reserved | taken | null }
        [HttpGet("UsernameAvailable"), AllowAnonymous, EnableRateLimiting("lookup")]
        public async Task<IActionResult> UsernameAvailable([FromQuery] string? userName)
        {
            if (!AccountRules.ValidUserName(userName)) return Ok(new { available = false, reason = "invalid" });
            if (AccountRules.Reserved.Contains(userName!.Trim())) return Ok(new { available = false, reason = "reserved" });
            bool taken = await db.Users.AnyAsync(u => u.UserNameNormalized == AccountRules.NormalizeUserName(userName));
            return Ok(new { available = !taken, reason = taken ? "taken" : null });
        }

        // ===================== Sign up =====================
        // POST api/Auth/Register   body: RegisterInput (Kind = Pilgrim | Agency)
        // A campaign's licence number found in the registry of licensed companies is verified at once; otherwise the admin reviews it.
        [HttpPost("Register"), AllowAnonymous, EnableRateLimiting("auth")]
        public async Task<IActionResult> Register([FromBody] RegisterInput input)
        {
            var errors = new Dictionary<string, string>();
            string kind = input.Kind == Roles.Agency ? Roles.Agency : Roles.Pilgrim;
            string userName = (input.UserName ?? "").Trim(), displayName = (input.DisplayName ?? "").Trim();
            if (!AccountRules.ValidUserName(userName)) errors[nameof(input.UserName)] = "err.username_rules";
            else if (AccountRules.Reserved.Contains(userName) || await db.Users.AnyAsync(u => u.UserNameNormalized == AccountRules.NormalizeUserName(userName)))
                errors[nameof(input.UserName)] = "err.username_taken";
            if (displayName.Length is < 2 or > 100) errors[nameof(input.DisplayName)] = "err.display_name";
            if (!AccountRules.ValidPassword(input.Password)) errors[nameof(input.Password)] = "err.password_rules";
            else if (input.Password != input.ConfirmPassword) errors[nameof(input.ConfirmPassword)] = "err.password_match";
            if (!input.AcceptTerms) errors[nameof(input.AcceptTerms)] = "err.accept_terms";
            LicenseCheck? check = null;
            if (kind == Roles.Agency)
            {
                if (string.IsNullOrWhiteSpace(input.AgencyNameAr) || input.AgencyNameAr.Trim().Length > 150) errors[nameof(input.AgencyNameAr)] = "err.agency_name";
                string number = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(input.LicenseNumber));
                if (number.Length is < 3 or > 40) errors[nameof(input.LicenseNumber)] = "err.license_number";
                else if (await db.Agencies.AnyAsync(a => a.LicenseNumber == number && a.LicenseStatus != LicenseStatuses.Rejected)) errors[nameof(input.LicenseNumber)] = "err.license_used";
                else check = await licenses.CheckAsync(number);
            }
            if (errors.Count > 0) return FormErrors(errors);

            var user = new User
            {
                UserName = userName, UserNameNormalized = AccountRules.NormalizeUserName(userName), DisplayName = displayName,
                Role = kind, Lang = Texts.Normalize(input.Lang)
            };
            user.PasswordHash = Hasher.HashPassword(user, input.Password);
            db.Users.Add(user);
            if (kind == Roles.Agency)
            {
                user.Agency = new Agency
                {
                    NameAr = input.AgencyNameAr!.Trim(), NameEn = string.IsNullOrWhiteSpace(input.AgencyNameEn) ? null : input.AgencyNameEn.Trim(),
                    LicenseNumber = check!.Number, CrNumber = string.IsNullOrWhiteSpace(input.CrNumber) ? null : RegistryLicenseVerifier.ToAsciiDigits(input.CrNumber).Trim(),
                    LicenseStatus = check.Found ? LicenseStatuses.Verified : LicenseStatuses.Pending, LicenseCheckedAt = DateTime.UtcNow
                };
            }
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { return FormErrors(new() { [nameof(input.UserName)] = "err.username_taken" }); }
            string message = kind == Roles.Agency ? (check!.Found ? "msg.agency_verified" : "msg.agency_pending") : "msg.welcome";
            return Ok(new { message, login = Result(user) });
        }

        // ===================== Sign in =====================
        // POST api/Auth/Login   body: { userName, password }   →  LoginResult
        [HttpPost("Login"), AllowAnonymous, EnableRateLimiting("auth")]
        public async Task<IActionResult> Login([FromBody] LoginRequest r)
        {
            string norm = AccountRules.NormalizeUserName(r.UserName ?? "");
            User? user = await db.Users.FirstOrDefaultAsync(u => u.UserNameNormalized == norm);
            if (user is null)
            {
                Hasher.HashPassword(new User(), r.Password ?? ""); // same time as a real check
                return Fail("err.bad_login");
            }
            if (user.LockoutEnd is DateTime until && until > DateTime.UtcNow) return Fail("err.login_locked");
            if (Hasher.VerifyHashedPassword(user, user.PasswordHash, r.Password ?? "") == PasswordVerificationResult.Failed)
            {
                user.FailedLogins++;
                if (user.FailedLogins >= MaxFailedLogins) { user.LockoutEnd = DateTime.UtcNow.Add(LockoutTime); user.FailedLogins = 0; }
                await db.SaveChangesAsync();
                return Fail("err.bad_login");
            }
            if (!user.IsActive) return Fail("err.account_disabled");
            user.FailedLogins = 0; user.LockoutEnd = null; user.LastLoginAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Ok(Result(user));
        }

        // ===================== Who am I =====================
        [HttpGet("Me"), Authorize]
        public async Task<IActionResult> Me()
        {
            var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == UserId);
            return Ok(new { id = u.Id, userName = u.UserName, displayName = u.DisplayName, role = u.Role, lang = u.Lang.Trim() });
        }

        // ===================== Sign out =====================
        // the token (and any copy of it) stops working at once
        [HttpPost("Logout"), Authorize]
        public async Task<IActionResult> Logout()
        {
            var u = await db.Users.FirstAsync(x => x.Id == UserId);
            u.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            return Done();
        }

        // ===================== Change password =====================
        // other devices are signed out; this one gets a new token
        [HttpPost("Password"), Authorize, EnableRateLimiting("auth")]
        public async Task<IActionResult> Password([FromBody] PasswordRequest r)
        {
            var user = await db.Users.FirstAsync(u => u.Id == UserId);
            if (Hasher.VerifyHashedPassword(user, user.PasswordHash, r.Current ?? "") == PasswordVerificationResult.Failed) return Fail("err.bad_password");
            if (!AccountRules.ValidPassword(r.Password)) return Fail("err.password_rules");
            if (r.Password != r.Confirm) return Fail("err.password_match");
            user.PasswordHash = Hasher.HashPassword(user, r.Password!);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            return Ok(new { message = "msg.password_changed", login = Result(user) });
        }

        // ===================== Language =====================
        [HttpPost("Language"), Authorize]
        public async Task<IActionResult> Language([FromBody] LangRequest r)
        {
            var user = await db.Users.FirstAsync(u => u.Id == UserId);
            user.Lang = Texts.Normalize(r.Lang);
            await db.SaveChangesAsync();
            return Ok(Result(user));
        }

        // ===================== First admin =====================
        // GET  api/Auth/Setup  → { needed }      POST api/Auth/Setup  body: { userName, password, confirmPassword }
        // Only while there is no admin yet, and only through the site itself (which allows it from this computer only).
        [HttpGet("Setup"), AllowAnonymous]
        public async Task<IActionResult> SetupNeeded() => Ok(new { needed = !await db.Users.AnyAsync(u => u.Role == Roles.Admin) });

        [HttpPost("Setup"), AllowAnonymous, EnableRateLimiting("auth")]
        public async Task<IActionResult> Setup([FromBody] SetupRequest r)
        {
            if (!internalCall.Is(Request) || await db.Users.AnyAsync(u => u.Role == Roles.Admin)) return NotFound();
            var errors = new Dictionary<string, string>();
            if (!AccountRules.ValidUserName(r.UserName)) errors[nameof(r.UserName)] = "err.username_rules";
            else if (await db.Users.AnyAsync(u => u.UserNameNormalized == AccountRules.NormalizeUserName(r.UserName!))) errors[nameof(r.UserName)] = "err.username_taken";
            if (!AccountRules.ValidPassword(r.Password)) errors[nameof(r.Password)] = "err.password_rules";
            else if (r.Password != r.ConfirmPassword) errors[nameof(r.ConfirmPassword)] = "err.password_match";
            if (errors.Count > 0) return FormErrors(errors);
            var user = new User { UserName = r.UserName!.Trim(), UserNameNormalized = AccountRules.NormalizeUserName(r.UserName), DisplayName = "Admin", Role = Roles.Admin, Lang = T.Lang };
            user.PasswordHash = Hasher.HashPassword(user, r.Password!);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return Ok(Result(user));
        }
    }
}
