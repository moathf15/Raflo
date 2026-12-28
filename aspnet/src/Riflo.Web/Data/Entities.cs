namespace Riflo.Web.Data;

public static class Roles
{
    public const string Admin = "Admin", Agency = "Agency", Pilgrim = "Pilgrim";
}

public static class LicenseStatuses
{
    public const string Pending = "Pending", Verified = "Verified", Rejected = "Rejected";
}

public class City
{
    public string Id { get; set; } = "";
    public string NameAr { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public string TimeZone { get; set; } = "Asia/Riyadh";
    public bool Active { get; set; } = true;
}

public class PlaceRow
{
    public string Id { get; set; } = "";
    public string CityId { get; set; } = "madinah";
    public string NameAr { get; set; } = "";
    public string SummaryAr { get; set; } = "";
    public string Category { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public int VisitMinutes { get; set; }
    public decimal? CostPerPerson { get; set; }
    public string? OpeningHoursText { get; set; }
    public int? OpenMinute { get; set; }
    public int? CloseMinute { get; set; }
    public string? ClosedWeekdays { get; set; }
    public string? HoursByDay { get; set; }
    public string? PrayerWindows { get; set; }
    public string? Source { get; set; }
    public DateOnly? VerifiedAt { get; set; }
    public string BestTime { get; set; } = "any";
    public string? Etiquette { get; set; }
    public string Status { get; set; } = "draft";
    public bool Sacred { get; set; }
    public string? GooglePlaceId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PlaceTranslationRow> Translations { get; set; } = new();
}

public class PlaceTranslationRow
{
    public string PlaceId { get; set; } = "";
    public string Lang { get; set; } = "";
    public string? Name { get; set; }
    public string? Summary { get; set; }
    public string? Etiquette { get; set; }
    public string? OpeningHours { get; set; }
}

public class User
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    public string UserNameNormalized { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = Roles.Pilgrim;
    public string Lang { get; set; } = "ar";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public Agency? Agency { get; set; }
}

public class LicensedCompany
{
    public int Id { get; set; }
    public string LicenseNumber { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string? NameEn { get; set; }
    public string Kind { get; set; } = "umrah";
    public string? Source { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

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
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<AgencyTrip> Trips { get; set; } = new();
}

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
}

public class LockedEventRow
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public DateOnly EventDate { get; set; }
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }
    public string EventType { get; set; } = "bus";
    public string Note { get; set; } = "";
    public List<LockedEventPlace> Places { get; set; } = new();
    public List<LockedEventCustomPlace> CustomPlaces { get; set; } = new();
}

public class LockedEventPlace
{
    public int EventId { get; set; }
    public string PlaceId { get; set; } = "";
}

public class LockedEventCustomPlace
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
}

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
    public List<TripMember> Riders { get; set; } = new();
}

public class TripMember
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public AgencyTrip? Trip { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? BusId { get; set; }
    public Bus? Bus { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}

public class AgencyTripEvent
{
    public long Id { get; set; }
    public int TripId { get; set; }
    public string EventType { get; set; } = "";
    public DateOnly EventDate { get; set; }
}

public class PilgrimPlan
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? AgencyTripId { get; set; }
    public string Title { get; set; } = "";
    public string CityId { get; set; } = "madinah";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int Travellers { get; set; } = 1;
    public string Interests { get; set; } = "religious,history";
    public bool RelaxedPace { get; set; }
    public string Transport { get; set; } = "auto";
    public bool StartAfterFajr { get; set; }
    public int? RestAfterDhuhr { get; set; }
    public int? FirstDayStart { get; set; }
    public int? LastDayEnd { get; set; }
    public double? StartLat { get; set; }
    public double? StartLng { get; set; }
    public string? StartLabel { get; set; }
    public DateOnly? RawdahDate { get; set; }
    public int? RawdahStart { get; set; }
    public int? RawdahEnd { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PlanStop> Stops { get; set; } = new();
}

public class PlanStop
{
    public int PlanId { get; set; }
    public int DayIndex { get; set; }
    public int Position { get; set; }
    public string PlaceId { get; set; } = "";
}
