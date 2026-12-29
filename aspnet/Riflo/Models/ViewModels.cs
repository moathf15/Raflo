using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Services;

namespace Riflo.Models;

public class LoginInput
{
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

public class RegisterInput
{
    /// <summary>Pilgrim (a person) or Agency (a campaign).</summary>
    public string Kind { get; set; } = Roles.Pilgrim;
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Password { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
    public string Lang { get; set; } = "ar";
    public string? AgencyNameAr { get; set; }
    public string? AgencyNameEn { get; set; }
    public string? LicenseNumber { get; set; }
    public string? CrNumber { get; set; }
    public bool AcceptTerms { get; set; }
    public string? ReturnUrl { get; set; }
}

public class AgencySettingsInput
{
    public string NameAr { get; set; } = "";
    public string? NameEn { get; set; }
    public string? CrNumber { get; set; }
    public string? GuideWhatsApp { get; set; }
    public string? BookingWhatsApp { get; set; }
    public string? BookingUrl { get; set; }
}

public class TripInput
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string HotelName { get; set; } = "";
    public double? HotelLat { get; set; }
    public double? HotelLng { get; set; }
    public string? HotelLink { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>New trips only: the single-use code the admin issued (RT-XXXX-XXXX).</summary>
    public string? CreationCode { get; set; }
    /// <summary>New trips only: trips the admin still allows this campaign without a code (shown on the form).</summary>
    public int Allowance { get; set; }
}

public class BookingInput
{
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public int People { get; set; } = 1;
    public string? Note { get; set; }
}

public class EventInput
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public DateOnly EventDate { get; set; }
    public string Start { get; set; } = "08:00";
    public string End { get; set; } = "12:00";
    public string EventType { get; set; } = "bus";
    public string? Note { get; set; }
    public List<string> PlaceIds { get; set; } = new();
    public string? CustomName { get; set; }
    public double? CustomLat { get; set; }
    public double? CustomLng { get; set; }
}

public class BusInput
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public string Name { get; set; } = "";
    public string? PlateNumber { get; set; }
    public int Capacity { get; set; } = 50;
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
}

public class PlanInput
{
    public int? AgencyTripId { get; set; }
    public string? Title { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int Travellers { get; set; } = 1;
    public List<string> Interests { get; set; } = new() { Categories.Religious, Categories.History };
    public bool RelaxedPace { get; set; }
    public string Transport { get; set; } = "auto";
    public bool StartAfterFajr { get; set; }
    public int? RestAfterDhuhr { get; set; }
    public string? FirstDayStart { get; set; }
    public string? LastDayEnd { get; set; }
    public DateOnly? RawdahDate { get; set; }
    public string? RawdahStart { get; set; }
    public string? RawdahEnd { get; set; }
}

public sealed record TripStats(int Members, int Buses, int Seats, int Assigned, int Unassigned, int LinkOpened, int PlanCreated, int JoinClicked, int Joined, int Requests = 0, int NewRequests = 0, int Confirmed = 0);

public class AgencyDashboard
{
    public required Agency Agency { get; init; }
    public required List<(AgencyTrip Trip, TripStats Stats)> Trips { get; init; }
    public TripStats Total => new(Trips.Sum(t => t.Stats.Members), Trips.Sum(t => t.Stats.Buses), Trips.Sum(t => t.Stats.Seats), Trips.Sum(t => t.Stats.Assigned),
        Trips.Sum(t => t.Stats.Unassigned), Trips.Sum(t => t.Stats.LinkOpened), Trips.Sum(t => t.Stats.PlanCreated), Trips.Sum(t => t.Stats.JoinClicked), Trips.Sum(t => t.Stats.Joined),
        Trips.Sum(t => t.Stats.Requests), Trips.Sum(t => t.Stats.NewRequests), Trips.Sum(t => t.Stats.Confirmed));
}

public class TripDetail
{
    public required AgencyTrip Trip { get; init; }
    public required TripStats Stats { get; init; }
    public required IReadOnlyList<Place> Places { get; init; }
    public required string PublicUrl { get; init; }
    public bool CanPublish { get; init; }
    public List<TripNotice> Notices { get; init; } = new();
    public List<BookingRequest> Requests { get; init; } = new();
    public DateOnly BoardingDate { get; init; }
    public string BoardingLeg { get; init; } = "go";
    public HashSet<int> Boarded { get; init; } = new();
}

public class CampaignView
{
    public required AgencyTrip Trip { get; init; }
    public required IReadOnlyDictionary<string, Place> Places { get; init; }
    public required string PublicUrl { get; init; }
    public bool IsMember { get; init; }
    public bool IsPilgrim { get; init; }
    public bool Verified { get; init; }
    public string? JoinError { get; set; }
    public List<TripNotice> Notices { get; init; } = new();
    /// <summary>The signed-in visitor's display name (for the WhatsApp message), if any.</summary>
    public string? VisitorName { get; init; }
    /// <summary>The visitor is a guest rider of this campaign (their key opens it).</summary>
    public bool IsGuest { get; init; }
    public string? GuestError { get; set; }
}

public sealed class GuestJoinInput
{
    public string? Code { get; set; }
    public string? Name { get; set; }
}

public class PilgrimDashboard
{
    public required User User { get; init; }
    public required List<TripMember> Memberships { get; init; }
    /// <summary>Member id → the legs (go / back) they were ticked on the bus today.</summary>
    public Dictionary<int, List<string>> BoardedToday { get; init; } = new();
    public required List<PilgrimPlan> Plans { get; init; }
    public required IReadOnlyDictionary<string, Place> Places { get; init; }
    /// <summary>A guest (joined with the code and a name, no account): one trip, no join form, no "leave".</summary>
    public bool IsGuest { get; init; }
    /// <summary>The guest's key works until the end of this day.</summary>
    public DateOnly? GuestUntil { get; init; }
}

public class PlanPage
{
    public required PilgrimPlan Plan { get; init; }
    public required TripPreferences Prefs { get; init; }
    public required List<DayView> Days { get; init; }
    public required Dictionary<string, Place> ById { get; init; }
    public required List<UnscheduledPlace> Unscheduled { get; init; }
    public List<LockedEvent> RawdahClashes => Planner.RawdahClashes(Prefs);
}

public class AdminDashboard
{
    public int Users, Pilgrims, Agencies, AgenciesPending, AgenciesVerified, Trips, Members, Buses, Seats, Places, PlacesPublished, LicensedCompanies, Plans;
    public List<(string Type, int Count)> Events = new();
}

public class SetupInput
{
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
}
