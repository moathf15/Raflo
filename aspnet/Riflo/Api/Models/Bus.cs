namespace Riflo.Api.Models;

public class Bus
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public string Name { get; set; } = "";
    public string? PlateNumber { get; set; }
    public int Capacity { get; set; }
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public List<TripMember> Riders { get; set; } = new();
}
