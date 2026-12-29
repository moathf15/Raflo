using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The guest's pages (/g): a pilgrim who joined with the join code and a name, no account.
    // The key in this phone's cookie (or in the personal link) opens only that rider's trip.
    [Route("g")]
    public class GuestController : PlanPagesController
    {
        protected override string Home => "/g";

        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            if (User.IsInRole(Roles.Pilgrim)) return RedirectToAction("Index", "Pilgrim");
            if (GuestKey is not { } key) return Ended();
            var r = await Api.GetAsync<PilgrimDashboard>("api/Pilgrim/Guest");
            if (await StopAsync(r) is { } stop) return stop;
            var t = r.Data!.Memberships[0].Trip!;
            ViewData["PersonalLink"] = PersonalLink(key);
            ViewData["SelfMessage"] = T.F("guest.self_message", t.Title, PersonalLink(key));
            return View("~/Views/Pilgrim/Index.cshtml", r.Data);
        }

        // the personal link: opened on any phone, it puts the key back on it and goes to the guest's page
        // (a redirect, so the key does not stay in the address bar or in the page copy kept offline)
        [HttpGet("k/{key}"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Personal(string key)
        {
            if (!GuestAccess.LooksValid(key)) return Ended();
            Api.GuestKeyOverride = key;
            var r = await Api.GetAsync<PilgrimDashboard>("api/Pilgrim/Guest");
            if (!r.Ok || r.Data?.GuestUntil is not { } until) return Ended();
            SetGuestCookie(key, until);
            return Redirect(Home);
        }

        // takes the key off this phone (the personal link still works)
        [HttpPost("forget")]
        public IActionResult Forget()
        {
            ClearGuestCookie();
            return RedirectToAction("Index", "Home");
        }

        /// <summary>A key that no longer opens anything: off this phone, and a page that says why.</summary>
        protected override async Task<IActionResult?> StopAsync<TData>(Riflo.Services.ApiResult<TData> r)
        {
            if (r.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return Ended();
            return await base.StopAsync(r);
        }

        private ViewResult Ended()
        {
            if (Request.Cookies.ContainsKey(GuestAccess.CookieName)) ClearGuestCookie();
            Response.StatusCode = StatusCodes.Status410Gone;
            return View("Ended");
        }

        private string PersonalLink(string key) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/g/k/{key}";
    }
}
