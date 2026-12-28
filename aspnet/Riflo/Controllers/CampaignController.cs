using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The campaign's public page /t/{publicId}: programme, hotel, guide, join with the code, or book through the agency
    public class CampaignController : BaseController
    {
        [HttpGet("t/{publicId}")]
        public async Task<IActionResult> Show(string publicId, string? error)
        {
            var r = await Api.GetAsync<CampaignView>($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Page");
            if (await StopAsync(r) is { } stop) return stop;
            r.Data!.JoinError = error;
            return View(r.Data);
        }

        // the pilgrim joins the campaign with the join code the agency gave them
        [Authorize(Roles = Roles.Pilgrim), HttpPost("t/{publicId}/join"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Join(string publicId, string code)
        {
            var r = await Api.PostAsync($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Join", new CodeRequest(code));
            if (r.Status == System.Net.HttpStatusCode.BadRequest) return RedirectToAction(nameof(Show), new { publicId, error = "bad_code" });
            if (await StopAsync(r) is { } stop) return stop;
            Flash("msg.joined");
            return RedirectToAction("Index", "Pilgrim");
        }

        // "Join this campaign" for someone not yet booked: opens the agency's booking contact
        [HttpGet("t/{publicId}/book")]
        public async Task<IActionResult> Book(string publicId)
        {
            var r = await Api.PostAsync($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Book");
            if (await StopAsync(r) is { } stop) return stop;
            string? url = r.Body.GetProperty("url").ValueKind == JsonValueKind.String ? r.Body.GetProperty("url").GetString() : null;
            return url is null ? RedirectToAction(nameof(Show), new { publicId }) : Redirect(url);
        }
    }
}
