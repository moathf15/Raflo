using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Models;
using Riflo.Services;

namespace Riflo.Controllers
{
    // Sign up (person or campaign), sign in, sign out, password, language, and the first admin.
    // The accounts are checked and saved by the Auth API (api/Auth).
    [Route("account")]
    public class AccountController : BaseController
    {
        private static LoginResult? ReadLogin(JsonElement body) =>
            body.ValueKind == JsonValueKind.Object && body.TryGetProperty("login", out var l) ? l.Deserialize<LoginResult>(ApiJson.Options) : body.Deserialize<LoginResult>(ApiJson.Options);

        // ===================== Sign in =====================
        [HttpGet("login")]
        public IActionResult Login(string? returnUrl) => User.Identity?.IsAuthenticated == true ? Home() : View(new LoginInput { ReturnUrl = returnUrl });

        [HttpPost("login"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Login(LoginInput input)
        {
            var r = await Api.PostAsync("api/Auth/Login", new LoginRequest(input.UserName, input.Password));
            if (r.Status == HttpStatusCode.TooManyRequests) return StatusCode(429);
            if (!r.Ok)
            {
                ModelState.AddModelError("", T[r.Message ?? "err.bad_login"]);
                return View(input);
            }
            var login = ReadLogin(r.Body)!;
            await SignInAsync(login);
            if (await ClaimGuestAsync(login)) { Flash("msg.guest_claimed"); return RedirectToAction("Index", "Pilgrim"); }
            return LocalOr(input.ReturnUrl, "Index", HomeFor(login.Role));
        }

        // ===================== Sign up =====================
        [HttpGet("register")]
        public IActionResult Register(string? kind, string? returnUrl) => User.Identity?.IsAuthenticated == true ? Home()
            : View(new RegisterInput { Kind = kind == Roles.Agency ? Roles.Agency : Roles.Pilgrim, Lang = T.Lang, ReturnUrl = returnUrl });

        [HttpPost("register"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Register(RegisterInput input)
        {
            input.Kind = input.Kind == Roles.Agency ? Roles.Agency : Roles.Pilgrim;
            var r = await Api.PostAsync("api/Auth/Register", input);
            if (r.Status == HttpStatusCode.TooManyRequests) return StatusCode(429);
            if (!r.Ok)
            {
                AddErrors(r);
                return View(input);
            }
            var login = ReadLogin(r.Body)!;
            await SignInAsync(login);
            Flash(r.Body.GetProperty("message").GetString());
            if (await ClaimGuestAsync(login)) { Flash("msg.guest_claimed"); return RedirectToAction("Index", "Pilgrim"); }
            return LocalOr(input.ReturnUrl, "Index", HomeFor(input.Kind));
        }

        // ===================== Sign out =====================
        // the token stops working on the API too
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                try { await Api.PostAsync("api/Auth/Logout"); } catch (HttpRequestException) { }
            }
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Index", "Home");
        }

        // ===================== Language =====================
        [HttpPost("lang")]
        public async Task<IActionResult> Lang(string lang, string? returnUrl)
        {
            lang = Texts.Normalize(lang);
            SetLangCookie(lang);
            if (User.Identity?.IsAuthenticated == true)
            {
                var r = await Api.PostAsync("api/Auth/Language", new LangRequest(lang));
                if (r.Ok) await SignInAsync(ReadLogin(r.Body)!);
            }
            return LocalOr(returnUrl, "Index", "Home");
        }

        [HttpGet("denied")]
        public IActionResult Denied() => View();

        // ===================== Password =====================
        [Authorize, HttpGet("password")]
        public IActionResult Password() => View();

        [Authorize, HttpPost("password"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Password(string current, string password, string confirm)
        {
            var r = await Api.PostAsync("api/Auth/Password", new PasswordRequest(current, password, confirm));
            if (await StopAsync(r) is { } stop && r.Status != HttpStatusCode.BadRequest) return stop;
            if (!r.Ok) { AddErrors(r); return View(); }
            await SignInAsync(ReadLogin(r.Body)!);
            Flash("msg.password_changed");
            return RedirectToAction("Index", HomeFor(User.FindFirstValue(ClaimTypes.Role)));
        }

        // ===================== First admin =====================
        // Only while no admin exists, and only from the computer the site runs on (Visual Studio / the server itself).
        private bool FromThisComputer => HttpContext.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);

        [HttpGet("setup")]
        public async Task<IActionResult> Setup()
        {
            var r = await Api.GetAsync<JsonElement>("api/Auth/Setup");
            if (!FromThisComputer || !r.Ok || !r.Data.GetProperty("needed").GetBoolean()) return NotFound();
            return View(new SetupInput());
        }

        [HttpPost("setup"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Setup(SetupInput input)
        {
            if (!FromThisComputer) return NotFound();
            var r = await Api.PostAsync("api/Auth/Setup", new SetupRequest(input.UserName, input.Password, input.ConfirmPassword));
            if (r.Status == HttpStatusCode.NotFound) return NotFound();
            if (!r.Ok) { AddErrors(r); return View(input); }
            await SignInAsync(ReadLogin(r.Body)!);
            Flash("msg.admin_created");
            return RedirectToAction("Index", "Admin");
        }

        private IActionResult Home() => RedirectToAction("Index", HomeFor(User.FindFirstValue(ClaimTypes.Role)));
    }
}
