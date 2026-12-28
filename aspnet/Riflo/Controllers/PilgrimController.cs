using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The pilgrim's pages (/me): campaigns joined, the bus, and their plans. Data from api/Pilgrim.
    [Authorize(Roles = Roles.Pilgrim), Route("me")]
    public class PilgrimController : BaseController
    {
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

        [HttpGet("plans/new")]
        public async Task<IActionResult> NewPlan(int? trip)
        {
            var r = await Api.GetAsync<NewPlanForm>("api/Pilgrim/Plans/New" + (trip is int t ? $"?trip={t}" : ""));
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["Campaigns"] = r.Data!.Campaigns;
            return View(r.Data.Input);
        }

        [HttpPost("plans/new")]
        public async Task<IActionResult> NewPlan(PlanInput input)
        {
            var r = await Api.PostAsync("api/Pilgrim/Plans", input);
            if (r.Ok) return RedirectToAction(nameof(Plan), new { id = r.Body.GetProperty("data").GetInt32() });
            if (await StopAsync(r) is { } stop) return stop;
            AddErrors(r);
            var form = await Api.GetAsync<NewPlanForm>("api/Pilgrim/Plans/New");
            ViewData["Campaigns"] = form.Data?.Campaigns ?? new List<AgencyTrip>();
            return View(input);
        }

        [HttpGet("plans/{id:int}")]
        public async Task<IActionResult> Plan(int id)
        {
            var r = await Api.GetAsync<PlanPage>($"api/Pilgrim/Plans/{id}");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpPost("plans/{id:int}/regenerate")]
        public async Task<IActionResult> Regenerate(int id)
        {
            var r = await Api.PostAsync($"api/Pilgrim/Plans/{id}/Regenerate");
            if (await StopAsync(r) is { } stop) return stop;
            Flash("msg.plan_regenerated");
            return RedirectToAction(nameof(Plan), new { id });
        }

        // removes a stop or moves it within its day (up/down) or to another day
        [HttpPost("plans/{id:int}/stop")]
        public async Task<IActionResult> EditStop(int id, int day, int position, string op, int? toDay)
        {
            var r = await Api.PostAsync($"api/Pilgrim/Plans/{id}/Stop", new StopRequest(day, position, op, toDay));
            if (await StopAsync(r) is { } stop) return stop;
            return RedirectToAction(nameof(Plan), new { id });
        }

        // adds a place to the day where it fits best (or the day asked)
        [HttpPost("plans/{id:int}/add")]
        public async Task<IActionResult> AddStop(int id, string placeId, int? day)
        {
            var r = await Api.PostAsync($"api/Pilgrim/Plans/{id}/Add", new AddStopRequest(placeId, day));
            if (r.Status != System.Net.HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            Flash(r.Ok ? "msg.place_added" : "err.no_room", r.Ok ? "success" : "warning");
            return RedirectToAction(nameof(Plan), new { id });
        }

        [HttpPost("plans/{id:int}/delete")]
        public async Task<IActionResult> DeletePlan(int id)
        {
            var r = await Api.PostAsync($"api/Pilgrim/Plans/{id}/Delete");
            if (r.Ok) Flash("msg.plan_deleted");
            return RedirectToAction(nameof(Index));
        }
    }
}
