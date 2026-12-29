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

        // joining as a guest: the join code and a name, no account. The key stays on this phone (cookie).
        [HttpPost("t/{publicId}/guest"), EnableRateLimiting("auth")]
        public async Task<IActionResult> GuestJoin(string publicId, GuestJoinInput input)
        {
            if (User.Identity?.IsAuthenticated == true) return RedirectToAction(nameof(Show), new { publicId });
            var r = await Api.PostAsync($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Guest", input);
            if (r.Ok)
            {
                var data = r.Body.GetProperty("data");
                SetGuestCookie(data.GetProperty("key").GetString()!, DateOnly.Parse(data.GetProperty("until").GetString()!));
                Flash("msg.joined");
                return RedirectToAction("Index", "Guest");
            }
            if (r.Status != System.Net.HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            var page = await Api.GetAsync<CampaignView>($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Page");
            if (await StopAsync(page) is { } stop2) return stop2;
            AddErrors(r);
            ViewData["GuestInput"] = input;
            return View(nameof(Show), page.Data);
        }

        // "Join this campaign" for someone not yet booked: a short request (kept for the campaign), then its WhatsApp
        [HttpGet("t/{publicId}/book")]
        public async Task<IActionResult> Book(string publicId)
        {
            var r = await Api.GetAsync<CampaignView>($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Page");
            if (await StopAsync(r) is { } stop) return stop;
            if (!r.Data!.Verified) return NotFound();
            ViewData["Campaign"] = r.Data;
            return View(new BookingInput { Name = r.Data.VisitorName ?? "" });
        }

        [HttpPost("t/{publicId}/book"), EnableRateLimiting("auth")]
        public async Task<IActionResult> Book(string publicId, BookingInput input)
        {
            var r = await Api.PostAsync($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Book", input);
            if (r.Ok)
            {
                // a page, not a redirect: the site's CSP (form-action 'self') would stop a form from leaving for WhatsApp
                string? url = r.Body.GetProperty("url").ValueKind == JsonValueKind.String ? r.Body.GetProperty("url").GetString() : null;
                ViewData["Url"] = url; ViewData["RequestId"] = r.Body.GetProperty("data").GetInt32(); ViewData["PublicId"] = publicId;
                return View("Booked");
            }
            if (r.Status != System.Net.HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            AddErrors(r);
            var page = await Api.GetAsync<CampaignView>($"api/Campaigns/{Uri.EscapeDataString(publicId)}/Page");
            if (await StopAsync(page) is { } stop2) return stop2;
            ViewData["Campaign"] = page.Data;
            return View(input);
        }
    }
}
