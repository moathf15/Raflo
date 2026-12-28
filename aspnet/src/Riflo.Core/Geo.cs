namespace Riflo.Core;

public sealed record Leg(double RouteKm, int Minutes, string Mode);

public static class Geo
{
    /// <summary>Straight-line distance in km (haversine).</summary>
    public static double DistanceKm(LatLng a, LatLng b)
    {
        const double R = 6371;
        double dLat = (b.Lat - a.Lat) * Math.PI / 180, dLng = (b.Lng - a.Lng) * Math.PI / 180;
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(a.Lat * Math.PI / 180) * Math.Cos(b.Lat * Math.PI / 180) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Walking speed (km/h) and city taxi speed (km/h); roads are about 1.3× the straight line.</summary>
    public const double WalkKmh = 4.5, TaxiKmh = 30, RoadFactor = 1.3, AutoWalkUpToKm = 1.0;

    /// <summary>
    /// A leg of the day: walked or by taxi. "auto" walks short legs (up to 1 km of road) and takes a taxi otherwise.
    /// </summary>
    public static Leg Leg(double straightKm, string transport)
    {
        double route = Math.Round(straightKm * RoadFactor, 1);
        string mode = transport == "walk" ? "walk" : transport == "taxi" ? "taxi" : route <= AutoWalkUpToKm ? "walk" : "taxi";
        int minutes = mode == "walk" ? Math.Max(2, (int)Math.Round(route / WalkKmh * 60)) : Math.Max(3, (int)Math.Round(route / TaxiKmh * 60));
        return new Leg(route, minutes, mode);
    }
}
