using System.Globalization;
using System.Text.RegularExpressions;

namespace Riflo.Core;

public static class MapLinks
{
    /// <summary>
    /// A point from a Google Maps link or typed coordinates: "24.46,39.61", ".../@24.46,39.61,17z", "?q=24.46,39.61",
    /// "!3d24.46!4d39.61", "query=" or "ll=". Short links (maps.app.goo.gl) carry no point and are not followed.
    /// </summary>
    public static LatLng? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = Uri.UnescapeDataString(text.Trim());
        const string N = @"(-?\d{1,3}(?:\.\d+)?)";
        var patterns = new[] { $@"!3d{N}!4d{N}", $@"@{N},{N}", $@"[?&](?:q|query|ll|destination|center)={N},\s*{N}", $@"^{N}\s*,\s*{N}$" };
        foreach (var p in patterns)
        {
            var m = Regex.Match(s, p);
            if (!m.Success) continue;
            double lat = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), lng = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (lat is >= -90 and <= 90 && lng is >= -180 and <= 180) return new LatLng(lat, lng);
        }
        return null;
    }

    public static string GoogleMaps(LatLng p) => $"https://www.google.com/maps/search/?api=1&query={p.Lat.ToString("0.######", CultureInfo.InvariantCulture)},{p.Lng.ToString("0.######", CultureInfo.InvariantCulture)}";
    /// <summary>Directions from where the phone is to the point (Google Maps picks walking or driving).</summary>
    public static string Directions(LatLng p) => $"https://www.google.com/maps/dir/?api=1&destination={p.Lat.ToString("0.######", CultureInfo.InvariantCulture)},{p.Lng.ToString("0.######", CultureInfo.InvariantCulture)}";
    public static string GoogleMapsPlace(string placeId, string name) => $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(name)}&query_place_id={Uri.EscapeDataString(placeId)}";
}
