using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Web.Data;
using Riflo.Web.Models;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

[Authorize(Roles = Roles.Pilgrim), Route("me")]
public class PilgrimController(RifloDb db, CatalogueService catalogue, PlanService plans) : BaseController
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == UserId);
        var memberships = await db.TripMembers.AsNoTracking().Where(m => m.UserId == UserId && m.Status == "Active")
            .Include(m => m.Bus).Include(m => m.Trip!).ThenInclude(t => t.Agency)
            .Include(m => m.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.Places)
            .Include(m => m.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.CustomPlaces)
            .OrderByDescending(m => m.Trip!.StartDate).ToListAsync();
        var myPlans = await db.PilgrimPlans.AsNoTracking().Where(p => p.UserId == UserId).OrderByDescending(p => p.UpdatedAt).ToListAsync();
        return View(new PilgrimDashboard { User = user, Memberships = memberships, Plans = myPlans, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id) });
    }

    /// <summary>Join with a code from the dashboard (the same code as on the campaign page).</summary>
    [HttpPost("join"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Join(string code)
    {
        var c = Codes.NormalizeJoinCode(code);
        var trip = c.Length == 0 ? null : await db.AgencyTrips.Include(t => t.Agency).FirstOrDefaultAsync(t => t.JoinCode == c && t.Agency!.LicenseStatus == LicenseStatuses.Verified);
        if (trip is null) { Flash("err.bad_code", "danger"); return RedirectToAction(nameof(Index)); }
        await AddMemberAsync(db, trip, UserId);
        Flash("msg.joined");
        return RedirectToAction(nameof(Index));
    }

    public static async Task AddMemberAsync(RifloDb db, AgencyTrip trip, int userId)
    {
        var existing = await db.TripMembers.FirstOrDefaultAsync(m => m.TripId == trip.Id && m.UserId == userId);
        if (existing is null) db.TripMembers.Add(new TripMember { TripId = trip.Id, UserId = userId });
        else if (existing.Status != "Active") { existing.Status = "Active"; existing.BusId = null; existing.JoinedAt = DateTime.UtcNow; }
        else return;
        Stats.Count(db, trip.Id, "joined");
        await db.SaveChangesAsync();
    }

    [HttpPost("leave/{tripId:int}")]
    public async Task<IActionResult> Leave(int tripId)
    {
        var m = await db.TripMembers.FirstOrDefaultAsync(x => x.TripId == tripId && x.UserId == UserId && x.Status == "Active");
        if (m is not null) { m.Status = "Removed"; m.BusId = null; await db.SaveChangesAsync(); Flash("msg.left"); }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("plans/new")]
    public async Task<IActionResult> NewPlan(int? trip)
    {
        var input = new PlanInput { StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)), EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)).AddDays(2) };
        var campaign = trip is int id ? await MyCampaignAsync(id) : null;
        if (campaign is not null) { input.AgencyTripId = campaign.Id; input.StartDate = campaign.StartDate; input.EndDate = campaign.EndDate; input.Title = campaign.Title; }
        await CampaignsForViewAsync();
        return View(input);
    }

    [HttpPost("plans/new")]
    public async Task<IActionResult> NewPlan(PlanInput input)
    {
        var campaign = input.AgencyTripId is int id ? await MyCampaignAsync(id) : null;
        if (input.AgencyTripId is not null && campaign is null) ModelState.AddModelError(nameof(input.AgencyTripId), T["err.not_member"]);
        if (input.EndDate < input.StartDate || input.EndDate.DayNumber - input.StartDate.DayNumber >= Planner.MaxDays) ModelState.AddModelError(nameof(input.EndDate), T["err.plan_dates"]);
        var interests = input.Interests.Where(Categories.All.Contains).Distinct().ToList();
        if (interests.Count == 0) ModelState.AddModelError(nameof(input.Interests), T["err.interests"]);
        if (input.Travellers is < 1 or > 20) ModelState.AddModelError(nameof(input.Travellers), T["err.travellers"]);
        int? rs = Minutes(input.RawdahStart), re = Minutes(input.RawdahEnd);
        bool rawdah = input.RawdahDate is not null && rs is not null && re is not null;
        if (rawdah && (re <= rs || input.RawdahDate < input.StartDate || input.RawdahDate > input.EndDate)) ModelState.AddModelError(nameof(input.RawdahDate), T["err.rawdah"]);
        if (!ModelState.IsValid) { await CampaignsForViewAsync(); return View(input); }
        var plan = new PilgrimPlan
        {
            UserId = UserId, AgencyTripId = campaign?.Id, Title = string.IsNullOrWhiteSpace(input.Title) ? T["plan.default_title"] : input.Title.Trim()[..Math.Min(120, input.Title.Trim().Length)],
            StartDate = input.StartDate, EndDate = input.EndDate, Travellers = input.Travellers, Interests = string.Join(",", interests), RelaxedPace = input.RelaxedPace,
            Transport = input.Transport is "walk" or "taxi" ? input.Transport : "auto", StartAfterFajr = input.StartAfterFajr,
            RestAfterDhuhr = input.RestAfterDhuhr is >= 30 and <= 240 ? input.RestAfterDhuhr : null,
            FirstDayStart = Minutes(input.FirstDayStart), LastDayEnd = Minutes(input.LastDayEnd),
            StartLat = campaign?.HotelLat, StartLng = campaign?.HotelLng, StartLabel = campaign?.HotelName,
            RawdahDate = rawdah ? input.RawdahDate : null, RawdahStart = rawdah ? rs : null, RawdahEnd = rawdah ? re : null
        };
        db.PilgrimPlans.Add(plan);
        await db.SaveChangesAsync();
        await plans.GenerateAsync(plan);
        if (campaign is not null) { Stats.Count(db, campaign.Id, "plan_created"); await db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Plan), new { id = plan.Id });
    }

    [HttpGet("plans/{id:int}")]
    public async Task<IActionResult> Plan(int id)
    {
        var plan = await db.PilgrimPlans.Include(p => p.Stops).FirstOrDefaultAsync(p => p.Id == id && p.UserId == UserId);
        if (plan is null) return NotFound();
        var (prefs, days, byId, unscheduled) = await plans.LayoutAsync(plan);
        return View(new PlanPage { Plan = plan, Prefs = prefs, Days = days, ById = byId, Unscheduled = unscheduled });
    }

    [HttpPost("plans/{id:int}/regenerate")]
    public async Task<IActionResult> Regenerate(int id)
    {
        var plan = await db.PilgrimPlans.FirstOrDefaultAsync(p => p.Id == id && p.UserId == UserId);
        if (plan is null) return NotFound();
        await plans.GenerateAsync(plan);
        Flash("msg.plan_regenerated");
        return RedirectToAction(nameof(Plan), new { id });
    }

    /// <summary>Removes a stop or moves it within its day (up/down) or to another day.</summary>
    [HttpPost("plans/{id:int}/stop")]
    public async Task<IActionResult> EditStop(int id, int day, int position, string op, int? toDay)
    {
        var plan = await db.PilgrimPlans.Include(p => p.Stops).FirstOrDefaultAsync(p => p.Id == id && p.UserId == UserId);
        if (plan is null) return NotFound();
        var dayCount = Planner.TripDates(plan.StartDate, plan.EndDate).Count;
        var lists = Enumerable.Range(0, dayCount).Select(d => plan.Stops.Where(s => s.DayIndex == d).OrderBy(s => s.Position).Select(s => s.PlaceId).ToList()).ToList();
        if (day < 0 || day >= dayCount || position < 0 || position >= lists[day].Count) return RedirectToAction(nameof(Plan), new { id });
        var placeId = lists[day][position];
        switch (op)
        {
            case "remove": lists[day].RemoveAt(position); break;
            case "up" when position > 0: (lists[day][position - 1], lists[day][position]) = (lists[day][position], lists[day][position - 1]); break;
            case "down" when position < lists[day].Count - 1: (lists[day][position + 1], lists[day][position]) = (lists[day][position], lists[day][position + 1]); break;
            case "move" when toDay is int td && td >= 0 && td < dayCount && td != day: lists[day].RemoveAt(position); lists[td].Add(placeId); break;
        }
        await SaveStopsAsync(plan, lists);
        return RedirectToAction(nameof(Plan), new { id });
    }

    /// <summary>Adds a place to the day where it fits best (or the day asked), at its best position.</summary>
    [HttpPost("plans/{id:int}/add")]
    public async Task<IActionResult> AddStop(int id, string placeId, int? day)
    {
        var plan = await db.PilgrimPlans.Include(p => p.Stops).FirstOrDefaultAsync(p => p.Id == id && p.UserId == UserId);
        if (plan is null) return NotFound();
        var (prefs, days, byId, _) = await plans.LayoutAsync(plan);
        if (!byId.TryGetValue(placeId, out var place) || place.Status != "published") return RedirectToAction(nameof(Plan), new { id });
        var dates = days.Select(d => d.Date).ToList();
        var lists = days.Select((d, i) => (IReadOnlyList<string>)plan.Stops.Where(s => s.DayIndex == i).OrderBy(s => s.Position).Select(s => s.PlaceId).ToList()).ToList();
        (int DayIndex, List<string> PlaceIds)? fit = null;
        if (day is int di && di >= 0 && di < dates.Count && Planner.BestInsertion(place, lists[di], dates[di], byId, prefs, PlanService.Prayers(dates[di])) is { } f) fit = (di, f.PlaceIds);
        fit ??= Planner.SuggestDay(place, lists, dates, byId, prefs, PlanService.Prayers);
        if (fit is null) { Flash("err.no_room", "warning"); return RedirectToAction(nameof(Plan), new { id }); }
        var next = lists.Select(l => l.ToList()).ToList();
        next[fit.Value.DayIndex] = fit.Value.PlaceIds;
        await SaveStopsAsync(plan, next);
        Flash("msg.place_added");
        return RedirectToAction(nameof(Plan), new { id });
    }

    [HttpPost("plans/{id:int}/delete")]
    public async Task<IActionResult> DeletePlan(int id)
    {
        var plan = await db.PilgrimPlans.FirstOrDefaultAsync(p => p.Id == id && p.UserId == UserId);
        if (plan is not null) { db.PilgrimPlans.Remove(plan); await db.SaveChangesAsync(); Flash("msg.plan_deleted"); }
        return RedirectToAction(nameof(Index));
    }

    private async Task SaveStopsAsync(PilgrimPlan plan, List<List<string>> lists)
    {
        db.PlanStops.RemoveRange(plan.Stops);
        await db.SaveChangesAsync();
        for (int d = 0; d < lists.Count; d++)
            for (int i = 0; i < lists[d].Count; i++)
                db.PlanStops.Add(new PlanStop { PlanId = plan.Id, DayIndex = d, Position = i, PlaceId = lists[d][i] });
        plan.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task<AgencyTrip?> MyCampaignAsync(int tripId) =>
        await db.AgencyTrips.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tripId && t.Members.Any(m => m.UserId == UserId && m.Status == "Active"));

    private async Task CampaignsForViewAsync() => ViewData["Campaigns"] = await db.TripMembers.AsNoTracking().Where(m => m.UserId == UserId && m.Status == "Active")
        .Select(m => m.Trip!).ToListAsync();
}
