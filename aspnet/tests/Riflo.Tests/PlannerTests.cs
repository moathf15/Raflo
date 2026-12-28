using Riflo.Core;
using Riflo.Core.Planning;
using Xunit;

namespace Riflo.Tests;

public class PlannerTests
{
    private static readonly DateOnly D1 = new(2026, 12, 10), D2 = new(2026, 12, 11), D3 = new(2026, 12, 12);
    private static readonly LockedEvent Bus = new(D2, 480, 720, "bus", "", new[] { "quba", "uhud" }, Array.Empty<CustomPlace>());
    private static Dictionary<string, Place> ById => TestData.Catalogue.Places.ToDictionary(p => p.Id);

    private static TripPreferences Prefs(Func<TripPreferences, TripPreferences>? over = null, bool agency = true, IReadOnlyList<string>? interests = null, bool afterFajr = false, int? rest = 60) => new()
    {
        StartDate = D1, EndDate = D3, Travellers = 2, Interests = interests ?? new[] { Categories.Religious, Categories.History }, Start = Planner.ProphetsMosque, Transport = "auto",
        RestAfterDhuhr = rest, StartAfterFajr = afterFajr, Agency = agency ? new AgencyLink(1, "وكالة", "966500000000", new[] { Bus }) : null
    };

    public static IEnumerable<object[]> Scenarios() => new[]
    {
        new object[] { "religious+history", false, null! },
        new object[] { "every interest", false, Categories.All },
        new object[] { "after Fajr", true, null! }
    };

    [Theory, MemberData(nameof(Scenarios))]
    public void Review_scenario_bus_on_day_2(string label, bool afterFajr, string[]? interests)
    {
        var prefs = Prefs(afterFajr: afterFajr, interests: interests);
        var plan = Planner.GeneratePlan(prefs, TestData.Published, TestData.Prayers);
        var counts = plan.Days.Select(d => d.Stops.Count).ToList();
        // Day 2 has at most two visits after the bus, the free days have more.
        Assert.True(counts[1] <= 2 && counts[0] > counts[1] && counts[2] > counts[1], $"{label}: {string.Join("/", counts)}");
        // Quba and the martyrs' cemetery (programme) and Archers' Hill (100 m away) on no day, and not listed.
        var all = plan.Days.SelectMany(d => d.Stops).Select(s => s.PlaceId).ToList();
        var archers = TestData.Published.Single(p => p.Name.StartsWith("جبل الرماة")).Id;
        foreach (var id in new[] { "quba", "uhud", archers }) { Assert.DoesNotContain(id, all); Assert.DoesNotContain(plan.Unscheduled, u => u.PlaceId == id); }
        // Nothing of the pilgrim's own between 8 and 12 on day 2; an hour's rest after the bus before any visit.
        var day2 = plan.Days[1];
        Assert.Contains(day2.Breaks, b => b.Kind == "locked" && b.At == 480 && b.Until == 720);
        if (day2.Stops.Count > 0)
        {
            var rest = day2.Breaks.First(b => b.Kind == "rest" && b.At >= 720);
            Assert.True(rest.Until - rest.At >= 60);
            Assert.All(day2.Stops, s => Assert.True(s.Start >= rest.Until));
        }
        // Every day fits as laid out.
        var problems = Planner.ValidateDays(plan.Days.Select(d => (IReadOnlyList<string>)d.Stops.Select(s => s.PlaceId).ToList()).ToList(), plan.Days.Select(d => d.Date).ToList(), ById, prefs, TestData.Prayers);
        Assert.Empty(problems);
    }

    [Fact]
    public void Al_Baqi_after_Fajr_or_Asr_never_closed()
    {
        var baqi = TestData.Published.Single(p => p.Name.Contains("البقيع"));
        foreach (var afterFajr in new[] { false, true })
        {
            var plan = Planner.GeneratePlan(Prefs(afterFajr: afterFajr), TestData.Published, TestData.Prayers);
            foreach (var d in plan.Days)
                foreach (var s in d.Stops.Where(s => s.PlaceId == baqi.Id))
                {
                    var pr = TestData.Prayers(d.Date).ToDictionary(p => p.Prayer, p => p.At);
                    Assert.True((s.Start >= pr[PrayerName.Fajr] && s.Start + 30 <= pr[PrayerName.Fajr] + 180) || (s.Start >= pr[PrayerName.Asr] && s.Start + 30 <= pr[PrayerName.Asr] + 60), $"{s.Start}");
                }
            Assert.DoesNotContain(plan.Unscheduled, u => u.PlaceId == baqi.Id && u.Reason == "closed_on_trip_days");
        }
        var tight = new TripPreferences { StartDate = D1, EndDate = D1, FirstDayStart = 540, LastDayEnd = 720, Start = Planner.ProphetsMosque };
        Assert.Equal("after_prayers", Planner.UnscheduledReason(baqi, new[] { D1 }, tight, TestData.Prayers));
    }

    [Fact]
    public void Rawdah_overlapping_the_bus_is_kept_and_reported()
    {
        var prefs = new TripPreferences { StartDate = D1, EndDate = D3, Start = Planner.ProphetsMosque, Rawdah = new RawdahAppointment(D2, 600, 630), Agency = new AgencyLink(1, "n", null, new[] { Bus }) };
        Assert.Single(Planner.RawdahClashes(prefs));
        var plan = Planner.GeneratePlan(prefs, TestData.Published, TestData.Prayers);
        Assert.Contains(plan.Days[1].Breaks, b => b.Kind == "rawdah" && b.At == 600 && b.Until == 630);
        Assert.Contains(plan.Days[1].Breaks, b => b.Kind == "locked");
    }

    [Fact]
    public void Unconfirmed_hours_only_in_daytime_and_best_time_kept()
    {
        var prefs = new TripPreferences { StartDate = D1, EndDate = D3, Start = Planner.ProphetsMosque, StartAfterFajr = true, Interests = Categories.All };
        var plan = Planner.GeneratePlan(prefs, TestData.Published, TestData.Prayers);
        foreach (var d in plan.Days)
            foreach (var s in d.Stops)
            {
                var p = ById[s.PlaceId];
                if (p.Hours is null) Assert.True(s.Start >= Planner.DayStart);
                if (Planner.BestTime(p.BestTime) is { } b) Assert.True(s.Start >= b.From && s.Start <= b.Latest, $"{p.Id} {s.Start}");
            }
    }

    [Fact]
    public void Without_an_agency_nothing_is_excluded()
    {
        var plan = Planner.GeneratePlan(Prefs(agency: false, interests: Categories.All), TestData.Published, TestData.Prayers);
        // Quba and Archers' Hill are offered to an individual (not excluded), and nothing is locked.
        var ranked = Planner.RankPlaces(TestData.Published, Prefs(agency: false, interests: Categories.All)).Select(p => p.Id).ToList();
        Assert.Contains("quba", ranked);
        Assert.Contains(TestData.Published.Single(p => p.Name.StartsWith("جبل الرماة")).Id, ranked);
        Assert.DoesNotContain(plan.Days.SelectMany(d => d.Breaks), b => b.Kind == "locked");
    }
}
