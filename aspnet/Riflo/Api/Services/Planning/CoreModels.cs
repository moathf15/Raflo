namespace Riflo.Core;

/// <summary>A point on the map.</summary>
public readonly record struct LatLng(double Lat, double Lng);

public static class Categories
{
    public const string Religious = "religious", History = "history", Nature = "nature", Market = "market", Food = "food", Museum = "museum";
    public static readonly string[] All = { Religious, History, Nature, Market, Food, Museum };
}

/// <summary>Open only after a prayer, for about so many minutes (e.g. Al-Baqi: after Fajr ~3 h, after Asr ~1 h).</summary>
public sealed record PrayerWindow(PrayerName After, int Minutes);

/// <summary>
/// Opening hours in minutes from midnight (close 1440 = midnight). <see cref="Days"/> (Sunday first) overrides the
/// usual window when the hours differ by weekday; <see cref="PrayerWindows"/> overrides both for places open after prayers.
/// </summary>
public sealed class OpeningHours
{
    public int Open { get; init; }
    public int Close { get; init; }
    public int[] ClosedOn { get; init; } = Array.Empty<int>();
    public (int Open, int Close)?[]? Days { get; init; }
    public PrayerWindow[]? PrayerWindows { get; init; }

    /// <summary>The window on a weekday (0 = Sunday), or null when closed that day.</summary>
    public (int Open, int Close)? On(int weekday)
    {
        if (Days is { Length: 7 }) return Days[weekday];
        return ClosedOn.Contains(weekday) ? null : (Open, Close);
    }

    /// <summary>The day's opening periods: from that day's prayer times for places open after prayers.</summary>
    public IReadOnlyList<(int Open, int Close)> Windows(int weekday, IReadOnlyList<PrayerTime> prayers)
    {
        if (PrayerWindows is { Length: > 0 })
        {
            var ws = new List<(int, int)>();
            foreach (var pw in PrayerWindows)
            {
                var p = prayers.FirstOrDefault(x => x.Prayer == pw.After);
                if (p is null) { ws.Clear(); break; }
                ws.Add((p.At, Math.Min(1440, p.At + pw.Minutes)));
            }
            if (ws.Count == PrayerWindows.Length) return ws.OrderBy(w => w.Item1).ToList();
        }
        var d = On(weekday);
        return d is null ? Array.Empty<(int, int)>() : new[] { d.Value };
    }
}

public sealed record PlaceText(string? Name = null, string? Summary = null, string? Etiquette = null, string? OpeningHours = null);

public sealed class Place
{
    public required string Id { get; init; }
    public string CityId { get; init; } = "madinah";
    public required string Name { get; init; }
    public string Summary { get; init; } = "";
    public required string Category { get; init; }
    public LatLng Location { get; init; }
    public int VisitMinutes { get; init; }
    public decimal? CostPerPerson { get; init; }
    public string? OpeningHoursText { get; init; }
    public OpeningHours? Hours { get; init; }
    public string? Source { get; init; }
    public DateOnly? VerifiedAt { get; init; }
    /// <summary>morning | afternoon | evening | any</summary>
    public string BestTime { get; init; } = "any";
    public string? Etiquette { get; init; }
    /// <summary>draft | review | published | hidden</summary>
    public string Status { get; init; } = "published";
    public bool Sacred { get; init; }
    public string? GooglePlaceId { get; init; }
    public Dictionary<string, PlaceText> Translations { get; init; } = new();

    /// <summary>The place's text in a language, falling back to Arabic field by field.</summary>
    public (string Name, string Summary, string? Etiquette, string? Hours) Text(string lang)
    {
        if (lang != "ar" && Translations.TryGetValue(lang, out var t))
            return (t.Name ?? Name, t.Summary ?? Summary, t.Etiquette ?? Etiquette, t.OpeningHours ?? OpeningHoursText);
        return (Name, Summary, Etiquette, OpeningHoursText);
    }
}

public enum PrayerName { Fajr, Dhuhr, Asr, Maghrib, Isha }

public sealed record PrayerTime(PrayerName Prayer, int At);

public sealed record RawdahAppointment(DateOnly Date, int Start, int End);

public sealed record CustomPlace(string Name, LatLng Location);

/// <summary>A fixed event of an agency's programme: the group leaves from the hotel at Start and is back at End.</summary>
public sealed record LockedEvent(DateOnly Date, int Start, int End, string Type, string Note, IReadOnlyList<string> PlaceIds, IReadOnlyList<CustomPlace> CustomPlaces)
{
    public static readonly string[] Types = { "bus", "group_visit", "travel", "other" };
}

public sealed record AgencyLink(int TripId, string Name, string? GuideWhatsApp, IReadOnlyList<LockedEvent> Locked);

public sealed class TripPreferences
{
    public string CityId { get; init; } = "madinah";
    public DateOnly StartDate { get; init; }
    public DateOnly EndDate { get; init; }
    public int Travellers { get; init; } = 1;
    public IReadOnlyList<string> Interests { get; init; } = new[] { Categories.Religious, Categories.History };
    public bool AroundPrayerTimes { get; init; } = true;
    public bool RelaxedPace { get; init; }
    public int? FirstDayStart { get; init; }
    public int? LastDayEnd { get; init; }
    public LatLng? Start { get; init; }
    public string? StartLabel { get; init; }
    /// <summary>walk | taxi | auto</summary>
    public string Transport { get; init; } = "auto";
    public bool StartAfterFajr { get; init; }
    public int? RestAfterDhuhr { get; init; }
    public RawdahAppointment? Rawdah { get; init; }
    public AgencyLink? Agency { get; init; }
}

public sealed record Stop(string PlaceId, int Start, int? TravelFromPrevious, double? DistanceKm, string? Mode, string? Warning);

/// <summary>prayer | rest | rawdah | locked</summary>
public sealed record Break(string Kind, int At, int Until, int AfterStop, bool AtPlace, PrayerName? Prayer = null, string? Phase = null, LockedEvent? Event = null, int Travel = 0);

public sealed class TripDay
{
    public DateOnly Date { get; init; }
    public List<Stop> Stops { get; init; } = new();
    public List<Break> Breaks { get; init; } = new();
}

public sealed record DayProblem(DateOnly Date, string Problem, string? PlaceId = null);

/// <summary>not_added | no_time_left | closed_on_trip_days | after_prayers | longer_than_day | unavailable</summary>
public sealed record UnscheduledPlace(string PlaceId, string Reason, DateOnly? CanFitOn = null);

public sealed class Plan
{
    public required TripPreferences Preferences { get; init; }
    public List<TripDay> Days { get; init; } = new();
    public List<UnscheduledPlace> Unscheduled { get; init; } = new();
}
