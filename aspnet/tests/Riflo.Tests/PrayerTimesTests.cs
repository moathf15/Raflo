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
}
