using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Api.Services;

public static class Stats
{
    public static async Task<Dictionary<int, TripStats>> ForTripsAsync(ApplicationDbContext db, IReadOnlyCollection<int> tripIds)
    {
        var members = await db.TripMembers.AsNoTracking().Where(m => tripIds.Contains(m.TripId) && m.Status == "Active")
            .GroupBy(m => m.TripId).Select(g => new { g.Key, All = g.Count(), Assigned = g.Count(m => m.BusId != null) }).ToListAsync();
        var buses = await db.Buses.AsNoTracking().Where(b => tripIds.Contains(b.TripId)).GroupBy(b => b.TripId).Select(g => new { g.Key, Count = g.Count(), Seats = g.Sum(b => b.Capacity) }).ToListAsync();
        var requests = await db.BookingRequests.AsNoTracking().Where(r => tripIds.Contains(r.TripId)).GroupBy(r => r.TripId)
            .Select(g => new { g.Key, All = g.Count(), New = g.Count(r => r.Status == BookingStatuses.New), Confirmed = g.Count(r => r.Status == BookingStatuses.Confirmed) }).ToListAsync();
        var events = await db.AgencyTripEvents.AsNoTracking().Where(e => tripIds.Contains(e.TripId)).GroupBy(e => new { e.TripId, e.EventType }).Select(g => new { g.Key.TripId, g.Key.EventType, Count = g.Count() }).ToListAsync();
        return tripIds.ToDictionary(id => id, id =>
        {
            var m = members.FirstOrDefault(x => x.Key == id);
            var b = buses.FirstOrDefault(x => x.Key == id);
            int E(string t) => events.FirstOrDefault(x => x.TripId == id && x.EventType == t)?.Count ?? 0;
            return new TripStats(m?.All ?? 0, b?.Count ?? 0, b?.Seats ?? 0, m?.Assigned ?? 0, (m?.All ?? 0) - (m?.Assigned ?? 0), E("link_opened"), E("plan_created"), E("join_clicked"), E("joined"),
                requests.FirstOrDefault(x => x.Key == id)?.All ?? 0, requests.FirstOrDefault(x => x.Key == id)?.New ?? 0, requests.FirstOrDefault(x => x.Key == id)?.Confirmed ?? 0);
        });
    }

    public static void Count(ApplicationDbContext db, int tripId, string type) => db.AgencyTripEvents.Add(new AgencyTripEvent { TripId = tripId, EventType = type, EventDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)) });
}
