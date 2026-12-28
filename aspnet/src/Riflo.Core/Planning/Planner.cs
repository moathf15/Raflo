namespace Riflo.Core.Planning;

/// <summary>One block of a laid-out day. Prayers that pause a visit (InVisit) sit inside it; everything else is sequential.</summary>
public sealed record Segment(string Kind, int From, int To, int? Stop = null, bool InVisit = false);

public sealed record DayWindow(int Start, int End);

public sealed class DayLayout
{
    public required TripDay Day { get; init; }
    public required List<Segment> Timeline { get; init; }
    public required DayWindow Window { get; init; }
    public int End { get; init; }
    public required List<DayProblem> Problems { get; init; }
    public bool Fits => Problems.Count == 0;
}

/// <summary>
/// The planner, ported from the earlier TypeScript app with every rule agreed in the reviews:
/// prayers (Umm al-Qura), the hotel as the starting point, walking or taxi legs, the rest after Dhuhr, the Rawdah
/// appointment, opening hours per weekday and after prayers (Al-Baqi), best-time windows, unconfirmed hours only in
/// daytime, the agency's locked programme (an hour's rest after each event, nothing over it, its places and anything
/// within 500 m never suggested), and days balanced by time.
/// </summary>
public static class Planner
{
    public const int DayStart = 9 * 60, DayEnd = 21 * 60, MaxDays = 7, DefaultBreak = 20;
    public const double NearProgrammeKm = 2, ProgrammeAreaKm = 0.5;
    public const int AfterLockedRest = 60, LongEventMinutes = 180, LongEventDayMax = 2;
    public static readonly LatLng ProphetsMosque = new(24.4672, 39.6112);

    /// <summary>When a visit may start by its best time: from, and latest start.</summary>
    public static (int From, int Latest)? BestTime(string bestTime) => bestTime switch
    {
        "morning" => (0, 11 * 60),
        "afternoon" => (14 * 60, 17 * 60),
        "evening" => (16 * 60 + 30, 20 * 60 + 30),
        _ => null
    };

    public static int Weekday(DateOnly d) => (int)d.DayOfWeek;

    public static List<DateOnly> TripDates(DateOnly start, DateOnly end)
    {
        var out_ = new List<DateOnly>();
        for (var d = start; d <= end && out_.Count < MaxDays; d = d.AddDays(1)) out_.Add(d);
        if (out_.Count == 0) out_.Add(start);
        return out_;
    }

    public static DayWindow WindowOf(DateOnly date, TripPreferences p, IReadOnlyList<PrayerTime> prayers, int breakMinutes = DefaultBreak)
    {
        var fajr = p.StartAfterFajr ? prayers.FirstOrDefault(x => x.Prayer == PrayerName.Fajr) : null;
        int start = fajr is not null ? fajr.At + breakMinutes : DayStart, end = DayEnd;
        if (date == p.StartDate && p.FirstDayStart is int f) start = Math.Max(start, f);
        if (date == p.EndDate && p.LastDayEnd is int l) end = Math.Min(end, l);
        return new DayWindow(start, Math.Max(start, end));
    }

    /// <summary>The programme's own places: never suggested to the pilgrim.</summary>
    public static HashSet<string> ProgrammePlaceIds(TripPreferences p) => (p.Agency?.Locked ?? Array.Empty<LockedEvent>()).SelectMany(e => e.PlaceIds).ToHashSet();

    /// <summary>The programme's places and every place within 500 m of one of them (or of the agency's own pinned places).</summary>
    public static HashSet<string> ProgrammeExcluded(TripPreferences p, IEnumerable<Place> places)
    {
        var all = places.ToList();
        var outSet = ProgrammePlaceIds(p);
        var byId = all.ToDictionary(x => x.Id);
        var spots = (p.Agency?.Locked ?? Array.Empty<LockedEvent>())
            .SelectMany(e => e.PlaceIds.Where(byId.ContainsKey).Select(id => byId[id].Location).Concat(e.CustomPlaces.Select(c => c.Location))).ToList();
        if (spots.Count > 0) foreach (var pl in all) if (spots.Any(s => Geo.DistanceKm(s, pl.Location) <= ProgrammeAreaKm)) outSet.Add(pl.Id);
        return outSet;
    }

    /// <summary>Programme events that overlap the Rawdah appointment (reported to the pilgrim, never resolved).</summary>
    public static List<LockedEvent> RawdahClashes(TripPreferences p)
    {
        var r = p.Rawdah;
        if (r is null) return new();
        return (p.Agency?.Locked ?? Array.Empty<LockedEvent>()).Where(e => e.Date == r.Date && e.Start < r.End && r.Start < e.End).ToList();
    }

    private sealed class Cluster { public int From, To; public List<LockedEvent> Events = new(); public bool Rawdah; }
    private sealed class Pending { public required PrayerTime P; }

    public static DayLayout LayoutDay(DateOnly date, IReadOnlyList<string> placeIds, IReadOnlyDictionary<string, Place> byId, TripPreferences prefs, IReadOnlyList<PrayerTime> prayers, int breakMinutes = DefaultBreak, bool strictBestTime = false)
    {
        string mode = prefs.Transport;
        LatLng? home = prefs.Start;
        var appt = prefs.Rawdah is { } r && r.Date == date ? r : null;
        var mosque = byId.TryGetValue("prophets-mosque", out var pm) ? pm.Location : ProphetsMosque;
        var window = WindowOf(date, prefs, prayers, breakMinutes);
        int wStart = window.Start, wEnd = window.End;

        var lockedToday = (prefs.Agency?.Locked ?? Array.Empty<LockedEvent>()).Where(e => e.Date == date).OrderBy(e => e.Start).ToList();
        bool clash = appt is not null && lockedToday.Any(e => e.Start < appt.End && appt.Start < e.End);
        var items = lockedToday.Select(e => (From: e.Start, To: e.End, E: e)).ToList();
        if (clash) items.Add((appt!.Start, appt.End, null!));
        var clusters = new List<Cluster>();
        foreach (var it in items.OrderBy(x => x.From))
        {
            var last = clusters.LastOrDefault();
            if (last is not null && it.From < last.To)
            {
                last.To = Math.Max(last.To, it.To);
                if (it.E is not null) last.Events.Add(it.E); else last.Rawdah = true;
            }
            else clusters.Add(new Cluster { From = it.From, To = it.To, Events = it.E is not null ? new() { it.E } : new(), Rawdah = it.E is null });
        }
        var blocks = clusters.Select(c => (c.From, c.To)).ToList();
        if (clusters.Count > 0) { wStart = Math.Min(wStart, clusters[0].From); wEnd = Math.Max(wEnd, clusters[^1].To); }
        if (appt is not null)
        {
            int reach = home is { } h ? Geo.Leg(Geo.DistanceKm(h, mosque), mode).Minutes : 0;
            wStart = Math.Min(wStart, Math.Max(0, appt.Start - reach));
            wEnd = Math.Max(wEnd, appt.End);
        }
        window = new DayWindow(wStart, wEnd);
        int weekday = Weekday(date);
        var day = new TripDay { Date = date };
        var timeline = new List<Segment>();
        var problems = new List<DayProblem>();
        var pending = prefs.AroundPrayerTimes ? prayers.Where(p => p.At >= window.Start).OrderBy(p => p.At).ToList() : new List<PrayerTime>();
        var dhuhr = prayers.FirstOrDefault(p => p.Prayer == PrayerName.Dhuhr);
        bool restPending = prefs.RestAfterDhuhr is > 0 && dhuhr is not null;
        bool apptPending = appt is not null && !clash;
        int cursor = window.Start;
        LatLng? here = home;
        bool recovery = false;

        Leg? LegTo(LatLng to) => here is { } h ? Geo.Leg(Geo.DistanceKm(h, to), mode) : null;
        int Pray(PrayerTime p, int from, int afterStop, string phase, bool atPlace = false)
        {
            day.Breaks.Add(new Break("prayer", from, from + breakMinutes, afterStop, atPlace, p.Prayer, phase));
            timeline.Add(new Segment("prayer", from, from + breakMinutes));
            return from + breakMinutes;
        }
        PrayerTime Shift() { var p = pending[0]; pending.RemoveAt(0); return p; }
        Leg? PrayBeforeLeaving(LatLng to, int afterStop)
        {
            var l = LegTo(to);
            while (pending.Count > 0 && pending[0].At < cursor + (l?.Minutes ?? 0)) { var p = Shift(); cursor = Pray(p, Math.Max(p.At, cursor), afterStop, "before_travel"); }
            return l;
        }
        int Depart(Leg? l, int? stop = null)
        {
            int travel = l?.Minutes ?? 0;
            if (travel > 0) timeline.Add(new Segment("travel", cursor, cursor + travel, stop));
            return cursor + travel;
        }
        void HoldPrayersUntil(int until, int afterStop, bool atPlace)
        {
            while (pending.Count > 0 && pending[0].At < until) { var p = Shift(); day.Breaks.Add(new Break("prayer", p.At, p.At + breakMinutes, afterStop, atPlace, p.Prayer, "waiting")); }
        }
        bool RestLeavesTime()
        {
            if (clusters.Count > 0 && cursor < clusters[0].From)
            {
                int toHome = home is { } hh ? LegTo(hh)?.Minutes ?? 0 : 0;
                if (cursor + toHome + prefs.RestAfterDhuhr!.Value > clusters[0].From) return false;
            }
            if (!apptPending) return true;
            int th = home is { } h2 ? LegTo(h2)?.Minutes ?? 0 : 0;
            int homeToMosque = home is { } h3 ? Geo.Leg(Geo.DistanceKm(h3, mosque), mode).Minutes : 0;
            return cursor + th + prefs.RestAfterDhuhr!.Value + homeToMosque <= appt!.Start;
        }
        bool RestReady() => restPending && cursor >= dhuhr!.At && !pending.Any(p => p.Prayer == PrayerName.Dhuhr) && RestLeavesTime();
        void DoRest(int afterStop)
        {
            restPending = false;
            recovery = false;
            int arrive = cursor;
            int travel = 0;
            if (home is { } h)
            {
                var l = PrayBeforeLeaving(h, afterStop);
                arrive = Depart(l);
                travel = l?.Minutes ?? 0;
            }
            int until = arrive + prefs.RestAfterDhuhr!.Value;
            HoldPrayersUntil(until, afterStop, false);
            day.Breaks.Add(new Break("rest", arrive, until, afterStop, false, Travel: travel));
            timeline.Add(new Segment("rest", arrive, until));
            cursor = until;
            if (home is not null) here = home;
        }
        void DoRawdah(int afterStop)
        {
            apptPending = false;
            var l = LegTo(mosque);
            int travel = l?.Minutes ?? 0;
            while (pending.Count > 0 && Math.Max(pending[0].At, cursor) + breakMinutes + travel <= appt!.Start) { var p = Shift(); cursor = Pray(p, Math.Max(p.At, cursor), afterStop, "before_travel"); }
            cursor = Math.Max(cursor, appt!.Start - travel);
            int arrive = Depart(l);
            if (arrive > appt.Start) problems.Add(new DayProblem(date, "misses_rawdah"));
            while (pending.Count > 0 && pending[0].At < appt.Start)
            {
                var p = Shift();
                int at = Math.Max(p.At, arrive);
                day.Breaks.Add(new Break("prayer", at, at + breakMinutes, afterStop, true, p.Prayer, "waiting"));
            }
            int from = Math.Max(arrive, appt.Start), until = Math.Max(from, appt.End);
            HoldPrayersUntil(until, afterStop, true);
            day.Breaks.Add(new Break("rawdah", from, until, afterStop, true, Travel: travel));
            timeline.Add(new Segment("rawdah", from, until));
            cursor = until;
            here = mosque;
        }
        void DoCluster(int afterStop)
        {
            var c = clusters[0]; clusters.RemoveAt(0);
            var l = home is { } h && here is { } hr && Geo.DistanceKm(hr, h) > 0.05 ? LegTo(h) : null;
            int travel = l?.Minutes ?? 0;
            while (pending.Count > 0 && Math.Max(pending[0].At, cursor) + breakMinutes + travel <= c.From) { var p = Shift(); cursor = Pray(p, Math.Max(p.At, cursor), afterStop, "before_travel"); }
            cursor = Math.Max(cursor, c.From - travel);
            int arrive = Depart(l);
            if (arrive > c.From) problems.Add(new DayProblem(date, "overlaps_locked"));
            HoldPrayersUntil(c.To, afterStop, false);
            foreach (var e in c.Events) day.Breaks.Add(new Break("locked", e.Start, e.End, afterStop, false, Event: e, Travel: travel));
            if (c.Rawdah) day.Breaks.Add(new Break("rawdah", appt!.Start, appt.End, afterStop, true));
            timeline.Add(new Segment("locked", c.From, c.To));
            cursor = Math.Max(cursor, c.To);
            if (home is not null) here = home;
            recovery = true;
        }
        // An hour at the hotel (or the pilgrim's own rest length) after each group event, before the next visit. The rest
        // after Dhuhr, when due in this time, is this same rest.
        void ApplyRecovery(int afterStop)
        {
            if (!recovery) return;
            recovery = false;
            int minutes = prefs.RestAfterDhuhr is > 0 ? prefs.RestAfterDhuhr.Value : AfterLockedRest;
            if (restPending && dhuhr is not null && dhuhr.At < cursor + minutes && RestLeavesTime()) restPending = false;
            int held = day.Breaks.Count;
            HoldPrayersUntil(cursor + minutes, afterStop, false);
            int end = Math.Max(cursor + minutes, day.Breaks.Skip(held).Select(b => b.Until).DefaultIfEmpty(0).Max());
            day.Breaks.Add(new Break("rest", cursor, end, afterStop, false));
            timeline.Add(new Segment("rest", cursor, end));
            cursor = end;
        }
        (int Open, int Close)? WindowFor(Place place, int arrive)
        {
            var ws = place.Hours!.Windows(weekday, prayers);
            var best = BestTime(place.BestTime);
            foreach (var w in ws) if (Math.Max(Math.Max(arrive, w.Open), best?.From ?? 0) + place.VisitMinutes <= w.Close) return w;
            foreach (var w in ws) if (w.Close > arrive) return w;
            return ws.Count > 0 ? ws[^1] : null;
        }
        int OpensAt(Place place, int arrive)
        {
            var best = BestTime(place.BestTime);
            if (place.Hours is null) return Math.Max(DayStart, best?.From ?? 0);
            var w = WindowFor(place, arrive);
            return Math.Max(w?.Open ?? 0, best?.From ?? 0);
        }
        bool LeavesTimeForRawdah(Place place)
        {
            int arrive = cursor + (LegTo(place.Location)?.Minutes ?? 0);
            int start = Math.Max(arrive, OpensAt(place, arrive));
            int prayersOnTheWay = pending.Count(p => p.At >= start && p.At < appt!.Start) * breakMinutes;
            return start + place.VisitMinutes + prayersOnTheWay + Geo.Leg(Geo.DistanceKm(place.Location, mosque), mode).Minutes <= appt!.Start;
        }
        bool FitsBefore(Place place, int by)
        {
            int arrive = cursor + (LegTo(place.Location)?.Minutes ?? 0);
            int start = Math.Max(arrive, OpensAt(place, arrive));
            int prayersOnTheWay = pending.Count(p => p.At < by) * breakMinutes;
            int back = home is { } h ? Geo.Leg(Geo.DistanceKm(place.Location, h), mode).Minutes : 0;
            return start + place.VisitMinutes + prayersOnTheWay + back <= by;
        }

        foreach (var id in placeIds)
        {
            if (!byId.TryGetValue(id, out var place)) continue;
            int i = day.Stops.Count;
            // The next visit cannot start before Dhuhr: pray Dhuhr where the traveller is and rest right after it
            // (not while a group event earlier than Dhuhr is still to come).
            if (restPending && dhuhr is not null && cursor < dhuhr.At + breakMinutes && !(clusters.Count > 0 && clusters[0].From < dhuhr.At))
            {
                int arr = cursor + (LegTo(place.Location)?.Minutes ?? 0);
                if (Math.Max(arr, OpensAt(place, arr)) >= dhuhr.At)
                {
                    while (pending.Count > 0 && pending[0].At <= dhuhr.At) { var p = Shift(); cursor = Pray(p, Math.Max(p.At, cursor), i - 1, "before_travel"); }
                    cursor = Math.Max(cursor, dhuhr.At);
                }
            }
            if (RestReady()) DoRest(i - 1);
            while (true)
            {
                var next = clusters.FirstOrDefault();
                if (apptPending && (next is null || appt!.Start <= next.From))
                {
                    if (LeavesTimeForRawdah(place)) break;
                    DoRawdah(i - 1);
                }
                else if (next is not null && !FitsBefore(place, next.From)) DoCluster(i - 1);
                else break;
                if (RestReady()) DoRest(i - 1);
            }
            if (RestReady()) DoRest(i - 1);
            ApplyRecovery(i - 1);
            var leg = PrayBeforeLeaving(place.Location, i - 1);
            if (RestReady()) { DoRest(i - 1); leg = PrayBeforeLeaving(place.Location, i - 1); }
            int arrive = Depart(leg, i);

            var hours = place.Hours;
            var today = hours is not null ? WindowFor(place, arrive) : null;
            bool closedToday = hours is not null && today is null;
            var best = BestTime(place.BestTime);
            int start = Math.Max(arrive, OpensAt(place, arrive));
            while (pending.Count > 0 && pending[0].At <= start) { var p = Shift(); start = Math.Max(start, Pray(p, Math.Max(p.At, arrive), i - 1, "waiting")); }
            int end = start + place.VisitMinutes;
            while (pending.Count > 0 && pending[0].At < end)
            {
                var p = Shift();
                bool atPlace = place.Category == Categories.Religious;
                day.Breaks.Add(new Break("prayer", p.At, p.At + breakMinutes, i, atPlace, p.Prayer, "in_visit"));
                timeline.Add(new Segment("prayer", p.At, p.At + breakMinutes, InVisit: true));
                end += breakMinutes;
            }
            string? warning = closedToday ? "closed_that_day"
                : today is { } t && (start < t.Open || end > t.Close) ? "outside_hours"
                : hours is null && end > DayEnd ? "outside_daytime"
                : best is { } b && start > b.Latest ? "off_best_time"
                : hours is null ? "hours_unknown" : null;
            if (warning is "closed_that_day" or "outside_hours" or "outside_daytime" || (warning == "off_best_time" && strictBestTime)) problems.Add(new DayProblem(date, warning, id));
            day.Stops.Add(new Stop(id, start, leg?.Minutes, leg is null ? null : Math.Round(leg.RouteKm, 1), leg?.Mode, warning));
            timeline.Add(new Segment("visit", start, end, i));
            cursor = end;
            here = place.Location;
        }

        while (apptPending || clusters.Count > 0)
        {
            if (apptPending && (clusters.Count == 0 || appt!.Start <= clusters[0].From))
            {
                // Free time before an evening appointment: Dhuhr where the traveller is, then the rest when it fits.
                if (restPending && dhuhr is not null && dhuhr.At < appt!.Start)
                {
                    var keep = pending.ToList(); int before = cursor; int breaksBefore = day.Breaks.Count, tlBefore = timeline.Count;
                    while (pending.Count > 0 && pending[0].At <= dhuhr.At) { var p = Shift(); cursor = Pray(p, Math.Max(p.At, cursor), day.Stops.Count - 1, "before_travel"); }
                    cursor = Math.Max(cursor, dhuhr.At);
                    if (RestReady()) DoRest(day.Stops.Count - 1);
                    else
                    {
                        day.Breaks.RemoveRange(breaksBefore, day.Breaks.Count - breaksBefore);
                        timeline.RemoveRange(tlBefore, timeline.Count - tlBefore);
                        pending.Clear(); pending.AddRange(keep); cursor = before;
                    }
                }
                DoRawdah(day.Stops.Count - 1);
            }
            else DoCluster(day.Stops.Count - 1);
        }

        int dayEnd = cursor;
        if (dayEnd > window.End) problems.Add(new DayProblem(date, "past_day_end", day.Stops.LastOrDefault()?.PlaceId));
        if (day.Stops.Count > 0 || appt is not null || lockedToday.Count > 0)
        {
            int free = cursor;
            foreach (var p in pending)
            {
                int from = Math.Max(p.At, free);
                if (from + breakMinutes > window.End) break;
                free = Pray(p, from, day.Stops.Count - 1, "end_of_day");
            }
        }
        timeline.Sort((a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.InVisit.CompareTo(b.InVisit));
        if (blocks.Any(bl => timeline.Any(s => (s.Kind == "visit" || s.Kind == "travel") && s.From < bl.To && bl.From < s.To)) && !problems.Any(p => p.Problem == "overlaps_locked"))
            problems.Add(new DayProblem(date, "overlaps_locked"));
        return new DayLayout { Day = day, Timeline = timeline, Window = window, End = dayEnd, Problems = problems };
    }

    /// <summary>Published places of the city in a balanced order: interests take turns, wish list first; never the programme's places.</summary>
    public static List<Place> RankPlaces(IEnumerable<Place> places, TripPreferences prefs, IReadOnlyCollection<string>? wishList = null)
    {
        var list = places.ToList();
        var wish = wishList ?? Array.Empty<string>();
        var excluded = ProgrammeExcluded(prefs, list);
        var pool = list.Where(p => p.Status == "published" && p.CityId == prefs.CityId && !excluded.Contains(p.Id)).ToList();
        int ByWish(Place a, Place b) { int w = wish.Contains(b.Id).CompareTo(wish.Contains(a.Id)); return w != 0 ? w : string.CompareOrdinal(a.Name, b.Name); }
        var queues = prefs.Interests.Select(c => { var q = pool.Where(p => p.Category == c).ToList(); q.Sort(ByWish); return new Queue<Place>(q); }).ToList();
        var outList = new List<Place>();
        while (queues.Any(q => q.Count > 0)) foreach (var q in queues) if (q.Count > 0) outList.Add(q.Dequeue());
        var rest = pool.Where(p => !outList.Contains(p)).ToList(); rest.Sort(ByWish);
        return outList.Concat(rest).ToList();
    }

    private static double RouteLength(IReadOnlyList<Place> r)
    {
        double s = 0;
        for (int i = 1; i < r.Count; i++) s += Geo.DistanceKm(r[i - 1].Location, r[i].Location);
        return s;
    }

    /// <summary>Nearest neighbour from the first place, then 2-opt improvement (first place fixed).</summary>
    public static List<Place> OrderAsRoute(IReadOnlyList<Place> group)
    {
        if (group.Count < 3) return group.ToList();
        var route = new List<Place> { group[0] };
        var left = group.Skip(1).ToList();
        while (left.Count > 0)
        {
            var last = route[^1];
            var next = left.OrderBy(p => Geo.DistanceKm(last.Location, p.Location)).First();
            route.Add(next); left.Remove(next);
        }
        bool improved = true;
        while (improved)
        {
            improved = false;
            for (int i = 1; i < route.Count - 1; i++)
                for (int k = i + 1; k < route.Count; k++)
                {
                    var next = route.Take(i).Concat(route.Skip(i).Take(k - i + 1).Reverse()).Concat(route.Skip(k + 1)).ToList();
                    if (RouteLength(next) + 1e-9 < RouteLength(route)) { route = next; improved = true; }
                }
        }
        return route;
    }

    private static int IdleMinutes(DayLayout l) => Math.Max(0, l.End - l.Window.Start - l.Timeline.Where(x => !x.InVisit).Sum(x => x.To - x.From));
    /// <summary>Distance travelled plus an hour of waiting counted like a kilometre.</summary>
    private static double RouteCost(IReadOnlyList<Place> r, DayLayout l) => RouteLength(r) + IdleMinutes(l) / 60.0;

    private sealed class DayPlan
    {
        public DateOnly Date; public List<Place> Chosen = new(); public required DayLayout Layout; public int Available; public int Cap;
    }

    public static Plan GeneratePlan(TripPreferences prefs, IReadOnlyList<Place> places, Func<DateOnly, IReadOnlyList<PrayerTime>> prayersFor, IReadOnlyCollection<string>? wishList = null, int breakMinutes = DefaultBreak)
    {
        var dates = TripDates(prefs.StartDate, prefs.EndDate);
        int perDay = prefs.RelaxedPace ? 3 : 4;
        var byId = places.ToDictionary(p => p.Id);
        var ranked = RankPlaces(places, prefs, wishList);
        var wish = wishList ?? Array.Empty<string>();
        var asked = ranked.Where(p => prefs.Interests.Contains(p.Category) || wish.Contains(p.Id)).ToList();
        var candidates = asked.Count > 0 ? asked : ranked;

        var spots = new Dictionary<DateOnly, List<LatLng>>();
        foreach (var e in prefs.Agency?.Locked ?? Array.Empty<LockedEvent>())
            foreach (var at in e.PlaceIds.Where(byId.ContainsKey).Select(id => byId[id].Location).Concat(e.CustomPlaces.Select(c => c.Location)))
            { if (!spots.TryGetValue(e.Date, out var l)) spots[e.Date] = l = new(); l.Add(at); }
        bool NearProgramme(DateOnly d, Place p) => spots.TryGetValue(d, out var l) && l.Any(s => Geo.DistanceKm(s, p.Location) <= NearProgrammeKm);

        int LockedMinutes(DateOnly d) => (prefs.Agency?.Locked ?? Array.Empty<LockedEvent>()).Where(e => e.Date == d).Sum(e => e.End - e.Start);
        DayLayout Lay(DateOnly d, IEnumerable<Place> r) => LayoutDay(d, r.Select(p => p.Id).ToList(), byId, prefs, prayersFor(d), breakMinutes, strictBestTime: true);
        var days = dates.Select(d =>
        {
            var layout = Lay(d, Array.Empty<Place>());
            int locked = LockedMinutes(d);
            return new DayPlan { Date = d, Layout = layout, Available = layout.Window.End - layout.Window.Start - locked, Cap = locked >= LongEventMinutes ? Math.Min(perDay, LongEventDayMax) : perDay };
        }).ToList();

        int Busy(DayLayout l) => l.Timeline.Where(x => x.Kind is "visit" or "travel" or "prayer").Sum(x => x.To - x.From);
        bool Fixed(DateOnly d) => prefs.RestAfterDhuhr is > 0 || prefs.Rawdah?.Date == d || places.Any(p => p.BestTime != "any") || (prefs.Agency?.Locked.Any(e => e.Date == d) ?? false);
        double Load(DayPlan d) => d.Available <= 0 ? double.PositiveInfinity : (Fixed(d.Date) ? Busy(d.Layout) : d.Layout.End - d.Layout.Window.Start) / (double)d.Available;
        bool sparse = candidates.Count < days.Count;
        int longest = days.Where(x => x.Cap >= perDay).Select(x => x.Available).DefaultIfEmpty(0).Max();
        bool FullDay(DayPlan x) => x.Cap >= perDay && x.Available >= 0.8 * longest;
        bool BehindFreeDays(DayPlan d)
        {
            if (d.Cap >= perDay) return false;
            var free = days.Where(x => x.Cap >= perDay && x.Available > 0 && x.Chosen.Count < x.Cap).Select(x => x.Chosen.Count).ToList();
            return free.Count > 0 && d.Chosen.Count + 2 > free.Min();
        }
        bool AheadOfOthers(DayPlan d)
        {
            if (!FullDay(d)) return false;
            var free = days.Where(x => FullDay(x) && x.Chosen.Count < x.Cap).Select(x => x.Chosen.Count).ToList();
            return free.Count > 0 && d.Chosen.Count > free.Min();
        }
        List<Place> ByOpening(IEnumerable<Place> list, DateOnly d)
        {
            int First(Place p)
            {
                int best = BestTime(p.BestTime)?.From ?? 0;
                if (p.Hours is null) return Math.Max(DayStart, best);
                var ws = p.Hours.Windows(Weekday(d), prayersFor(d));
                return Math.Max(ws.Count > 0 ? ws[0].Open : 1440, best);
            }
            return list.OrderBy(First).ToList();
        }
        var leftOut = new List<Place>();
        for (int k = 0; k < candidates.Count; k++)
        {
            var place = candidates[k];
            int preferred = sparse ? k * days.Count / candidates.Count : -1;
            var order = days.Select((d, i) => (d, i, score: Load(d) + (d.Chosen.Count > 0 ? Geo.DistanceKm(Centroid(d.Chosen), place.Location) * 0.004 : 0)))
                .Where(x => x.d.Chosen.Count < x.d.Cap && x.d.Available > 0)
                .OrderBy(x => BehindFreeDays(x.d)).ThenBy(x => AheadOfOthers(x.d)).ThenBy(x => NearProgramme(x.d.Date, place)).ThenByDescending(x => x.i == preferred).ThenBy(x => x.score).ThenBy(x => x.i).ToList();
            bool placed = false;
            foreach (var (d, _, _) in order)
            {
                var tries = new List<List<Place>> { OrderAsRoute(d.Chosen.Append(place).ToList()), ByOpening(d.Chosen.Append(place), d.Date) };
                for (int at = 0; at < d.Chosen.Count; at++) tries.Add(d.Chosen.Take(at).Append(place).Concat(d.Chosen.Skip(at)).ToList());
                tries.Add(d.Chosen.Append(place).ToList());
                var fitting = tries.Select(r => (r, l: Lay(d.Date, r))).Where(t => t.l.Fits).OrderBy(t => RouteCost(t.r, t.l)).ThenBy(t => t.l.End).FirstOrDefault();
                if (fitting.r is not null) { d.Chosen = fitting.r; d.Layout = fitting.l; placed = true; break; }
            }
            if (!placed) leftOut.Add(place);
        }

        // Geography pass: swap two places between two days when that shortens travel, keeps the days balanced and both fit.
        (List<Place> r, DayLayout l)? BestFit(DateOnly d, List<Place> list) =>
            new[] { OrderAsRoute(list), ByOpening(list, d), list }.Select(r => (r, l: Lay(d, r))).Where(t => t.l.Fits).OrderBy(t => RouteCost(t.r, t.l)).Select(t => ((List<Place>, DayLayout)?)t).FirstOrDefault();
        double LoadOf(DayPlan d, DayLayout l) => (Fixed(d.Date) ? Busy(l) : l.End - d.Layout.Window.Start) / (double)Math.Max(1, d.Available);
        for (int round = 0, improved = 1; improved == 1 && round < 20; round++)
        {
            improved = 0;
            for (int a = 0; a < days.Count; a++)
                for (int b = a + 1; b < days.Count; b++)
                {
                    var A = days[a]; var B = days[b];
                    foreach (var x in A.Chosen.ToList())
                        foreach (var y in B.Chosen.ToList())
                        {
                            if (!A.Chosen.Contains(x) || !B.Chosen.Contains(y)) continue;
                            if (NearProgramme(B.Date, x) || NearProgramme(A.Date, y)) continue;
                            var nextA = BestFit(A.Date, A.Chosen.Select(p => p == x ? y : p).ToList());
                            var nextB = BestFit(B.Date, B.Chosen.Select(p => p == y ? x : p).ToList());
                            if (nextA is null || nextB is null) continue;
                            double gain = RouteCost(A.Chosen, A.Layout) + RouteCost(B.Chosen, B.Layout) - RouteCost(nextA.Value.r, nextA.Value.l) - RouteCost(nextB.Value.r, nextB.Value.l);
                            double before = Math.Abs(Load(A) - Load(B));
                            double after = Math.Abs(LoadOf(A, nextA.Value.l) - LoadOf(B, nextB.Value.l));
                            if (gain > 0.1 && after <= Math.Max(before, 0.15))
                            {
                                (A.Chosen, A.Layout) = nextA.Value; (B.Chosen, B.Layout) = nextB.Value; improved = 1;
                            }
                        }
                }
        }

        var plan = new Plan { Preferences = prefs };
        foreach (var d in days) plan.Days.Add(d.Layout.Day);
        plan.Unscheduled.AddRange(ExplainUnscheduled(leftOut, days.Select(d => d.Chosen.Select(p => p.Id).ToList()).ToList(), dates, byId, prefs, prayersFor, breakMinutes));
        return plan;
    }

    private static LatLng Centroid(List<Place> ps) => new(ps.Average(p => p.Location.Lat), ps.Average(p => p.Location.Lng));

    public static List<DayProblem> ValidateDays(IReadOnlyList<IReadOnlyList<string>> placeIdsByDay, IReadOnlyList<DateOnly> dates, IReadOnlyDictionary<string, Place> byId, TripPreferences prefs, Func<DateOnly, IReadOnlyList<PrayerTime>> prayersFor, int breakMinutes = DefaultBreak) =>
        dates.SelectMany((d, i) => LayoutDay(d, i < placeIdsByDay.Count ? placeIdsByDay[i] : Array.Empty<string>(), byId, prefs, prayersFor(d), breakMinutes).Problems).ToList();

    public static (List<string> PlaceIds, DayLayout Layout)? BestInsertion(Place place, IReadOnlyList<string> dayIds, DateOnly date, IReadOnlyDictionary<string, Place> byId, TripPreferences prefs, IReadOnlyList<PrayerTime> prayers, int breakMinutes = DefaultBreak)
    {
        if (dayIds.Contains(place.Id)) return null;
        var all = new Dictionary<string, Place>(byId) { [place.Id] = place };
        var current = dayIds.Where(all.ContainsKey).Select(id => all[id]).ToList();
        var tries = new List<List<Place>>();
        for (int at = 0; at < current.Count; at++) tries.Add(current.Take(at).Append(place).Concat(current.Skip(at)).ToList());
        tries.Add(current.Append(place).ToList());
        tries.Add(current.Count > 0 ? OrderAsRoute(current.Append(place).ToList()) : new List<Place> { place });
        var best = tries.Select(r => (r, l: LayoutDay(date, r.Select(p => p.Id).ToList(), all, prefs, prayers, breakMinutes))).Where(t => t.l.Fits).OrderBy(t => RouteLength(t.r)).ThenBy(t => t.l.End).FirstOrDefault();
        return best.r is null ? null : (best.r.Select(p => p.Id).ToList(), best.l);
    }

    public static (int DayIndex, List<string> PlaceIds)? SuggestDay(Place place, IReadOnlyList<IReadOnlyList<string>> placeIdsByDay, IReadOnlyList<DateOnly> dates, IReadOnlyDictionary<string, Place> byId, TripPreferences prefs, Func<DateOnly, IReadOnlyList<PrayerTime>> prayersFor, int breakMinutes = DefaultBreak, int skip = -1)
    {
        var options = dates.Select((d, i) => (i, fit: i == skip ? null : BestInsertion(place, i < placeIdsByDay.Count ? placeIdsByDay[i] : Array.Empty<string>(), d, byId, prefs, prayersFor(d), breakMinutes)))
            .Where(o => o.fit is not null)
            .Select(o => (o.i, o.fit!.Value.PlaceIds, load: (o.fit.Value.Layout.End - o.fit.Value.Layout.Window.Start) / (double)Math.Max(1, o.fit.Value.Layout.Window.End - o.fit.Value.Layout.Window.Start)))
            .OrderBy(o => o.load).ThenBy(o => o.i).ToList();
        return options.Count > 0 ? (options[0].i, options[0].PlaceIds) : null;
    }

    public static string UnscheduledReason(Place place, IReadOnlyList<DateOnly> dates, TripPreferences prefs, Func<DateOnly, IReadOnlyList<PrayerTime>> prayersFor, int breakMinutes = DefaultBreak)
    {
        bool FitsSomeDay(Place p) => dates.Any(d => LayoutDay(d, new[] { p.Id }, new Dictionary<string, Place> { [p.Id] = p }, prefs, prayersFor(d), breakMinutes).Fits);
        if (FitsSomeDay(place)) return "no_time_left";
        if (place.Hours?.PrayerWindows is { Length: > 0 }) return "after_prayers";
        var noHours = new Place { Id = place.Id, Name = place.Name, Category = place.Category, Location = place.Location, VisitMinutes = place.VisitMinutes, BestTime = place.BestTime, Hours = null };
        return FitsSomeDay(noHours) ? "closed_on_trip_days" : "longer_than_day";
    }

    public static List<UnscheduledPlace> ExplainUnscheduled(IEnumerable<Place> wanted, IReadOnlyList<IReadOnlyList<string>> placeIdsByDay, IReadOnlyList<DateOnly> dates, IReadOnlyDictionary<string, Place> byId, TripPreferences prefs, Func<DateOnly, IReadOnlyList<PrayerTime>> prayersFor, int breakMinutes = DefaultBreak)
    {
        var scheduled = placeIdsByDay.SelectMany(x => x).ToHashSet();
        var seen = new HashSet<string>();
        var outList = new List<UnscheduledPlace>();
        foreach (var p in wanted)
        {
            if (scheduled.Contains(p.Id) || !seen.Add(p.Id)) continue;
            var s = SuggestDay(p, placeIdsByDay, dates, byId, prefs, prayersFor, breakMinutes);
            outList.Add(s is { } x ? new UnscheduledPlace(p.Id, "not_added", dates[x.DayIndex]) : new UnscheduledPlace(p.Id, UnscheduledReason(p, dates, prefs, prayersFor, breakMinutes)));
        }
        return outList;
    }
}
