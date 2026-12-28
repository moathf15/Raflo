using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The campaign's pages (/agency): trips, programme, buses, riders. Data from api/Agency.
    [Authorize(Roles = Roles.Agency), Route("agency")]
    public class AgencyController : BaseController
    {
        private IActionResult BackToTrip(int id, string tab) => RedirectToAction(nameof(Trip), new { id, tab });

        // after a change on a trip: a refused change shows its reason, a done one its message
        private async Task<IActionResult> AfterChange(Riflo.Services.ApiResult<System.Text.Json.JsonElement> r, int id, string tab)
        {
            if (r.Status != HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            if (r.Ok) Flash(r.Body.TryGetProperty("message", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.String ? m.GetString() : null);
            else Flash(r.Message ?? "err.save", "danger");
            return BackToTrip(id, tab);
        }

        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            var r = await Api.GetAsync<AgencyDashboard>("api/Agency/Dashboard");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpGet("settings")]
        public async Task<IActionResult> Settings()
        {
            var r = await Api.GetAsync<AgencySettingsPage>("api/Agency/Settings");
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["Agency"] = r.Data!.Agency;
            return View(r.Data.Input);
        }

        [HttpPost("settings")]
        public async Task<IActionResult> Settings(AgencySettingsInput input)
        {
            var r = await Api.PostAsync("api/Agency/Settings", input);
            if (r.Ok) { Flash("msg.saved"); return RedirectToAction(nameof(Index)); }
            if (await StopAsync(r) is { } stop) return stop;
            AddErrors(r);
            ViewData["Agency"] = (await Api.GetAsync<AgencySettingsPage>("api/Agency/Settings")).Data?.Agency;
            return View(input);
        }

        [HttpGet("trips/new")]
        public async Task<IActionResult> NewTrip()
        {
            var r = await Api.GetAsync<TripInput>("api/Agency/Trips/New");
            return await StopAsync(r) ?? View("TripForm", r.Data);
        }

        [HttpGet("trips/{id:int}/edit")]
        public async Task<IActionResult> EditTrip(int id)
        {
            var r = await Api.GetAsync<TripInput>($"api/Agency/Trips/{id}/Form");
            return await StopAsync(r) ?? View("TripForm", r.Data);
        }

        [HttpPost("trips/save")]
        public async Task<IActionResult> SaveTrip(TripInput input)
        {
            var r = await Api.PostAsync("api/Agency/Trips", input);
            if (r.Ok) { Flash("msg.saved"); return RedirectToAction(nameof(Trip), new { id = r.Body.GetProperty("data").GetInt32() }); }
            if (await StopAsync(r) is { } stop) return stop;
            AddErrors(r);
            return View("TripForm", input);
        }

        [HttpPost("trips/{id:int}/delete")]
        public async Task<IActionResult> DeleteTrip(int id)
        {
            var r = await Api.PostAsync($"api/Agency/Trips/{id}/Delete");
            if (await StopAsync(r) is { } stop) return stop;
            Flash("msg.deleted");
            return RedirectToAction(nameof(Index));
        }

        [HttpGet("trips/{id:int}")]
        public async Task<IActionResult> Trip(int id)
        {
            var r = await Api.GetAsync<TripDetail>($"api/Agency/Trips/{id}");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpPost("trips/{tripId:int}/events")]
        public async Task<IActionResult> SaveEvent(int tripId, EventInput input) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{tripId}/Events", input), tripId, "programme");

        [HttpPost("trips/{id:int}/events/{eventId:int}/delete")]
        public async Task<IActionResult> DeleteEvent(int id, int eventId) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{id}/Events/{eventId}/Delete"), id, "programme");

        [HttpPost("trips/{id:int}/events/{eventId:int}/custom/{customId:int}/delete")]
        public async Task<IActionResult> DeleteCustomPlace(int id, int eventId, int customId) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{id}/Events/{eventId}/Custom/{customId}/Delete"), id, "programme");

        [HttpPost("trips/{tripId:int}/buses")]
        public async Task<IActionResult> SaveBus(int tripId, BusInput input) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{tripId}/Buses", input), tripId, "buses");

        [HttpPost("trips/{id:int}/buses/{busId:int}/delete")]
        public async Task<IActionResult> DeleteBus(int id, int busId) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{id}/Buses/{busId}/Delete"), id, "buses");

        // puts a rider on a bus (or none), within the bus's seats
        [HttpPost("trips/{id:int}/members/{memberId:int}/bus")]
        public async Task<IActionResult> AssignBus(int id, int memberId, int? busId) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{id}/Members/{memberId}/Bus", new BusAssignRequest(busId)), id, "riders");

        // seats every rider without a bus in the free seats, bus by bus
        [HttpPost("trips/{id:int}/members/auto-assign")]
        public async Task<IActionResult> AutoAssign(int id)
        {
            var r = await Api.PostAsync($"api/Agency/Trips/{id}/Members/AutoAssign");
            if (await StopAsync(r) is { } stop) return stop;
            bool all = r.Body.GetProperty("waiting").GetInt32() == 0;
            Flash(r.Body.GetProperty("message").GetString(), all ? "success" : "warning");
            return BackToTrip(id, "riders");
        }

        [HttpPost("trips/{id:int}/members/{memberId:int}/remove")]
        public async Task<IActionResult> RemoveMember(int id, int memberId) =>
            await AfterChange(await Api.PostAsync($"api/Agency/Trips/{id}/Members/{memberId}/Remove"), id, "riders");

        // the riders list per bus, as CSV (opens in Excel)
        [HttpGet("trips/{id:int}/riders.csv")]
        public async Task<IActionResult> RidersCsv(int id)
        {
            var f = await Api.FileAsync($"api/Agency/Trips/{id}/Riders.csv");
            if (f.Status != HttpStatusCode.OK) return StatusCode((int)f.Status);
            return File(f.Bytes, "text/csv", f.FileName ?? $"riders-{id}.csv");
        }

        [HttpGet("trips/{id:int}/qr.png")]
        public async Task<IActionResult> Qr(int id)
        {
            var f = await Api.FileAsync($"api/Agency/Trips/{id}/Qr.png");
            if (f.Status != HttpStatusCode.OK) return StatusCode((int)f.Status);
            return File(f.Bytes, "image/png");
        }
    }
}
