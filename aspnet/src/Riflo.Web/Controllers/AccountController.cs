using Microsoft.Extensions.Caching.Memory;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Web.Data;
using Riflo.Web.Models;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

[Route("account")]
public class AccountController(RifloDb db, ILicenseVerifier licenses, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : BaseController
{
    private static readonly PasswordHasher<User> Hasher = new();
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5);

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl) => User.Identity?.IsAuthenticated == true ? Home() : View(new LoginInput { ReturnUrl = returnUrl });

    [HttpPost("login"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginInput input)
    {
        var norm = AccountRules.NormalizeUserName(input.UserName ?? "");
        // Several wrong passwords lock the user name for a few minutes (against guessing from many addresses).
        var lockKey = "login-fail:" + norm;
        if (cache.TryGetValue(lockKey, out int fails) && fails >= MaxFailedLogins)
        {
            ModelState.AddModelError("", T["err.login_locked"]);
            return View(input);
        }
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserNameNormalized == norm);
        var ok = user is not null && Hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password ?? "") != PasswordVerificationResult.Failed;
        if (!ok) cache.Set(lockKey, fails + 1, LockFor); else cache.Remove(lockKey);
        if (!ok || !user!.IsActive)
        {
            ModelState.AddModelError("", T[ok ? "err.account_disabled" : "err.bad_login"]);
            return View(input);
        }
        user.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await SignInAsync(user);
        return LocalOr(input.ReturnUrl, "Index", HomeFor(user.Role));
    }

    [HttpGet("register")]
    public IActionResult Register(string? kind, string? returnUrl) => User.Identity?.IsAuthenticated == true ? Home()
        : View(new RegisterInput { Kind = kind == Roles.Agency ? Roles.Agency : Roles.Pilgrim, Lang = T.Lang, ReturnUrl = returnUrl });

    [HttpPost("register"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterInput input)
    {
        input.Kind = input.Kind == Roles.Agency ? Roles.Agency : Roles.Pilgrim;
        input.UserName = (input.UserName ?? "").Trim();
        input.DisplayName = (input.DisplayName ?? "").Trim();
        if (!AccountRules.ValidUserName(input.UserName)) ModelState.AddModelError(nameof(input.UserName), T["err.username_rules"]);
        else if (AccountRules.Reserved.Contains(input.UserName) || await db.Users.AnyAsync(u => u.UserNameNormalized == AccountRules.NormalizeUserName(input.UserName)))
            ModelState.AddModelError(nameof(input.UserName), T["err.username_taken"]);
        if (input.DisplayName.Length is < 2 or > 100) ModelState.AddModelError(nameof(input.DisplayName), T["err.display_name"]);
        if (!AccountRules.ValidPassword(input.Password)) ModelState.AddModelError(nameof(input.Password), T["err.password_rules"]);
        else if (input.Password != input.ConfirmPassword) ModelState.AddModelError(nameof(input.ConfirmPassword), T["err.password_match"]);
        if (!input.AcceptTerms) ModelState.AddModelError(nameof(input.AcceptTerms), T["err.accept_terms"]);
        LicenseCheck? check = null;
        if (input.Kind == Roles.Agency)
        {
            if (string.IsNullOrWhiteSpace(input.AgencyNameAr) || input.AgencyNameAr.Trim().Length > 150) ModelState.AddModelError(nameof(input.AgencyNameAr), T["err.agency_name"]);
            var number = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(input.LicenseNumber));
            if (number.Length is < 3 or > 40) ModelState.AddModelError(nameof(input.LicenseNumber), T["err.license_number"]);
            else if (await db.Agencies.AnyAsync(a => a.LicenseNumber == number && a.LicenseStatus != LicenseStatuses.Rejected)) ModelState.AddModelError(nameof(input.LicenseNumber), T["err.license_used"]);
            else check = await licenses.CheckAsync(number);
        }
        if (!ModelState.IsValid) return View(input);

        var user = new User
        {
            UserName = input.UserName, UserNameNormalized = AccountRules.NormalizeUserName(input.UserName), DisplayName = input.DisplayName,
            Role = input.Kind, Lang = Texts.Normalize(input.Lang)
        };
        user.PasswordHash = Hasher.HashPassword(user, input.Password);
        db.Users.Add(user);
        if (input.Kind == Roles.Agency)
        {
            user.Agency = new Agency
            {
                NameAr = input.AgencyNameAr!.Trim(), NameEn = string.IsNullOrWhiteSpace(input.AgencyNameEn) ? null : input.AgencyNameEn.Trim(),
                LicenseNumber = check!.Number, CrNumber = string.IsNullOrWhiteSpace(input.CrNumber) ? null : RegistryLicenseVerifier.ToAsciiDigits(input.CrNumber).Trim(),
                // Found in the registry of licensed companies: verified at once. Otherwise the admin reviews it.
                LicenseStatus = check.Found ? LicenseStatuses.Verified : LicenseStatuses.Pending, LicenseCheckedAt = DateTime.UtcNow
            };
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            ModelState.AddModelError(nameof(input.UserName), T["err.username_taken"]);
            return View(input);
        }
        await SignInAsync(user);
        Flash(input.Kind == Roles.Agency ? (check!.Found ? "msg.agency_verified" : "msg.agency_pending") : "msg.welcome");
        return LocalOr(input.ReturnUrl, "Index", HomeFor(user.Role));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction("Index", "Home");
    }

    /// <summary>Changes the interface language (and the account's language when signed in).</summary>
    [HttpPost("lang")]
    public async Task<IActionResult> Lang(string lang, string? returnUrl)
    {
        lang = Texts.Normalize(lang);
        Response.Cookies.Append("lang", lang, new CookieOptions { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Secure = Request.IsHttps });
        if (User.Identity?.IsAuthenticated == true)
        {
            var user = await db.Users.FindAsync(UserId);
            if (user is not null) { user.Lang = lang; await db.SaveChangesAsync(); }
        }
        return LocalOr(returnUrl, "Index", "Home");
    }

    [HttpGet("denied")]
    public IActionResult Denied() => View();

    [Authorize, HttpGet("password")]
    public IActionResult Password() => View();

    [Authorize, HttpPost("password"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Password(string current, string password, string confirm)
    {
        var user = await db.Users.FindAsync(UserId);
        if (user is null) return Challenge();
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, current ?? "") == PasswordVerificationResult.Failed) ModelState.AddModelError("", T["err.bad_password"]);
        else if (!AccountRules.ValidPassword(password)) ModelState.AddModelError("", T["err.password_rules"]);
        else if (password != confirm) ModelState.AddModelError("", T["err.password_match"]);
        if (!ModelState.IsValid) return View();
        user.PasswordHash = Hasher.HashPassword(user, password);
        await db.SaveChangesAsync();
        Flash("msg.password_changed");
        return RedirectToAction("Index", HomeFor(user.Role));
    }

    private IActionResult Home() => RedirectToAction("Index", HomeFor(User.FindFirstValue(ClaimTypes.Role) ?? Roles.Pilgrim));

    public static string HomeFor(string role) => role switch { Roles.Admin => "Admin", Roles.Agency => "Agency", _ => "Pilgrim" };

    private async Task SignInAsync(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.UserName), new("display", user.DisplayName),
            new(ClaimTypes.Role, user.Role), new("lang", user.Lang.Trim())
        };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        Response.Cookies.Append("lang", user.Lang.Trim(), new CookieOptions { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Secure = Request.IsHttps });
    }
}
