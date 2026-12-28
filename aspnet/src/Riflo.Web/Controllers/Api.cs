using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Web.Data;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

[ApiController, Route("api/accounts")]
public class AccountsApiController(RifloDb db) : ControllerBase
{
    /// <summary>Whether a user name can be taken. Says nothing else about the account.</summary>
    [HttpGet("username-available"), EnableRateLimiting("lookup")]
    public async Task<IActionResult> UserNameAvailable([FromQuery] string userName)
    {
        if (!AccountRules.ValidUserName(userName)) return Ok(new { available = false, reason = "invalid" });
        if (AccountRules.Reserved.Contains(userName.Trim())) return Ok(new { available = false, reason = "reserved" });
        var taken = await db.Users.AnyAsync(u => u.UserNameNormalized == AccountRules.NormalizeUserName(userName));
        return Ok(new { available = !taken, reason = taken ? "taken" : null });
    }

    [Authorize, HttpGet("me")]
    public IActionResult Me() => Ok(new
    {
        id = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value),
        userName = User.Identity!.Name, displayName = User.FindFirst("display")?.Value,
        role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value
    });
}

[ApiController, Route("api/licenses")]
public class LicensesApiController(ILicenseVerifier verifier, RifloDb db) : ControllerBase
{
    /// <summary>Is this licence number in the registry of licensed Umrah companies, and is it already used by an account?</summary>
    [HttpGet("check"), EnableRateLimiting("lookup")]
    public async Task<IActionResult> Check([FromQuery] string number, CancellationToken ct)
    {
        var r = await verifier.CheckAsync(number, ct);
        var used = r.Number.Length > 0 && await db.Agencies.AnyAsync(a => a.LicenseNumber == r.Number && a.LicenseStatus != LicenseStatuses.Rejected, ct);
        return Ok(new { found = r.Found, number = r.Number, companyNameAr = r.CompanyNameAr, companyNameEn = r.CompanyNameEn, kind = r.Kind, alreadyRegistered = used });
    }
}

[ApiController, Route("api/places")]
public class PlacesApiController(CatalogueService catalogue) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? lang, [FromQuery] string city = "madinah")
    {
        var l = Texts.Normalize(lang);
        var places = await catalogue.PublishedAsync(city);
        return Ok(places.Select(p =>
        {
            var t = p.Text(l);
            return new { p.Id, name = t.Name, summary = t.Summary, p.Category, lat = p.Location.Lat, lng = p.Location.Lng, p.VisitMinutes, p.CostPerPerson, hours = t.Hours, etiquette = t.Etiquette, p.BestTime, p.Sacred, p.Source };
        }));
    }
}

[ApiController, Route("api/campaigns")]
public class CampaignsApiController(RifloDb db) : ControllerBase
{
    /// <summary>A verified agency's public campaign: programme and contacts. No member data.</summary>
    [HttpGet("{publicId}")]
    public async Task<IActionResult> Get(string publicId)
    {
        var t = await db.AgencyTrips.AsNoTracking().Include(x => x.Agency).Include(x => x.Events).ThenInclude(e => e.Places).Include(x => x.Events).ThenInclude(e => e.CustomPlaces)
            .FirstOrDefaultAsync(x => x.PublicId == publicId);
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
}

public sealed record PreviewRequest(DateOnly StartDate, DateOnly EndDate, string[]? Interests, bool RelaxedPace, string? Transport, bool StartAfterFajr, int? RestAfterDhuhr, string? CampaignPublicId);

[ApiController, Route("api/plans")]
public class PlansApiController(RifloDb db, CatalogueService catalogue) : ControllerBase
{
    /// <summary>A plan without saving it: for trying the planner (the pages save plans).</summary>
    [HttpPost("preview"), EnableRateLimiting("lookup")]
    public async Task<IActionResult> Preview(PreviewRequest r)
    {
        if (r.EndDate < r.StartDate || r.EndDate.DayNumber - r.StartDate.DayNumber >= Planner.MaxDays) return BadRequest(new { error = "dates" });
        AgencyLink? agency = null;
        LatLng start = PlanService.Madinah;
        if (!string.IsNullOrEmpty(r.CampaignPublicId))
        {
            var t = await db.AgencyTrips.AsNoTracking().Include(x => x.Agency).Include(x => x.Events).ThenInclude(e => e.Places).Include(x => x.Events).ThenInclude(e => e.CustomPlaces)
                .FirstOrDefaultAsync(x => x.PublicId == r.CampaignPublicId && x.Agency!.LicenseStatus == LicenseStatuses.Verified);
            if (t is null) return NotFound();
            agency = PlanService.ToAgencyLink(t);
            start = new LatLng(t.HotelLat, t.HotelLng);
        }
        var prefs = new TripPreferences
        {
            StartDate = r.StartDate, EndDate = r.EndDate, Interests = (r.Interests ?? new[] { Categories.Religious, Categories.History }).Where(Categories.All.Contains).ToList(),
            RelaxedPace = r.RelaxedPace, Transport = r.Transport is "walk" or "taxi" ? r.Transport : "auto", StartAfterFajr = r.StartAfterFajr,
            RestAfterDhuhr = r.RestAfterDhuhr is >= 30 and <= 240 ? r.RestAfterDhuhr : null, Start = start, Agency = agency
        };
        var plan = Planner.GeneratePlan(prefs, await catalogue.PublishedAsync(), PlanService.Prayers);
        return Ok(new
        {
            days = plan.Days.Select(d => new
            {
                date = d.Date,
                stops = d.Stops.Select(s => new { s.PlaceId, start = RequestText.Hm(s.Start), s.TravelFromPrevious, s.Mode, s.DistanceKm, s.Warning }),
                breaks = d.Breaks.Select(b => new { b.Kind, at = RequestText.Hm(b.At), until = RequestText.Hm(b.Until), prayer = b.Prayer?.ToString() })
            }),
            unscheduled = plan.Unscheduled.Select(u => new { u.PlaceId, u.Reason, u.CanFitOn })
        });
    }
}

[ApiController, Route("api/agency"), Authorize(Roles = Roles.Agency)]
public class AgencyApiController(RifloDb db) : ControllerBase
{
    /// <summary>The agency's numbers: trips, members, buses, seats and riders.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var uid = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var agency = await db.Agencies.AsNoTracking().FirstOrDefaultAsync(a => a.OwnerUserId == uid);
        if (agency is null) return NotFound();
        var trips = await db.AgencyTrips.AsNoTracking().Where(t => t.AgencyId == agency.Id)
            .Select(t => new
            {
                t.Id, t.Title, t.StartDate, t.EndDate,
                members = t.Members.Count(m => m.Status == "Active"),
                buses = t.Buses.Count, seats = t.Buses.Sum(b => (int?)b.Capacity) ?? 0,
                riders = t.Members.Count(m => m.Status == "Active" && m.BusId != null)
            }).ToListAsync();
        return Ok(new
        {
            agency = agency.NameAr, licenseStatus = agency.LicenseStatus,
            totals = new { trips = trips.Count, members = trips.Sum(t => t.members), buses = trips.Sum(t => t.buses), seats = trips.Sum(t => t.seats), riders = trips.Sum(t => t.riders), unassigned = trips.Sum(t => t.members - t.riders) },
            trips = trips.Select(t => new { t.Id, t.Title, t.StartDate, t.EndDate, t.members, t.buses, t.seats, t.riders, unassigned = t.members - t.riders })
        });
    }
}

[ApiController, Route("api/admin"), Authorize(Roles = Roles.Admin)]
public class AdminApiController(RifloDb db) : ControllerBase
{
    [HttpGet("stats")]
    public async Task<IActionResult> Stats() => Ok(new
    {
        users = await db.Users.CountAsync(), pilgrims = await db.Users.CountAsync(u => u.Role == Roles.Pilgrim),
        agencies = await db.Agencies.CountAsync(), agenciesPending = await db.Agencies.CountAsync(a => a.LicenseStatus == LicenseStatuses.Pending),
        trips = await db.AgencyTrips.CountAsync(), members = await db.TripMembers.CountAsync(m => m.Status == "Active"),
        buses = await db.Buses.CountAsync(), places = await db.Places.CountAsync(), placesPublished = await db.Places.CountAsync(p => p.Status == "published")
    });
}
