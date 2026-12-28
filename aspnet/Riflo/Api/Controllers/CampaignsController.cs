using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Models;
using Riflo.Services;

namespace Riflo.Api.Controllers
{
    public sealed record CodeRequest(string? Code);

    // A campaign's public page /t/{publicId}: programme, hotel, guide; join with the code; book through the agency
    // URL: api/Campaigns
    [Route("api/[controller]")]
    public class CampaignsController(ApplicationDbContext db, CatalogueService catalogue) : ApiBase
    {
        private Task<AgencyTrip?> LoadAsync(string publicId) => db.AgencyTrips.Include(x => x.Agency).Include(x => x.Events).ThenInclude(e => e.Places)
            .Include(x => x.Events).ThenInclude(e => e.CustomPlaces).AsSplitQuery().FirstOrDefaultAsync(x => x.PublicId == publicId);

        // GET api/Campaigns/{publicId}   → a verified agency's programme and contacts (no member data)
        [HttpGet("{publicId}"), AllowAnonymous]
        public async Task<IActionResult> Get(string publicId)
        {
            var t = await LoadAsync(publicId);
            if (t is null || t.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
            return Ok(new
            {
                agency = t.Agency.NameAr, agencyEn = t.Agency.NameEn, t.Title, t.HotelName, hotel = new { lat = t.HotelLat, lng = t.HotelLng }, t.StartDate, t.EndDate,
                guideWhatsApp = t.Agency.GuideWhatsApp, bookingWhatsApp = t.Agency.BookingWhatsApp, bookingUrl = t.Agency.BookingUrl,
                programme = t.Events.OrderBy(e => e.EventDate).ThenBy(e => e.StartMinute).Select(e => new
                {
                    date = e.EventDate, start = RequestText.Hm(e.StartMinute), end = RequestText.Hm(e.EndMinute), type = e.EventType, e.Note,
                    places = e.Places.Select(p => p.PlaceId), customPlaces = e.CustomPlaces.Select(c => new { c.Name, c.Lat, c.Lng })
                })
            });
        }

        // GET api/Campaigns/{publicId}/Page   → everything the campaign page shows. Counts "link_opened".
        // A campaign whose licence is not verified yet is seen only by its own agency and the admin.
        [HttpGet("{publicId}/Page"), AllowAnonymous]
        public async Task<IActionResult> Page(string publicId)
        {
            var trip = await LoadAsync(publicId);
            if (trip is null) return NotFound();
            bool verified = trip.Agency!.LicenseStatus == LicenseStatuses.Verified;
            if (!verified && !(User.IsInRole(Roles.Agency) && trip.Agency.OwnerUserId == UserId) && !User.IsInRole(Roles.Admin)) return NotFound();
            if (verified) { Stats.Count(db, trip.Id, "link_opened"); await db.SaveChangesAsync(); }
            bool isPilgrim = User.IsInRole(Roles.Pilgrim);
            bool member = isPilgrim && await db.TripMembers.AnyAsync(m => m.TripId == trip.Id && m.UserId == UserId && m.Status == "Active");
            trip.JoinCode = null; // the code is given by the agency, never shown on the page
            return Ok(new CampaignView
            {
                Trip = trip, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id), PublicUrl = PublicUrl(publicId),
                IsMember = member, IsPilgrim = isPilgrim, Verified = verified
            });
        }

        // POST api/Campaigns/{publicId}/Join   body: { code }   (pilgrim)
        [HttpPost("{publicId}/Join"), Authorize(Roles = Roles.Pilgrim), EnableRateLimiting("auth")]
        public async Task<IActionResult> Join(string publicId, [FromBody] CodeRequest r)
        {
            var trip = await LoadAsync(publicId);
            if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
            if (trip.JoinCode is null || Codes.NormalizeJoinCode(r.Code) != trip.JoinCode) return Fail("bad_code");
            await PilgrimController.AddMemberAsync(db, trip, UserId);
            return Done("msg.joined");
        }

        // POST api/Campaigns/{publicId}/Book   → { url }: the agency's WhatsApp or booking page. Only the click is counted.
        [HttpPost("{publicId}/Book"), AllowAnonymous]
        public async Task<IActionResult> Book(string publicId)
        {
            var trip = await LoadAsync(publicId);
            if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
            Stats.Count(db, trip.Id, "join_clicked");
            await db.SaveChangesAsync();
            var a = trip.Agency;
            string? url = null;
            if (a.BookingWhatsApp is { } wa) url = $"https://wa.me/{wa}?text={Uri.EscapeDataString(T.F("campaign.booking_message", trip.Title, a.NameAr, PublicUrl(publicId)))}";
            else if (a.BookingUrl is { } b && Uri.TryCreate(b, UriKind.Absolute, out var u) && u.Scheme == "https") url = u.ToString();
            return Ok(new { url });
        }
    }
}
