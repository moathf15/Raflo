using Microsoft.EntityFrameworkCore;

using Riflo.Api.Models;

namespace Riflo.Api.Data;

/// <summary>Maps to the tables made by db/01_schema.sql (no migrations: the SQL scripts are the source of truth).</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<City> Cities => Set<City>();
    public DbSet<PlaceRow> Places => Set<PlaceRow>();
    public DbSet<PlaceTranslationRow> PlaceTranslations => Set<PlaceTranslationRow>();
    public DbSet<User> Users => Set<User>();
    public DbSet<LicensedCompany> LicensedCompanies => Set<LicensedCompany>();
    public DbSet<Agency> Agencies => Set<Agency>();
    public DbSet<AgencyTrip> AgencyTrips => Set<AgencyTrip>();
    public DbSet<LockedEventRow> LockedEvents => Set<LockedEventRow>();
    public DbSet<LockedEventPlace> LockedEventPlaces => Set<LockedEventPlace>();
    public DbSet<LockedEventCustomPlace> LockedEventCustomPlaces => Set<LockedEventCustomPlace>();
    public DbSet<Bus> Buses => Set<Bus>();
    public DbSet<TripMember> TripMembers => Set<TripMember>();
    public DbSet<GuestToken> GuestTokens => Set<GuestToken>();
    public DbSet<AgencyTripEvent> AgencyTripEvents => Set<AgencyTripEvent>();
    public DbSet<PilgrimPlan> PilgrimPlans => Set<PilgrimPlan>();
    public DbSet<PlanStop> PlanStops => Set<PlanStop>();
    public DbSet<TripCreationCode> TripCreationCodes => Set<TripCreationCode>();
    public DbSet<BookingRequest> BookingRequests => Set<BookingRequest>();
    public DbSet<TripNotice> TripNotices => Set<TripNotice>();
    public DbSet<BoardingCheck> BoardingChecks => Set<BoardingCheck>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<City>().ToTable("Cities");
        b.Entity<PlaceRow>(e =>
        {
            e.ToTable("Places");
            e.Property(x => x.CostPerPerson).HasPrecision(10, 2);
            e.HasMany(x => x.Translations).WithOne().HasForeignKey(t => t.PlaceId);
        });
        b.Entity<PlaceTranslationRow>(e => { e.ToTable("PlaceTranslations"); e.HasKey(x => new { x.PlaceId, x.Lang }); e.Property(x => x.Lang).IsUnicode(false).HasMaxLength(2).IsFixedLength(); });
        b.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.Property(x => x.Lang).IsUnicode(false).HasMaxLength(2).IsFixedLength();
            e.HasIndex(x => x.UserNameNormalized).IsUnique();
            e.HasOne(x => x.Agency).WithOne(a => a.Owner).HasForeignKey<Agency>(a => a.OwnerUserId);
        });
        b.Entity<LicensedCompany>().ToTable("LicensedCompanies");
        b.Entity<Agency>().ToTable("Agencies");
        b.Entity<AgencyTrip>(e =>
        {
            e.ToTable("AgencyTrips");
            e.Property(x => x.PublicId).IsUnicode(false).HasMaxLength(24).IsFixedLength();
            e.HasOne(x => x.Agency).WithMany(a => a.Trips).HasForeignKey(x => x.AgencyId);
        });
        b.Entity<LockedEventRow>(e =>
        {
            e.ToTable("LockedEvents");
            e.HasOne(x => x.Trip).WithMany(t => t.Events).HasForeignKey(x => x.TripId);
            e.HasMany(x => x.Places).WithOne().HasForeignKey(p => p.EventId);
            e.HasMany(x => x.CustomPlaces).WithOne().HasForeignKey(p => p.EventId);
        });
        b.Entity<LockedEventPlace>(e => { e.ToTable("LockedEventPlaces"); e.HasKey(x => new { x.EventId, x.PlaceId }); });
        b.Entity<LockedEventCustomPlace>().ToTable("LockedEventCustomPlaces");
        b.Entity<Bus>(e => { e.ToTable("Buses"); e.HasOne(x => x.Trip).WithMany(t => t.Buses).HasForeignKey(x => x.TripId); });
        b.Entity<TripMember>(e =>
        {
            e.ToTable("TripMembers");
            e.HasOne(x => x.Trip).WithMany(t => t.Members).HasForeignKey(x => x.TripId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Bus).WithMany(bb => bb.Riders).HasForeignKey(x => x.BusId).OnDelete(DeleteBehavior.ClientSetNull);
        });
        b.Entity<AgencyTripEvent>().ToTable("AgencyTripEvents");
        b.Entity<PilgrimPlan>(e => { e.ToTable("PilgrimPlans"); e.HasOne<TripMember>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.NoAction); e.HasMany(x => x.Stops).WithOne().HasForeignKey(s => s.PlanId); });
        b.Entity<PlanStop>(e => { e.ToTable("PlanStops"); e.HasKey(x => new { x.PlanId, x.DayIndex, x.Position }); });
        b.Entity<BookingRequest>(e => { e.ToTable("BookingRequests"); e.HasOne(x => x.Trip).WithMany().HasForeignKey(x => x.TripId); });
        b.Entity<TripNotice>(e => { e.ToTable("TripNotices"); e.HasOne<AgencyTrip>().WithMany(t => t.Notices).HasForeignKey(x => x.TripId); });
        b.Entity<GuestToken>(e => { e.ToTable("GuestTokens"); e.Property(x => x.TokenHash).IsFixedLength().HasMaxLength(64).IsUnicode(false); e.HasOne<TripMember>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade); });
        b.Entity<BoardingCheck>(e => { e.ToTable("BoardingChecks"); e.HasOne<TripMember>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.NoAction); });
        b.Entity<TripCreationCode>(e =>
        {
            e.ToTable("TripCreationCodes");
            e.Property(x => x.CodeHash).IsUnicode(false).HasMaxLength(64).IsFixedLength();
            e.HasOne(x => x.Agency).WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.UsedByAgency).WithMany().HasForeignKey(x => x.UsedByAgencyId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.UsedTrip).WithMany().HasForeignKey(x => x.UsedTripId).OnDelete(DeleteBehavior.ClientSetNull);
        });
    }
}
