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
            bool guest = User.IsInRole(Roles.Guest) && User.FindFirst(GuestAccess.TripClaim)?.Value == trip.Id.ToString();
            bool member = guest || isPilgrim && await db.TripMembers.AnyAsync(m => m.TripId == trip.Id && m.UserId == UserId && m.Status == "Active");
            trip.JoinCode = null; // the code is given by the agency, never shown on the page
            bool owner = User.IsInRole(Roles.Agency) && trip.Agency.OwnerUserId == UserId;
            return Ok(new CampaignView
            {
                Trip = trip, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id), PublicUrl = PublicUrl(publicId),
                IsMember = member, IsPilgrim = isPilgrim, IsGuest = guest, Verified = verified,
                // notices are for the campaign's riders, not for every visitor
                Notices = member || owner ? await db.TripNotices.AsNoTracking().Where(n => n.TripId == trip.Id).OrderByDescending(n => n.CreatedAt).Take(5).ToListAsync() : new(),
                VisitorName = User.Identity?.IsAuthenticated == true ? User.FindFirst(TokenService.DisplayClaim)?.Value : null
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

        // POST api/Campaigns/{publicId}/Guest   body: { code, name }   → { data: { key, until } }
        // Joining without an account: the campaign's join code and a display name, nothing else (no phone, e-mail or ID).
        // The answer carries the guest's key once; only its hash is kept.
        [HttpPost("{publicId}/Guest"), AllowAnonymous, EnableRateLimiting("auth")]
        public async Task<IActionResult> GuestJoin(string publicId, [FromBody] GuestJoinInput input)
        {
            var trip = await LoadAsync(publicId);
            if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
            var errors = new Dictionary<string, string>();
            var name = string.Join(' ', (input.Name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length is < 2 or > 80) errors[nameof(input.Name)] = "err.guest_name";
            if (trip.JoinCode is null || Codes.NormalizeJoinCode(input.Code) != trip.JoinCode) errors[nameof(input.Code)] = "err.bad_code";
            else if (GuestAccess.Today > GuestAccess.LastDay(trip)) errors[nameof(input.Code)] = "err.trip_over";
            if (errors.Count > 0) return FormErrors(errors);
            var member = new TripMember { TripId = trip.Id, GuestName = name };
            db.TripMembers.Add(member);
            Stats.Count(db, trip.Id, "joined");
            await db.SaveChangesAsync();
            string key = GuestAccess.NewToken();
            db.GuestTokens.Add(new GuestToken { MemberId = member.Id, TokenHash = GuestAccess.Hash(key) });
            await db.SaveChangesAsync();
            return Ok(new { message = "msg.joined", data = new { key, until = GuestAccess.LastDay(trip) } });
        }

        // POST api/Campaigns/{publicId}/Book   body: BookingInput   → { data: requestId, url }
        // The request is kept for the campaign to follow up, then the visitor goes straight to the campaign's WhatsApp
        // (or its booking page) with a message that carries the request number.
        [HttpPost("{publicId}/Book"), AllowAnonymous, EnableRateLimiting("auth")]
        public async Task<IActionResult> Book(string publicId, [FromBody] BookingInput input)
        {
            var trip = await LoadAsync(publicId);
            if (trip is null || trip.Agency!.LicenseStatus != LicenseStatuses.Verified) return NotFound();
            var errors = new Dictionary<string, string>();
            var name = (input.Name ?? "").Trim();
            if (name.Length is < 2 or > 80) errors[nameof(input.Name)] = "err.booking_name";
            string? phone = AccountRules.NormalizePhone(input.Phone);
            if (!string.IsNullOrWhiteSpace(input.Phone) && phone is null) errors[nameof(input.Phone)] = "err.phone";
            if (input.People is < 1 or > 50) errors[nameof(input.People)] = "err.booking_people";
            if ((input.Note ?? "").Length > 300) errors[nameof(input.Note)] = "err.booking_note";
            if (errors.Count > 0) return FormErrors(errors);
            var req = new BookingRequest
            {
                TripId = trip.Id, UserId = User.IsInRole(Roles.Guest) || User.Identity?.IsAuthenticated != true ? null : UserId, Name = name, Phone = phone, People = input.People,
                Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim()
            };
            db.BookingRequests.Add(req);
            Stats.Count(db, trip.Id, "join_clicked");
            await db.SaveChangesAsync();
            return Ok(new { data = req.Id, url = ContactUrl(trip, T.F("campaign.booking_message_req", trip.Title, name, input.People, req.Id, PublicUrl(publicId))) });
        }

        /// <summary>The campaign's WhatsApp (booking number, else the guide's) with a ready message; else its https booking page.</summary>
        public static string? ContactUrl(AgencyTrip trip, string message)
        {
            var a = trip.Agency!;
            if ((a.BookingWhatsApp ?? a.GuideWhatsApp) is { } wa) return $"https://wa.me/{wa}?text={Uri.EscapeDataString(message)}";
            if (a.BookingUrl is { } b && Uri.TryCreate(b, UriKind.Absolute, out var u) && u.Scheme == "https") return u.ToString();
            return null;
        }
    }
}
