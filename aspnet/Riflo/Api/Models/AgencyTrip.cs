namespace Riflo.Api.Models;

public class AgencyTrip
{
    public int Id { get; set; }
    public int AgencyId { get; set; }
    public Agency? Agency { get; set; }
    public string PublicId { get; set; } = "";
    public string Title { get; set; } = "";
    public string HotelName { get; set; } = "";
    public double HotelLat { get; set; }
    public double HotelLng { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string? JoinCode { get; set; }
    public string? WelcomeMessage { get; set; }
    public int? CodeCreatedByUserId { get; set; }
    public DateTime? CodeCreatedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<LockedEventRow> Events { get; set; } = new();
    public List<Bus> Buses { get; set; } = new();
    public List<TripMember> Members { get; set; } = new();
    public List<TripNotice> Notices { get; set; } = new();
}
