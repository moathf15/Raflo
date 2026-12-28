namespace Riflo.Api.Models;

/// <summary>A single-use code from the admin that lets a campaign create one trip. Only its hash is kept.</summary>
public class TripCreationCode
{
    public int Id { get; set; }
    public string CodeHash { get; set; } = "";
    public string Hint { get; set; } = "";
    public int? AgencyId { get; set; }
    public Agency? Agency { get; set; }
    public string? Note { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public int? UsedByAgencyId { get; set; }
    public Agency? UsedByAgency { get; set; }
    public int? UsedTripId { get; set; }
    public AgencyTrip? UsedTrip { get; set; }
    public DateTime? RevokedAt { get; set; }

    public string State(DateTime now) =>
        RevokedAt is not null ? "revoked" : UsedAt is not null ? "used" : ExpiresAt is DateTime e && e <= now ? "expired" : "ready";
}
