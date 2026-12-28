namespace Riflo.Api.Models;

public class LockedEventRow
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public DateOnly EventDate { get; set; }
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }
    public string EventType { get; set; } = "bus";
    public string Note { get; set; } = "";
    public List<LockedEventPlace> Places { get; set; } = new();
    public List<LockedEventCustomPlace> CustomPlaces { get; set; } = new();
}
