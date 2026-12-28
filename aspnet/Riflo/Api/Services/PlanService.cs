using Microsoft.EntityFrameworkCore;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

public sealed record DayView(DateOnly Date, DayLayout Layout, IReadOnlyList<PrayerTime> Prayers);

/// <summary>Turns saved plans and campaigns into the planner's input, and plans into laid-out days.</summary>
public class PlanService(ApplicationDbContext db, CatalogueService catalogue)
{
    public static readonly LatLng Madinah = Planner.ProphetsMosque;
    public const double UtcOffset = 3;

    public static IReadOnlyList<PrayerTime> Prayers(DateOnly d) => PrayerTimes.For(Madinah, UtcOffset, d);

    public async Task<AgencyLink?> AgencyLinkAsync(int agencyTripId)
    {
        var t = await db.AgencyTrips.AsNoTracking().Include(x => x.Agency).Include(x => x.Events).ThenInclude(e => e.Places).Include(x => x.Events).ThenInclude(e => e.CustomPlaces)
            .FirstOrDefaultAsync(x => x.Id == agencyTripId);
        return t is null ? null : ToAgencyLink(t);
    }

    public static AgencyLink ToAgencyLink(AgencyTrip t) => new(t.Id, t.Agency?.NameAr ?? "", t.Agency?.GuideWhatsApp,
        t.Events.OrderBy(e => e.EventDate).ThenBy(e => e.StartMinute).Select(ToLocked).ToList());

    public static LockedEvent ToLocked(LockedEventRow e) => new(e.EventDate, e.StartMinute, e.EndMinute, e.EventType, e.Note,
        e.Places.Select(p => p.PlaceId).ToList(), e.CustomPlaces.Select(c => new CustomPlace(c.Name, new LatLng(c.Lat, c.Lng))).ToList());

    public static TripPreferences ToPreferences(PilgrimPlan p, AgencyLink? agency) => new()
    {
        CityId = p.CityId, StartDate = p.StartDate, EndDate = p.EndDate, Travellers = p.Travellers,
        Interests = p.Interests.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(Categories.All.Contains).ToList(),
        RelaxedPace = p.RelaxedPace, Transport = p.Transport, StartAfterFajr = p.StartAfterFajr, RestAfterDhuhr = p.RestAfterDhuhr,
        FirstDayStart = p.FirstDayStart, LastDayEnd = p.LastDayEnd,
        Start = p.StartLat is double la && p.StartLng is double ln ? new LatLng(la, ln) : Madinah, StartLabel = p.StartLabel,
        Rawdah = p.RawdahDate is DateOnly rd && p.RawdahStart is int rs && p.RawdahEnd is int re ? new RawdahAppointment(rd, rs, re) : null,
        Agency = agency
    };

    /// <summary>Generates the plan and stores its stops in place of the old ones.</summary>
    public async Task<Plan> GenerateAsync(PilgrimPlan plan)
    {
        var agency = plan.AgencyTripId is int id ? await AgencyLinkAsync(id) : null;
        var prefs = ToPreferences(plan, agency);
        var result = Planner.GeneratePlan(prefs, await catalogue.PublishedAsync(plan.CityId), Prayers);
        var old = await db.PlanStops.Where(s => s.PlanId == plan.Id).ToListAsync();
        db.PlanStops.RemoveRange(old);
        for (int d = 0; d < result.Days.Count; d++)
            for (int i = 0; i < result.Days[d].Stops.Count; i++)
                db.PlanStops.Add(new PlanStop { PlanId = plan.Id, DayIndex = d, Position = i, PlaceId = result.Days[d].Stops[i].PlaceId });
        plan.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return result;
    }

    /// <summary>The saved plan laid out day by day, with the campaign's programme as it is now.</summary>
    public async Task<(TripPreferences Prefs, List<DayView> Days, Dictionary<string, Place> ById, List<UnscheduledPlace> Unscheduled)> LayoutAsync(PilgrimPlan plan)
    {
        var agency = plan.AgencyTripId is int id ? await AgencyLinkAsync(id) : null;
        var prefs = ToPreferences(plan, agency);
        var all = await catalogue.AllAsync();
        var byId = all.ToDictionary(p => p.Id);
        var dates = Planner.TripDates(plan.StartDate, plan.EndDate);
        var days = new List<DayView>();
        var byDay = dates.Select((d, i) => (IReadOnlyList<string>)plan.Stops.Where(s => s.DayIndex == i).OrderBy(s => s.Position).Select(s => s.PlaceId).Where(byId.ContainsKey).ToList()).ToList();
        for (int i = 0; i < dates.Count; i++)
        {
            var prayers = Prayers(dates[i]);
            days.Add(new DayView(dates[i], Planner.LayoutDay(dates[i], byDay[i], byId, prefs, prayers), prayers));
        }
        var published = all.Where(p => p.Status == "published" && p.CityId == plan.CityId).ToList();
        var excluded = Planner.ProgrammeExcluded(prefs, published);
        var wanted = Planner.RankPlaces(published, prefs).Where(p => prefs.Interests.Contains(p.Category) && !excluded.Contains(p.Id));
        var unscheduled = Planner.ExplainUnscheduled(wanted, byDay, dates, byId, prefs, Prayers);
        return (prefs, days, byId, unscheduled);
    }
}
