namespace Riflo.Api.Models;

public class PlaceRow
{
    public string Id { get; set; } = "";
    public string CityId { get; set; } = "madinah";
    public string NameAr { get; set; } = "";
    public string SummaryAr { get; set; } = "";
    public string Category { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public int VisitMinutes { get; set; }
    public decimal? CostPerPerson { get; set; }
    public string? OpeningHoursText { get; set; }
    public int? OpenMinute { get; set; }
    public int? CloseMinute { get; set; }
    public string? ClosedWeekdays { get; set; }
    public string? HoursByDay { get; set; }
    public string? PrayerWindows { get; set; }
    public string? Source { get; set; }
    public DateOnly? VerifiedAt { get; set; }
    public string BestTime { get; set; } = "any";
    public string? Etiquette { get; set; }
    public string Status { get; set; } = "draft";
    public bool Sacred { get; set; }
    public string? GooglePlaceId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PlaceTranslationRow> Translations { get; set; } = new();
}
