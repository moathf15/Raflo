using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Riflo.Api.Controllers;
using Riflo.Api.Services;
using Riflo.Services;

namespace Riflo.Controllers
{
    // Base of the site's pages. The pages never open the database: they ask the API (RifloApi),
    // show its answer, and turn its message keys into text in the visitor's language.
    public abstract class BaseController : Controller
    {
        protected RequestText T => HttpContext.RequestServices.GetRequiredService<RequestText>();
        protected RifloApi Api => HttpContext.RequestServices.GetRequiredService<RifloApi>();
        protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");

        protected void Flash(string? key, string kind = "success")
        {
            if (string.IsNullOrEmpty(key)) return;
            TempData["flash"] = key; TempData["flashKind"] = kind;
        }

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            ViewData["T"] = T;
            base.OnActionExecuting(context);
        }

        /// <summary>
        /// The page to show when the API did not answer with data: sign-in again (401), not allowed (403),
        /// not found (404), too many tries (429). Null when the answer is usable (or is a form error the page shows).
        /// </summary>
        protected virtual async Task<IActionResult?> StopAsync<TData>(ApiResult<TData> r)
        {
            switch (r.Status)
            {
                case HttpStatusCode.Unauthorized:
                    await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });
                case HttpStatusCode.Forbidden: return RedirectToAction("Denied", "Account");
                case HttpStatusCode.NotFound: return NotFound();
                case HttpStatusCode.TooManyRequests: return StatusCode(429);
            }
            if ((int)r.Status >= 500) throw new HttpRequestException($"The API answered {(int)r.Status}.");
            return null;
        }

        /// <summary>The API's form errors on the form fields, in the visitor's language.</summary>
        protected void AddErrors<TData>(ApiResult<TData> r)
        {
            foreach (var (field, key) in r.Errors) ModelState.AddModelError(field, T[key]);
            if (r.Message is not null) ModelState.AddModelError("", T[r.Message]);
        }

        /// <summary>Signs in to the site with the token the API gave: the cookie keeps the token for the API calls.</summary>
        protected async Task SignInAsync(LoginResult login)
        {
            string stamp = new JwtSecurityTokenHandler().ReadJwtToken(login.Token).Claims.First(c => c.Type == TokenService.StampClaim).Value;
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, login.UserId.ToString()), new(ClaimTypes.Name, login.UserName), new(TokenService.DisplayClaim, login.DisplayName),
                new(ClaimTypes.Role, login.Role), new(TokenService.LangClaim, login.Lang), new(TokenService.StampClaim, stamp), new(RifloApi.TokenClaim, login.Token)
            };
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
                new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.Add(TokenService.Lifetime) });
            SetLangCookie(login.Lang);
        }

        // ===================== Guests (no account) =====================
        /// <summary>The guest key kept on this phone, if any.</summary>
        protected string? GuestKey => Request.Cookies[GuestAccess.CookieName] is { } k && GuestAccess.LooksValid(k) ? k : null;

        /// <summary>Keeps the guest's key on this phone until the end of the last day (the trip's end + 7 days).</summary>
        protected void SetGuestCookie(string key, DateOnly until) =>
            Response.Cookies.Append(GuestAccess.CookieName, key, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Path = "/", Expires = GuestAccess.ExpiresAt(until),
                // always Secure on the real site; only a developer's plain-http machine (phone on the local network) goes without
                Secure = Request.IsHttps || !HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment()
            });

        protected void ClearGuestCookie() => Response.Cookies.Delete(GuestAccess.CookieName, new CookieOptions { Path = "/" });

        /// <summary>
        /// After a pilgrim signs up or in on a phone that was used as a guest: the guest's trip and plans move to the account.
        /// True when something moved.
        /// </summary>
        protected async Task<bool> ClaimGuestAsync(LoginResult login)
        {
            if (login.Role != Riflo.Api.Models.Roles.Pilgrim || GuestKey is not { } key) return false;
            var r = await Api.PostAsync("api/Pilgrim/ClaimGuest", new GuestKeyRequest(key), login.Token);
            if (r.Ok || r.Status == HttpStatusCode.NotFound) ClearGuestCookie();
            return r.Ok;
        }

        protected void SetLangCookie(string lang) =>
            Response.Cookies.Append("lang", lang, new CookieOptions { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Secure = Request.IsHttps });

        /// <summary>Only local return paths, never another site.</summary>
        protected IActionResult LocalOr(string? returnUrl, string action, string controller) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(action, controller);

        public static string HomeFor(string? role) => role switch { "Admin" => "Admin", "Agency" => "Agency", _ => "Pilgrim" };
    }
}
