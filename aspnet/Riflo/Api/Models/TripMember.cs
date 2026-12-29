namespace Riflo.Api.Models;

public class TripMember
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    /// <summary>The rider's account; null for a guest who joined with the code and a name only.</summary>
    public int? UserId { get; set; }
    public User? User { get; set; }
    /// <summary>The name a guest gave when joining (no account, no phone, no e-mail).</summary>
    public string? GuestName { get; set; }
    public int? BusId { get; set; }
    public Bus? Bus { get; set; }
    public string? RoomNumber { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

    public bool IsGuest => UserId is null;
    /// <summary>The name the campaign sees: the account's display name, or the guest's name.</summary>
    public string Name => User?.DisplayName ?? GuestName ?? "";
}
