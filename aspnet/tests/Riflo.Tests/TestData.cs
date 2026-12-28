using Riflo.Core;
using Riflo.Core.Content;

namespace Riflo.Tests;

public static class TestData
{
    public static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "data", "madinah"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("data/madinah not found");
        }
    }

    private static readonly Lazy<MadinahImporter.Result> Imported = new(() => MadinahImporter.Import(
        Path.Combine(Root, "data/madinah/v3.1/RIFLO_Madinah_Database-v3_1.json"),
        Path.Combine(Root, "data/madinah/v3.1/translations.json"),
        Path.Combine(Root, "data/madinah/additions.json")));

    public static MadinahImporter.Result Catalogue => Imported.Value;
    public static List<Place> Published => Catalogue.Places.Where(p => p.Status == "published").ToList();
    public static readonly LatLng Madinah = new(24.4672, 39.6112);
    public static IReadOnlyList<PrayerTime> Prayers(DateOnly d) => PrayerTimes.For(Madinah, 3, d);
}
