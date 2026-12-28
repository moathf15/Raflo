namespace Riflo.Api.Models;

public class AgencyTripEvent
{
    public long Id { get; set; }
    public int TripId { get; set; }
    public string EventType { get; set; } = "";
    public DateOnly EventDate { get; set; }
}
