namespace Riflo.Api.Models;

public class TripMember
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? BusId { get; set; }
    public Bus? Bus { get; set; }
    public string? RoomNumber { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}
