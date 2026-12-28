using Riflo.Core;
using Riflo.Core.Content;
using Xunit;

namespace Riflo.Tests;

public class CatalogueTests
{
    [Fact]
    public void Imports_the_database_as_before()
    {
        var c = TestData.Catalogue;
        Assert.Equal(42, c.Places.Count);
        Assert.Equal(35, TestData.Published.Count);
        Assert.Equal(7, c.Report.Count(l => l.StartsWith("skipped")));
        Assert.Equal(c.Places.Count, c.Places.Select(p => p.Id).Distinct().Count());
        foreach (var id in new[] { "prophets-mosque", "quba", "qiblatayn", "seven-mosques", "ghamama", "uhud", "quba-walk", "dar-almadinah", "hejaz-railway" })
            Assert.Contains(c.Places, p => p.Id == id);
        Assert.Equal("review", c.Places.Single(p => p.Id == "hejaz-railway").Status);
        Assert.Equal("review", c.Places.Single(p => p.Id == "jumuah-mosque").Status);
        foreach (var p in TestData.Published) Assert.Empty(MadinahImporter.PublishProblems(p, TestData.Madinah));
    }

    [Fact]
    public void Hours_per_weekday_and_text_in_four_languages()
    {
        var fair = TestData.Published.Single(p => p.Name.StartsWith("المعرض والمتحف الدولي للسيرة"));
        Assert.Equal((480, 1350), fair.Hours!.On(1));
        Assert.Equal((960, 1410), fair.Hours!.On(6));
        Assert.Null(TestData.Published.Single(p => p.Id == "dar-almadinah").Hours!.On(5));
        var rate = TestData.Published.Single(p => p.Name == "ريت كافيه");
        Assert.Contains("الجمعة: 07:00–11:30، 13:00–02:00", rate.OpeningHoursText);
        var ayr = TestData.Published.Single(p => p.Name == "مطل جبل عَيْر");
        Assert.Contains("الاثنين: مفتوح طوال اليوم", ayr.OpeningHoursText);
        Assert.Equal("مسجدِ قباء", TestData.Published.Single(p => p.Id == "quba").Translations["ur"].Name);
    }

    [Fact]
    public void Al_Baqi_opens_after_Fajr_and_Asr_and_is_sacred()
    {
        var baqi = TestData.Published.Single(p => p.Name.Contains("البقيع"));
        Assert.True(baqi.Sacred);
        Assert.Equal(2, baqi.Hours!.PrayerWindows!.Length);
        Assert.Contains("الدخول للرجال، والمواعيد تتغير في المواسم", baqi.OpeningHoursText);
        var ws = baqi.Hours.Windows(4, TestData.Prayers(new DateOnly(2026, 12, 10)));
        Assert.Equal(2, ws.Count);
        Assert.Equal(180, ws[0].Close - ws[0].Open);
        Assert.Equal(60, ws[1].Close - ws[1].Open);
    }
}
