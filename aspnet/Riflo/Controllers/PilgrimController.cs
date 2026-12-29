using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The pilgrim's pages (/me): campaigns joined, the bus, and their plans. Data from api/Pilgrim.
    // The plan pages (/me/plans/...) are in PlanPagesController, shared with the guest's pages (/g/plans/...).
    [Authorize(Roles = Roles.Pilgrim), Route("me")]
    public class PilgrimController : PlanPagesController
    {
        protected override string Home => "/me";

        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            var r = await Api.GetAsync<PilgrimDashboard>("api/Pilgrim/Dashboard");
            return await StopAsync(r) ?? View(r.Data);
        }

        // join with a code from the dashboard (the same code as on the campaign page)
        [HttpPost("join"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Join(string code)
        {
            var r = await Api.PostAsync("api/Pilgrim/Join", new CodeRequest(code));
            if (r.Status != System.Net.HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            Flash(r.Ok ? "msg.joined" : r.Message ?? "err.bad_code", r.Ok ? "success" : "danger");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("leave/{tripId:int}")]
        public async Task<IActionResult> Leave(int tripId)
        {
            var r = await Api.PostAsync($"api/Pilgrim/Leave/{tripId}");
            if (r.Ok) Flash("msg.left");
            return RedirectToAction(nameof(Index));
        }
    }
}
