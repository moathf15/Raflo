using System.Globalization;

namespace Riflo.Core;

/// <summary>
/// Prayer times by the Umm al-Qura method (Fajr 18.5°, Isha 90 min after Maghrib, 120 min in Ramadan; Asr: shadow
/// factor 1), in the city's local time. Standard solar formulas (sun declination and equation of time), rounded to
/// the nearest minute like the adhan library the earlier app used.
/// </summary>
public static class PrayerTimes
{
    private static readonly UmAlQuraCalendar Hijri = new();

    public static IReadOnlyList<PrayerTime> For(LatLng at, double utcOffsetHours, DateOnly date)
    {
        double jd = JulianDay(date.Year, date.Month, date.Day) - at.Lng / (15 * 24.0);
        var (decl, eqt) = SunPosition(jd + 0.5);
        double noon = 12 - eqt; // hours, local solar
        double Time(double angle, bool afterNoon) => noon + (afterNoon ? 1 : -1) * HourAngle(angle, at.Lat, decl) / 15;
        double asrAngle = -Rad2Deg(Math.Atan(1 / (1 + Math.Tan(Deg2Rad(Math.Abs(at.Lat - decl))))));
        double offset = utcOffsetHours - at.Lng / 15;
        double fajr = Time(18.5, false) + offset;
        double dhuhr = noon + offset;
        double asr = Time(asrAngle, true) + offset;
        double maghrib = Time(0.833, true) + offset;
        var gregorian = date.ToDateTime(TimeOnly.MinValue);
        bool ramadan = Hijri.GetMonth(gregorian) == 9;
        double isha = maghrib + (ramadan ? 2.0 : 1.5);
        int M(double h) => (int)Math.Round(h * 60, MidpointRounding.AwayFromZero);
        return new[]
        {
            new PrayerTime(PrayerName.Fajr, M(fajr)), new PrayerTime(PrayerName.Dhuhr, M(dhuhr)), new PrayerTime(PrayerName.Asr, M(asr)),
            new PrayerTime(PrayerName.Maghrib, M(maghrib)), new PrayerTime(PrayerName.Isha, M(isha))
        };
    }

    private static double HourAngle(double angle, double lat, double decl)
    {
        // angle > 0: the sun below the horizon by `angle`; asr passes a negative angle (sun above).
        double v = (-Math.Sin(Deg2Rad(angle)) - Math.Sin(Deg2Rad(decl)) * Math.Sin(Deg2Rad(lat))) / (Math.Cos(Deg2Rad(decl)) * Math.Cos(Deg2Rad(lat)));
        return Rad2Deg(Math.Acos(Math.Clamp(v, -1, 1)));
    }

    private static (double Declination, double EquationOfTime) SunPosition(double jd)
    {
        double d = jd - 2451545.0;
        double g = Fix(357.529 + 0.98560028 * d, 360);
        double q = Fix(280.459 + 0.98564736 * d, 360);
        double l = Fix(q + 1.915 * Math.Sin(Deg2Rad(g)) + 0.020 * Math.Sin(Deg2Rad(2 * g)), 360);
        double e = 23.439 - 0.00000036 * d;
        double ra = Rad2Deg(Math.Atan2(Math.Cos(Deg2Rad(e)) * Math.Sin(Deg2Rad(l)), Math.Cos(Deg2Rad(l)))) / 15;
        // q/15 and ra wrap at 24 h on slightly different days around the March equinox; keep the difference in ±12 h
        // (it is really within ±0.3 h), or two days a year come out a whole day off.
        double eqt = q / 15 - Fix(ra, 24);
        if (eqt > 12) eqt -= 24; else if (eqt < -12) eqt += 24;
        double decl = Rad2Deg(Math.Asin(Math.Sin(Deg2Rad(e)) * Math.Sin(Deg2Rad(l))));
        return (decl, eqt);
    }

    private static double JulianDay(int year, int month, int day)
    {
        if (month <= 2) { year -= 1; month += 12; }
        double a = Math.Floor(year / 100.0);
        double b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (year + 4716)) + Math.Floor(30.6001 * (month + 1)) + day + b - 1524.5;
    }

    private static double Fix(double a, double b) { a -= b * Math.Floor(a / b); return a < 0 ? a + b : a; }
    private static double Deg2Rad(double d) => d * Math.PI / 180;
    private static double Rad2Deg(double r) => r * 180 / Math.PI;
}
