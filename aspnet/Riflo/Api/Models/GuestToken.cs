namespace Riflo.Api.Models;

/// <summary>A guest's key (cookie on the phone and personal link). Only the SHA-256 hash of the token is kept.</summary>
public class GuestToken
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAt { get; set; }
}
