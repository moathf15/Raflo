using Riflo.Core;
using Xunit;

namespace Riflo.Tests;

public class PrayerTimesTests
{
    private static readonly LatLng Madinah = new(24.4672, 39.6112);
    private static string Hm(int m) => $"{m / 60}:{m % 60:00}";

    [Theory]
    // Values from the earlier app (adhan, Umm al-Qura) for the same dates and point.
    [InlineData(2026, 12, 11, "5:32", "12:15", "15:14", "17:34", "19:04")]
    [InlineData(2026, 12, 2, null, "12:11", "15:12", "17:33", "19:03")]
    public void Matches_the_earlier_app(int y, int m, int d, string? fajr, string dhuhr, string asr, string maghrib, string isha)
    {
        var t = PrayerTimes.For(Madinah, 3, new DateOnly(y, m, d)).ToDictionary(p => p.Prayer, p => Hm(p.At));
        if (fajr is not null) Assert.Equal(fajr, t[PrayerName.Fajr]);
        Assert.Equal(dhuhr, t[PrayerName.Dhuhr]);
        Assert.Equal(asr, t[PrayerName.Asr]);
        Assert.Equal(maghrib, t[PrayerName.Maghrib]);
        Assert.Equal(isha, t[PrayerName.Isha]);
    }

    [Fact]
    public void Isha_is_two_hours_after_maghrib_in_Ramadan()
    {
        // 1 Ramadan 1448 ≈ 9 Feb 2027 (Umm al-Qura calendar).
        var cal = new System.Globalization.UmAlQuraCalendar();
        var day = DateOnly.FromDateTime(cal.ToDateTime(1448, 9, 10, 0, 0, 0, 0));
        var t = PrayerTimes.For(Madinah, 3, day).ToDictionary(p => p.Prayer, p => p.At);
        Assert.Equal(120, t[PrayerName.Isha] - t[PrayerName.Maghrib]);
    }

    [Fact]
    public void Every_day_for_ten_years_is_sensible_and_follows_the_seasons()
    {
        // The March equinox once gave two days a year with negative times; check every day, not samples.
        var prev = PrayerTimes.For(Madinah, 3, new DateOnly(2025, 12, 31));
        for (var d = new DateOnly(2026, 1, 1); d < new DateOnly(2036, 1, 1); d = d.AddDays(1))
        {
            var t = PrayerTimes.For(Madinah, 3, d);
            Assert.True(t[0].At is > 210 and < 360, $"{d}: Fajr {t[0].At}");
            for (int i = 1; i < 5; i++) Assert.True(t[i].At > t[i - 1].At, $"{d}: prayers out of order");
            Assert.True(t[4].At < 22 * 60, $"{d}: Isha {t[4].At}");
            for (int i = 0; i < 5; i++)
            {
                var change = Math.Abs(t[i].At - prev[i].At);
                if (i == 4 && change is >= 29 and <= 31) continue; // Isha +30 min in Ramadan
                Assert.True(change <= 3, $"{d}: {t[i].Prayer} moved {change} min in a day");
            }
            prev = t;
        }
        // Summer and winter differ as they should in Madinah.
        int At(int m, int day, int i) => PrayerTimes.For(Madinah, 3, new DateOnly(2027, m, day))[i].At;
        Assert.True(At(12, 21, 0) - At(6, 21, 0) > 80);  // Fajr ~1.5 h later in winter
        Assert.True(At(6, 21, 3) - At(12, 21, 3) > 80);  // Maghrib ~1.5 h later in summer
    }
}
