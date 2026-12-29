namespace Riflo.Api.Models;

public class Agency
{
    public int Id { get; set; }
    public int OwnerUserId { get; set; }
    public User? Owner { get; set; }
    public string NameAr { get; set; } = "";
    public string? NameEn { get; set; }
    public string LicenseNumber { get; set; } = "";
    public string? CrNumber { get; set; }
    public string LicenseStatus { get; set; } = LicenseStatuses.Pending;
    public DateTime? LicenseCheckedAt { get; set; }
    public int? VerifiedByUserId { get; set; }
    public string? GuideWhatsApp { get; set; }
    public string? BookingWhatsApp { get; set; }
    public string? BookingUrl { get; set; }
    /// <summary>Trips the admin lets this campaign create without a code (each new trip uses one).</summary>
    public int TripAllowance { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<AgencyTrip> Trips { get; set; } = new();
}
