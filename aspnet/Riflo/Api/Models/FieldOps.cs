namespace Riflo.Api.Models;

/// <summary>A booking request sent from a campaign's page before the visitor is taken to the campaign's WhatsApp.</summary>
public class BookingRequest
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public int? UserId { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public int People { get; set; } = 1;
    public string? Note { get; set; }
    public string Status { get; set; } = BookingStatuses.New;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

public static class BookingStatuses
{
    public const string New = "New", Contacted = "Contacted", Confirmed = "Confirmed", Declined = "Declined";
    public static readonly string[] All = { New, Contacted, Confirmed, Declined };
}

/// <summary>A notice from the campaign to its riders (meeting point, time change, urgent).</summary>
public class TripNotice
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public string Kind { get; set; } = "general";
    public string Text { get; set; } = "";
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public static readonly string[] Kinds = { "general", "meeting", "time", "urgent" };
}

/// <summary>One rider ticked as on the bus, for a day and a leg (go / back).</summary>
public class BoardingCheck
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public int MemberId { get; set; }
    public DateOnly CheckDate { get; set; }
    public string Leg { get; set; } = "go";
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    public int CheckedByUserId { get; set; }
    public static readonly string[] Legs = { "go", "back" };
}
