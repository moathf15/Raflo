namespace Riflo.Api.Models;

public class PilgrimPlan
{
    public int Id { get; set; }
    /// <summary>The owner: an account (UserId) or a guest rider (MemberId).</summary>
    public int? UserId { get; set; }
    public int? MemberId { get; set; }
    public int? AgencyTripId { get; set; }
    public string Title { get; set; } = "";
    public string CityId { get; set; } = "madinah";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int Travellers { get; set; } = 1;
    public string Interests { get; set; } = "religious,history";
    public bool RelaxedPace { get; set; }
    public string Transport { get; set; } = "auto";
    public bool StartAfterFajr { get; set; }
    public int? RestAfterDhuhr { get; set; }
    public int? FirstDayStart { get; set; }
    public int? LastDayEnd { get; set; }
    public double? StartLat { get; set; }
    public double? StartLng { get; set; }
    public string? StartLabel { get; set; }
    public DateOnly? RawdahDate { get; set; }
    public int? RawdahStart { get; set; }
    public int? RawdahEnd { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PlanStop> Stops { get; set; } = new();
}
