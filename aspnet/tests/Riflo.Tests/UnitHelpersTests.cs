using Riflo.Core;
using Riflo.Api.Services;
using Xunit;

namespace Riflo.Tests;

public class UnitHelpersTests
{
    [Theory]
    [InlineData("https://www.google.com/maps/place/Hotel/@24.4689,39.6105,17z/data=!3m1", 24.4689, 39.6105)]
    [InlineData("https://www.google.com/maps/place/x/data=!4m6!3m5!1s0x0:0x0!8m2!3d24.46891!4d39.61052", 24.46891, 39.61052)]
    [InlineData("https://maps.google.com/?q=24.47,39.61", 24.47, 39.61)]
    [InlineData("24.4672, 39.6112", 24.4672, 39.6112)]
    public void Map_links_give_the_point(string link, double lat, double lng)
    {
        var p = MapLinks.Parse(link);
        Assert.NotNull(p);
        Assert.Equal(lat, p!.Value.Lat, 5);
        Assert.Equal(lng, p.Value.Lng, 5);
    }

    [Theory]
    [InlineData("https://maps.app.goo.gl/abc123")]
    [InlineData("hello")]
    [InlineData("99,999")]
    public void Links_without_a_point_give_nothing(string link) => Assert.Null(MapLinks.Parse(link));

    [Fact]
    public void Join_codes_read_well_from_the_organization_name()
    {
        var d = new DateOnly(2027, 1, 5);
        Assert.Equal("ALNOOR-27", Codes.SuggestJoinCode("النور للعمرة", "Al Noor Umrah Travel", d));
        Assert.Equal("ALNOOR-272", Codes.SuggestJoinCode("النور للعمرة", "Al Noor Umrah Travel", d, 1));
        Assert.Equal("الهدى-27", Codes.SuggestJoinCode("شركة الهدى للحج والعمرة", null, d));
        Assert.Equal("ALNOOR-27", Codes.NormalizeJoinCode("  alnoor-٢٧ "));
        Assert.True(Codes.ValidJoinCode("الهدى-27"));
        Assert.False(Codes.ValidJoinCode("a"));
        Assert.False(Codes.ValidJoinCode("<script>"));
    }

    [Fact]
    public void Public_ids_are_random_and_long()
    {
        var a = Codes.PublicId(); var b = Codes.PublicId();
        Assert.Equal(24, a.Length);
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("0551234567", "966551234567")]
    [InlineData("+966 55 123 4567", "966551234567")]
    [InlineData("٠٥٥١٢٣٤٥٦٧", "966551234567")]
    [InlineData("00923001234567", "923001234567")]
    [InlineData("12", null)]
    public void Phones_normalize_for_WhatsApp(string input, string? expected) => Assert.Equal(expected, AccountRules.NormalizePhone(input));

    [Fact]
    public void Licence_numbers_ignore_spaces_and_Arabic_digits() =>
        Assert.Equal("1234AB", RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(" ١٢٣٤-ab ")));

    [Fact]
    public void Csv_cells_cannot_start_a_formula() => Assert.Equal("\"'=HYPERLINK(1)\"", Riflo.Api.Controllers.Csv.Cell("=HYPERLINK(1)"));
}
