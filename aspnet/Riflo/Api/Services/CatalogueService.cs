using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Riflo.Core;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

/// <summary>Places from the database as the planner's model, cached for a few minutes (cleared when an editor saves).</summary>
public class CatalogueService(ApplicationDbContext db, IMemoryCache cache)
{
    private const string Key = "catalogue";

    public async Task<IReadOnlyList<Place>> AllAsync()
    {
        if (cache.TryGetValue(Key, out IReadOnlyList<Place>? hit) && hit is not null) return hit;
        var rows = await db.Places.AsNoTracking().Include(p => p.Translations).ToListAsync();
        var list = rows.Select(ToPlace).ToList();
        cache.Set(Key, (IReadOnlyList<Place>)list, TimeSpan.FromMinutes(10));
        return list;
    }

    public async Task<IReadOnlyList<Place>> PublishedAsync(string cityId = "madinah") => (await AllAsync()).Where(p => p.Status == "published" && p.CityId == cityId).ToList();

    public void Invalidate() => cache.Remove(Key);

    public static Place ToPlace(PlaceRow r)
    {
        OpeningHours? hours = null;
        if (r.OpenMinute is int open && r.CloseMinute is int close)
        {
            hours = new OpeningHours
            {
                Open = open, Close = close,
                ClosedOn = string.IsNullOrEmpty(r.ClosedWeekdays) ? Array.Empty<int>() : r.ClosedWeekdays.Split(',').Select(int.Parse).ToArray(),
                Days = ParseDays(r.HoursByDay),
                PrayerWindows = ParsePrayerWindows(r.PrayerWindows)
            };
        }
        return new Place
        {
            Id = r.Id, CityId = r.CityId, Name = r.NameAr, Summary = r.SummaryAr, Category = r.Category, Location = new LatLng(r.Lat, r.Lng),
            VisitMinutes = r.VisitMinutes, CostPerPerson = r.CostPerPerson, OpeningHoursText = r.OpeningHoursText, Hours = hours, Source = r.Source,
            VerifiedAt = r.VerifiedAt, BestTime = r.BestTime, Etiquette = r.Etiquette, Status = r.Status, Sacred = r.Sacred, GooglePlaceId = r.GooglePlaceId,
            Translations = r.Translations.ToDictionary(t => t.Lang.Trim(), t => new PlaceText(t.Name, t.Summary, t.Etiquette, t.OpeningHours))
        };
    }

    public static (int Open, int Close)?[]? ParseDays(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split('|');
        if (parts.Length != 7) return null;
        return parts.Select(p =>
        {
            if (p == "-") return ((int, int)?)null;
            var a = p.Split('-');
            return (int.Parse(a[0]), int.Parse(a[1]));
        }).ToArray();
    }

    public static PrayerWindow[]? ParsePrayerWindows(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return s.Split(',').Select(x =>
        {
            var a = x.Split(':');
            return new PrayerWindow(Enum.Parse<PrayerName>(a[0], ignoreCase: true), int.Parse(a[1]));
        }).ToArray();
    }
}
