using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Web.Data;
using Riflo.Web.Models;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

/// <summary>The campaign's public page /t/{publicId}: programme, hotel, guide, join with the code, or book through the agency.</summary>
public class CampaignController(RifloDb db, CatalogueService catalogue) : BaseController
{
    private async Task<AgencyTrip?> LoadAsync(string publicId) => await db.AgencyTrips.Include(x => x.Agency).Include(x => x.Events).ThenInclude(e => e.Places).Include(x => x.Events).ThenInclude(e => e.CustomPlaces)
        .FirstOrDefaultAsync(x => x.PublicId == publicId);

    [HttpGet("t/{publicId}")]
    public async Task<IActionResult> Show(string publicId, string? error)
    {
        var trip = await LoadAsync(publicId);
        if (trip is null) return NotFound();
        bool verified = trip.Agency!.LicenseStatus == LicenseStatuses.Verified;
        if (!verified && !(User.IsInRole(Roles.Agency) && trip.Agency.OwnerUserId == UserId) && !User.IsInRole(Roles.Admin)) return NotFound();
        if (verified) { Stats.Count(db, trip.Id, "link_opened"); await db.SaveChangesAsync(); }
        bool isPilgrim = User.IsInRole(Roles.Pilgrim);
        bool member = isPilgrim && await db.TripMembers.AnyAsync(m => m.TripId == trip.Id && m.UserId == UserId && m.Status == "Active");
        return View(new CampaignView
        {
            Trip = trip, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id), PublicUrl = PublicUrl(publicId),
            IsMember = member, IsPilgrim = isPilgrim, Verified = verified, JoinError = error
        });
    }

    /// <summary>The pilgrim joins the campaign with the join code the agency gave them.</summary>
    [Authorize(Roles = Roles.Pilgrim), HttpPost("t/{publicId}/join"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Join(string publicId, string code)
    {
        var trip = await LoadAsync(publicId);
        if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
        if (trip.JoinCode is null || Codes.NormalizeJoinCode(code) != trip.JoinCode) return RedirectToAction(nameof(Show), new { publicId, error = "bad_code" });
        await PilgrimController.AddMemberAsync(db, trip, UserId);
        Flash("msg.joined");
        return RedirectToAction("Index", "Pilgrim");
    }

    /// <summary>"Join this campaign" for someone not yet booked: opens the agency's booking contact. Only the click is counted.</summary>
    [HttpGet("t/{publicId}/book")]
    public async Task<IActionResult> Book(string publicId)
    {
        var trip = await LoadAsync(publicId);
        if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
        Stats.Count(db, trip.Id, "join_clicked");
        await db.SaveChangesAsync();
        var a = trip.Agency;
        if (a.BookingWhatsApp is { } wa)
        {
            var text = T.F("campaign.booking_message", trip.Title, a.NameAr, PublicUrl(publicId));
            return Redirect($"https://wa.me/{wa}?text={Uri.EscapeDataString(text)}");
        }
        if (a.BookingUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https") return Redirect(u.ToString());
        return RedirectToAction(nameof(Show), new { publicId });
    }

    private string PublicUrl(string publicId) => $"{Request.Scheme}://{Request.Host}/t/{publicId}";
}
