using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Services;

namespace Riflo.Api.Controllers
{
    public sealed record PreviewRequest(DateOnly StartDate, DateOnly EndDate, string[]? Interests, bool RelaxedPace, string? Transport, bool StartAfterFajr, int? RestAfterDhuhr, string? CampaignPublicId);

    // The planner without saving: for trying it (the pilgrim's pages save plans through api/Pilgrim)
    // URL: api/Plans
    [Route("api/[controller]")]
    public class PlansController(ApplicationDbContext db, CatalogueService catalogue) : ApiBase
    {
        // POST api/Plans/Preview
        [HttpPost("Preview"), EnableRateLimiting("lookup")]
        public async Task<IActionResult> Preview([FromBody] PreviewRequest r)
        {
            if (r.EndDate < r.StartDate || r.EndDate.DayNumber - r.StartDate.DayNumber >= Planner.MaxDays) return Fail("err.plan_dates");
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
}
