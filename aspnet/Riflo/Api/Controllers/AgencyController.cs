using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Models;

namespace Riflo.Api.Controllers
{
    public sealed record BusAssignRequest(int? BusId);
    public sealed record RoomRequest(string? Room);
    public sealed record GuestLinkRequest(bool Renew);
    public sealed record NoticeRequest(string? Kind, string? Text);
    public sealed record RequestStatusRequest(string? Status);
    public sealed record BoardingRequest(int MemberId, DateOnly Date, string? Leg, bool Boarded);

    /// <summary>The agency's settings page: the agency and its form.</summary>
    public sealed class AgencySettingsPage
    {
        public required Agency Agency { get; init; }
        public required AgencySettingsInput Input { get; init; }
    }

    // The campaign (agency): trips, programme, buses, riders and its numbers. Every trip is checked to be this agency's.
    // URL: api/Agency
    [Route("api/[controller]"), Authorize(Roles = Roles.Agency)]
    public class AgencyController(ApplicationDbContext db, CatalogueService catalogue) : ApiBase
    {
        private Task<Agency> MyAgencyAsync() => db.Agencies.FirstAsync(a => a.OwnerUserId == UserId);

        // a trip of this agency only; anything else is "not found"
        private Task<AgencyTrip?> MyTripAsync(int id, bool full = false)
        {
            IQueryable<AgencyTrip> q = db.AgencyTrips.Include(t => t.Agency);
            if (full)
                q = q.Include(t => t.Events).ThenInclude(e => e.Places).Include(t => t.Events).ThenInclude(e => e.CustomPlaces)
                    .Include(t => t.Buses).Include(t => t.Members).ThenInclude(m => m.User).AsSplitQuery();
            return q.FirstOrDefaultAsync(t => t.Id == id && t.Agency!.OwnerUserId == UserId);
        }

        // GET api/Agency/Summary   → trips, members, buses, seats, riders
        [HttpGet("Summary")]
        public async Task<IActionResult> Summary()
        {
            var agency = await db.Agencies.AsNoTracking().FirstOrDefaultAsync(a => a.OwnerUserId == UserId);
            if (agency is null) return NotFound();
            var trips = await db.AgencyTrips.AsNoTracking().Where(t => t.AgencyId == agency.Id)
                .Select(t => new
                {
                    t.Id, t.Title, t.StartDate, t.EndDate,
                    members = t.Members.Count(m => m.Status == "Active"),
                    buses = t.Buses.Count, seats = t.Buses.Sum(b => (int?)b.Capacity) ?? 0,
                    riders = t.Members.Count(m => m.Status == "Active" && m.BusId != null)
                }).ToListAsync();
            return Ok(new
            {
                agency = agency.NameAr, licenseStatus = agency.LicenseStatus,
                totals = new { trips = trips.Count, members = trips.Sum(t => t.members), buses = trips.Sum(t => t.buses), seats = trips.Sum(t => t.seats), riders = trips.Sum(t => t.riders), unassigned = trips.Sum(t => t.members - t.riders) },
                trips = trips.Select(t => new { t.Id, t.Title, t.StartDate, t.EndDate, t.members, t.buses, t.seats, t.riders, unassigned = t.members - t.riders })
            });
        }

        // GET api/Agency/Dashboard
        [HttpGet("Dashboard")]
        public async Task<AgencyDashboard> Dashboard()
        {
            var agency = await db.Agencies.AsNoTracking().FirstAsync(a => a.OwnerUserId == UserId);
            var trips = await db.AgencyTrips.AsNoTracking().Where(t => t.AgencyId == agency.Id).OrderByDescending(t => t.StartDate).ToListAsync();
            var stats = await Stats.ForTripsAsync(db, trips.Select(t => t.Id).ToList());
            return new AgencyDashboard { Agency = agency, Trips = trips.Select(t => (t, stats[t.Id])).ToList() };
        }

        // GET api/Agency/Settings
        [HttpGet("Settings")]
        public async Task<AgencySettingsPage> Settings()
        {
            var a = await db.Agencies.AsNoTracking().FirstAsync(x => x.OwnerUserId == UserId);
            return new AgencySettingsPage
            {
                Agency = a,
                Input = new AgencySettingsInput { NameAr = a.NameAr, NameEn = a.NameEn, CrNumber = a.CrNumber, GuideWhatsApp = a.GuideWhatsApp, BookingWhatsApp = a.BookingWhatsApp, BookingUrl = a.BookingUrl }
            };
        }

        // POST api/Agency/Settings   body: AgencySettingsInput
        [HttpPost("Settings")]
        public async Task<IActionResult> SaveSettings([FromBody] AgencySettingsInput input)
        {
            var a = await MyAgencyAsync();
            var errors = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(input.NameAr) || input.NameAr.Trim().Length > 150) errors[nameof(input.NameAr)] = "err.agency_name";
            string? guide = AccountRules.NormalizePhone(input.GuideWhatsApp), booking = AccountRules.NormalizePhone(input.BookingWhatsApp);
            if (!string.IsNullOrWhiteSpace(input.GuideWhatsApp) && guide is null) errors[nameof(input.GuideWhatsApp)] = "err.phone";
            if (!string.IsNullOrWhiteSpace(input.BookingWhatsApp) && booking is null) errors[nameof(input.BookingWhatsApp)] = "err.phone";
            string? url = string.IsNullOrWhiteSpace(input.BookingUrl) ? null : input.BookingUrl.Trim();
            if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && url.Length <= 500)) errors[nameof(input.BookingUrl)] = "err.url";
            if (errors.Count > 0) return FormErrors(errors);
            a.NameAr = input.NameAr.Trim(); a.NameEn = string.IsNullOrWhiteSpace(input.NameEn) ? null : input.NameEn.Trim();
            a.CrNumber = string.IsNullOrWhiteSpace(input.CrNumber) ? null : RegistryLicenseVerifier.ToAsciiDigits(input.CrNumber).Trim();
            a.GuideWhatsApp = guide; a.BookingWhatsApp = booking; a.BookingUrl = url;
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // GET api/Agency/Trips/New   → an empty trip form (today, hotel at the Prophet's Mosque)
        [HttpGet("Trips/New")]
        public async Task<TripInput> NewTrip()
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
            var me = await db.Agencies.AsNoTracking().FirstAsync(a => a.OwnerUserId == UserId);
            return new TripInput { StartDate = today, EndDate = today.AddDays(3), HotelLat = Planner.ProphetsMosque.Lat, HotelLng = Planner.ProphetsMosque.Lng,
                Allowance = me.LicenseStatus == LicenseStatuses.Verified ? me.TripAllowance : 0 };
        }

        // GET api/Agency/Trips/{id}/Form
        [HttpGet("Trips/{id:int}/Form")]
        public async Task<IActionResult> TripForm(int id)
        {
            var t = await MyTripAsync(id);
            if (t is null) return NotFound();
            return Ok(new TripInput { Id = t.Id, Title = t.Title, HotelName = t.HotelName, HotelLat = t.HotelLat, HotelLng = t.HotelLng, StartDate = t.StartDate, EndDate = t.EndDate });
        }

        // POST api/Agency/Trips   body: TripInput (Id = 0 for a new trip)   → { data: id }
        // The hotel point can come from a Google Maps link or from the map.
        [HttpPost("Trips")]
        public async Task<IActionResult> SaveTrip([FromBody] TripInput input)
        {
            var errors = new Dictionary<string, string>();
            if (MapLinks.Parse(input.HotelLink) is { } fromLink) { input.HotelLat = fromLink.Lat; input.HotelLng = fromLink.Lng; }
            else if (!string.IsNullOrWhiteSpace(input.HotelLink)) errors[nameof(input.HotelLink)] = "err.map_link";
            if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 150) errors[nameof(input.Title)] = "err.title";
            if (string.IsNullOrWhiteSpace(input.HotelName) || input.HotelName.Trim().Length > 150) errors[nameof(input.HotelName)] = "err.hotel";
            if (input.HotelLat is not double lat || input.HotelLng is not double lng || Geo.DistanceKm(new LatLng(lat, lng), Planner.ProphetsMosque) > 60) errors[nameof(input.HotelLat)] = "err.hotel_location";
            if (input.EndDate < input.StartDate || input.EndDate.DayNumber - input.StartDate.DayNumber >= Planner.MaxDays) errors[nameof(input.EndDate)] = "err.plan_dates";
            TripCreationCode? creation = null;
            Agency? me = null;
            bool useAllowance = false;
            if (input.Id == 0)
            {
                // a new trip needs a code from the admin (for this campaign or any, unused, not expired),
                // or, for a verified campaign, one of the trips the admin allowed it (its allowance)
                me = await MyAgencyAsync();
                var norm = Codes.NormalizeTripCode(input.CreationCode);
                useAllowance = string.IsNullOrWhiteSpace(input.CreationCode) && me.LicenseStatus == LicenseStatuses.Verified && me.TripAllowance > 0;
                if (useAllowance) { }
                else if (string.IsNullOrWhiteSpace(input.CreationCode)) errors[nameof(input.CreationCode)] = "err.trip_code_required";
                else if (norm is null) errors[nameof(input.CreationCode)] = "err.trip_code_bad";
                else
                {
                    var hash = Codes.HashTripCode(norm);
                    creation = await db.TripCreationCodes.FirstOrDefaultAsync(c => c.CodeHash == hash);
                    var state = creation?.State(DateTime.UtcNow);
                    if (creation is null || state == "revoked" || (creation.AgencyId is int only && only != me.Id)) errors[nameof(input.CreationCode)] = "err.trip_code_bad";
                    else if (state == "used") errors[nameof(input.CreationCode)] = "err.trip_code_used";
                    else if (state == "expired") errors[nameof(input.CreationCode)] = "err.trip_code_expired";
                }
            }
            if (errors.Count > 0) return FormErrors(errors);
            AgencyTrip trip;
            if (input.Id == 0)
            {
                // claim the code (or one trip of the allowance) first, atomically: two requests cannot both use it
                var now = DateTime.UtcNow;
                if (useAllowance)
                {
                    var took = await db.Agencies.Where(a => a.Id == me!.Id && a.TripAllowance > 0).ExecuteUpdateAsync(x => x.SetProperty(a => a.TripAllowance, a => a.TripAllowance - 1));
                    if (took == 0) return FormErrors(new() { [nameof(input.CreationCode)] = "err.trip_code_required" });
                }
                else
                {
                    var claimed = await db.TripCreationCodes.Where(c => c.Id == creation!.Id && c.UsedAt == null && c.RevokedAt == null)
                        .ExecuteUpdateAsync(x => x.SetProperty(c => c.UsedAt, now).SetProperty(c => c.UsedByAgencyId, me!.Id));
                    if (claimed == 0) return FormErrors(new() { [nameof(input.CreationCode)] = "err.trip_code_used" });
                }
                trip = new AgencyTrip { AgencyId = me!.Id, PublicId = Codes.PublicId() };
                db.AgencyTrips.Add(trip);
            }
            else
            {
                var found = await MyTripAsync(input.Id, full: true);
                if (found is null) return NotFound();
                trip = found;
                if (trip.Events.Any(e => e.EventDate < input.StartDate || e.EventDate > input.EndDate)) return FormErrors(new() { [nameof(input.StartDate)] = "err.events_outside" });
            }
            trip.Title = input.Title.Trim(); trip.HotelName = input.HotelName.Trim(); trip.HotelLat = input.HotelLat!.Value; trip.HotelLng = input.HotelLng!.Value;
            trip.StartDate = input.StartDate; trip.EndDate = input.EndDate;
            try { await db.SaveChangesAsync(); }
            catch when (creation is not null || useAllowance)
            {
                // the trip was not saved: give the code (or the allowance) back
                if (creation is not null)
                    await db.TripCreationCodes.Where(c => c.Id == creation.Id).ExecuteUpdateAsync(x => x.SetProperty(c => c.UsedAt, (DateTime?)null).SetProperty(c => c.UsedByAgencyId, (int?)null));
                else
                    await db.Agencies.Where(a => a.Id == me!.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.TripAllowance, a => a.TripAllowance + 1));
                throw;
            }
            if (creation is not null)
                await db.TripCreationCodes.Where(c => c.Id == creation.Id).ExecuteUpdateAsync(x => x.SetProperty(c => c.UsedTripId, trip.Id));
            // a verified campaign's new trip gets its join code from the organization's name at once
            if (me is not null) await JoinCodes.AssignMissingAsync(db, me, UserId);
            return Done("msg.saved", trip.Id);
        }

        // POST api/Agency/Trips/{id}/Delete   (pilgrims' own plans keep their stops)
        [HttpPost("Trips/{id:int}/Delete")]
        public async Task<IActionResult> DeleteTrip(int id)
        {
            var t = await MyTripAsync(id);
            if (t is null) return NotFound();
            await db.PilgrimPlans.Where(p => p.AgencyTripId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.AgencyTripId, (int?)null));
            await db.TripMembers.Where(m => m.TripId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.BusId, (int?)null));
            // guests' plans belong to their rider in this trip, so they go with it
            await db.PilgrimPlans.Where(p => p.MemberId != null && db.TripMembers.Any(m => m.Id == p.MemberId && m.TripId == id)).ExecuteDeleteAsync();
            db.AgencyTrips.Remove(t);
            await db.SaveChangesAsync();
            return Done("msg.deleted");
        }

        // GET api/Agency/Trips/{id}   → the trip with its programme, buses, riders and numbers
        // GET api/Agency/Trips/{id}?date=2027-01-10&leg=go   → also its notices, booking requests and who boarded that day and leg
        [HttpGet("Trips/{id:int}")]
        public async Task<IActionResult> Trip(int id, [FromQuery] DateOnly? date, [FromQuery] string? leg)
        {
            var t = await MyTripAsync(id, full: true);
            if (t is null) return NotFound();
            var stats = (await Stats.ForTripsAsync(db, new[] { id }))[id];
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
            var day = date is DateOnly d && d >= t.StartDate && d <= t.EndDate ? d : today < t.StartDate ? t.StartDate : today > t.EndDate ? t.EndDate : today;
            var l = BoardingCheck.Legs.Contains(leg) ? leg! : "go";
            return Ok(new TripDetail
            {
                Trip = t, Stats = stats, Places = await catalogue.PublishedAsync(), PublicUrl = PublicUrl(t.PublicId),
                CanPublish = t.Agency!.LicenseStatus == LicenseStatuses.Verified,
                Notices = await db.TripNotices.AsNoTracking().Where(n => n.TripId == id).OrderByDescending(n => n.CreatedAt).Take(50).ToListAsync(),
                Requests = await db.BookingRequests.AsNoTracking().Where(r => r.TripId == id).OrderBy(r => r.Status == BookingStatuses.New ? 0 : 1).ThenByDescending(r => r.CreatedAt).Take(300).ToListAsync(),
                BoardingDate = day, BoardingLeg = l,
                Boarded = (await db.BoardingChecks.AsNoTracking().Where(b => b.TripId == id && b.CheckDate == day && b.Leg == l).Select(b => b.MemberId).ToListAsync()).ToHashSet()
            });
        }

        // POST api/Agency/Trips/{id}/Notices   body: { kind, text }   → riders see it at the top of their page
        [HttpPost("Trips/{id:int}/Notices")]
        public async Task<IActionResult> AddNotice(int id, [FromBody] NoticeRequest r)
        {
            var t = await MyTripAsync(id);
            if (t is null) return NotFound();
            var text = (r.Text ?? "").Trim();
            if (text.Length is < 3 or > 300) return Fail("err.notice_text");
            if (!TripNotice.Kinds.Contains(r.Kind)) return Fail("err.notice_kind");
            db.TripNotices.Add(new TripNotice { TripId = id, Kind = r.Kind!, Text = text, CreatedByUserId = UserId });
            await db.SaveChangesAsync();
            return Done("msg.notice_sent");
        }

        // POST api/Agency/Trips/{id}/Notices/{noticeId}/Delete
        [HttpPost("Trips/{id:int}/Notices/{noticeId:int}/Delete")]
        public async Task<IActionResult> DeleteNotice(int id, int noticeId)
        {
            if (await MyTripAsync(id) is null) return NotFound();
            int n = await db.TripNotices.Where(x => x.Id == noticeId && x.TripId == id).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Done("msg.deleted");
        }

        // POST api/Agency/Trips/{id}/Requests/{requestId}/Status   body: { status: New | Contacted | Confirmed | Declined }
        [HttpPost("Trips/{id:int}/Requests/{requestId:int}/Status")]
        public async Task<IActionResult> SetRequestStatus(int id, int requestId, [FromBody] RequestStatusRequest r)
        {
            if (await MyTripAsync(id) is null) return NotFound();
            if (!BookingStatuses.All.Contains(r.Status)) return Fail("err.status");
            var now = DateTime.UtcNow;
            int n = await db.BookingRequests.Where(x => x.Id == requestId && x.TripId == id)
                .ExecuteUpdateAsync(x => x.SetProperty(b => b.Status, r.Status!).SetProperty(b => b.UpdatedAt, now));
            return n == 0 ? NotFound() : Done("msg.saved");
        }

        // POST api/Agency/Trips/{id}/Boarding   body: { memberId, date, leg, boarded }   → ticks a rider on (or off) the bus
        [HttpPost("Trips/{id:int}/Boarding")]
        public async Task<IActionResult> Boarding(int id, [FromBody] BoardingRequest r)
        {
            var t = await MyTripAsync(id);
            if (t is null) return NotFound();
            if (r.Date < t.StartDate || r.Date > t.EndDate || !BoardingCheck.Legs.Contains(r.Leg)) return Fail("err.boarding_day");
            if (!await db.TripMembers.AnyAsync(m => m.Id == r.MemberId && m.TripId == id && m.Status == "Active")) return NotFound();
            var existing = await db.BoardingChecks.FirstOrDefaultAsync(b => b.MemberId == r.MemberId && b.CheckDate == r.Date && b.Leg == r.Leg);
            if (r.Boarded && existing is null) db.BoardingChecks.Add(new BoardingCheck { TripId = id, MemberId = r.MemberId, CheckDate = r.Date, Leg = r.Leg!, CheckedByUserId = UserId });
            else if (!r.Boarded && existing is not null) db.BoardingChecks.Remove(existing);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) when (r.Boarded) { /* ticked twice at once: it is already on */ }
            return Done();
        }

        // POST api/Agency/Trips/{id}/Members/{memberId}/GuestLink   body: { renew }   → { data: personal link, url: WhatsApp }
        // A guest's personal link, to send them on WhatsApp (the campaign picks the chat: no phone number is kept).
        // Only the hash of each key is stored, so every send makes a new key. With renew, every earlier key
        // (the guest's phone and any link sent before) stops at once: for a link that reached someone else.
        [HttpPost("Trips/{id:int}/Members/{memberId:int}/GuestLink")]
        public async Task<IActionResult> GuestLink(int id, int memberId, [FromBody] GuestLinkRequest r)
        {
            var t = await MyTripAsync(id, full: true);
            var m = t?.Members.FirstOrDefault(x => x.Id == memberId && x.Status == "Active" && x.IsGuest);
            if (m is null) return NotFound();
            if (GuestAccess.Today > GuestAccess.LastDay(t!)) return Fail("err.trip_over");
            string key = await GuestAccess.IssueAsync(db, m.Id, r.Renew);
            string link = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/g/k/{key}";
            string text = T.F("guest.link_message", m.GuestName!, t!.Title, link);
            return Ok(new { message = r.Renew ? "msg.guest_link_renewed" : null, data = link, url = $"https://wa.me/?text={Uri.EscapeDataString(text)}" });
        }

        // POST api/Agency/Trips/{id}/Members/{memberId}/Room   body: { room }   (empty clears it)
        [HttpPost("Trips/{id:int}/Members/{memberId:int}/Room")]
        public async Task<IActionResult> SetRoom(int id, int memberId, [FromBody] RoomRequest r)
        {
            var t = await MyTripAsync(id, full: true);
            var m = t?.Members.FirstOrDefault(x => x.Id == memberId && x.Status == "Active");
            if (m is null) return NotFound();
            var room = (r.Room ?? "").Trim();
            if (room.Length > 20) return Fail("err.room");
            m.RoomNumber = room.Length == 0 ? null : room;
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // POST api/Agency/Trips/{tripId}/Events   body: EventInput (Id = 0 for a new event)
        [HttpPost("Trips/{tripId:int}/Events")]
        public async Task<IActionResult> SaveEvent(int tripId, [FromBody] EventInput input)
        {
            var t = await MyTripAsync(tripId, full: true);
            if (t is null) return NotFound();
            int? start = Minutes(input.Start), end = Minutes(input.End);
            string? error = null;
            if (input.EventDate < t.StartDate || input.EventDate > t.EndDate) error = "err.event_date";
            else if (start is null || end is null || end <= start) error = "err.event_times";
            else if (!LockedEvent.Types.Contains(input.EventType)) error = "err.event_type";
            else if ((input.Note ?? "").Length > 120) error = "err.note";
            var published = (await catalogue.PublishedAsync()).Select(p => p.Id).ToHashSet();
            var placeIds = (input.PlaceIds ?? new()).Where(published.Contains).Distinct().ToList();
            bool custom = !string.IsNullOrWhiteSpace(input.CustomName);
            if (error is null && custom && (input.CustomName!.Trim().Length > 80 || input.CustomLat is not double cl || input.CustomLng is not double cg || Geo.DistanceKm(new LatLng(cl, cg), Planner.ProphetsMosque) > 60)) error = "err.custom_place";
            if (error is null && t.Events.Where(e => e.Id != input.Id && e.EventDate == input.EventDate).Any(e => e.StartMinute < end && start < e.EndMinute)) error = "err.event_overlap";
            if (error is not null) return Fail(error);

            LockedEventRow ev;
            if (input.Id == 0) { ev = new LockedEventRow { TripId = tripId }; db.LockedEvents.Add(ev); }
            else
            {
                var found = t.Events.FirstOrDefault(e => e.Id == input.Id);
                if (found is null) return NotFound();
                ev = found;
                db.LockedEventPlaces.RemoveRange(ev.Places);
                ev.Places.Clear();
            }
            ev.EventDate = input.EventDate; ev.StartMinute = start!.Value; ev.EndMinute = end!.Value; ev.EventType = input.EventType; ev.Note = (input.Note ?? "").Trim();
            foreach (var p in placeIds) ev.Places.Add(new LockedEventPlace { PlaceId = p });
            if (custom) ev.CustomPlaces.Add(new LockedEventCustomPlace { Name = input.CustomName!.Trim(), Lat = input.CustomLat!.Value, Lng = input.CustomLng!.Value });
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // POST api/Agency/Trips/{id}/Events/{eventId}/Delete
        [HttpPost("Trips/{id:int}/Events/{eventId:int}/Delete")]
        public async Task<IActionResult> DeleteEvent(int id, int eventId)
        {
            var t = await MyTripAsync(id, full: true);
            var ev = t?.Events.FirstOrDefault(e => e.Id == eventId);
            if (ev is null) return NotFound();
            db.LockedEvents.Remove(ev);
            await db.SaveChangesAsync();
            return Done("msg.deleted");
        }

        // POST api/Agency/Trips/{id}/Events/{eventId}/Custom/{customId}/Delete
        [HttpPost("Trips/{id:int}/Events/{eventId:int}/Custom/{customId:int}/Delete")]
        public async Task<IActionResult> DeleteCustomPlace(int id, int eventId, int customId)
        {
            var t = await MyTripAsync(id, full: true);
            var c = t?.Events.FirstOrDefault(e => e.Id == eventId)?.CustomPlaces.FirstOrDefault(x => x.Id == customId);
            if (c is null) return NotFound();
            db.LockedEventCustomPlaces.Remove(c);
            await db.SaveChangesAsync();
            return Done();
        }

        // POST api/Agency/Trips/{tripId}/Buses   body: BusInput (Id = 0 for a new bus)
        [HttpPost("Trips/{tripId:int}/Buses")]
        public async Task<IActionResult> SaveBus(int tripId, [FromBody] BusInput input)
        {
            var t = await MyTripAsync(tripId, full: true);
            if (t is null) return NotFound();
            string? error = null;
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 60) error = "err.bus_name";
            else if (input.Capacity is < 1 or > 100) error = "err.bus_capacity";
            else if ((input.PlateNumber ?? "").Length > 20 || (input.DriverName ?? "").Length > 80) error = "err.bus_fields";
            string? phone = AccountRules.NormalizePhone(input.DriverPhone);
            if (error is null && !string.IsNullOrWhiteSpace(input.DriverPhone) && phone is null) error = "err.phone";
            Bus? bus = input.Id == 0 ? null : t.Buses.FirstOrDefault(b => b.Id == input.Id);
            if (input.Id != 0 && bus is null) return NotFound();
            if (error is null && bus is not null && t.Members.Count(m => m.BusId == bus.Id && m.Status == "Active") > input.Capacity) error = "err.bus_below_riders";
            if (error is not null) return Fail(error);
            if (bus is null) { bus = new Bus { TripId = tripId }; db.Buses.Add(bus); }
            bus.Name = input.Name.Trim(); bus.PlateNumber = string.IsNullOrWhiteSpace(input.PlateNumber) ? null : input.PlateNumber.Trim(); bus.Capacity = input.Capacity;
            bus.DriverName = string.IsNullOrWhiteSpace(input.DriverName) ? null : input.DriverName.Trim(); bus.DriverPhone = phone;
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // POST api/Agency/Trips/{id}/Buses/{busId}/Delete   (its riders go back to "no bus")
        [HttpPost("Trips/{id:int}/Buses/{busId:int}/Delete")]
        public async Task<IActionResult> DeleteBus(int id, int busId)
        {
            var t = await MyTripAsync(id, full: true);
            var bus = t?.Buses.FirstOrDefault(b => b.Id == busId);
            if (bus is null) return NotFound();
            foreach (var m in t!.Members.Where(m => m.BusId == busId)) m.BusId = null;
            db.Buses.Remove(bus);
            await db.SaveChangesAsync();
            return Done("msg.deleted");
        }

        // POST api/Agency/Trips/{id}/Members/{memberId}/Bus   body: { busId }   (null = no bus) — within the bus's seats
        [HttpPost("Trips/{id:int}/Members/{memberId:int}/Bus")]
        public async Task<IActionResult> AssignBus(int id, int memberId, [FromBody] BusAssignRequest r)
        {
            var t = await MyTripAsync(id, full: true);
            var m = t?.Members.FirstOrDefault(x => x.Id == memberId && x.Status == "Active");
            if (m is null) return NotFound();
            if (r.BusId is int b)
            {
                var bus = t!.Buses.FirstOrDefault(x => x.Id == b);
                if (bus is null) return NotFound();
                if (m.BusId != b && t.Members.Count(x => x.BusId == b && x.Status == "Active") >= bus.Capacity) return Fail("err.bus_full");
            }
            m.BusId = r.BusId;
            await db.SaveChangesAsync();
            return Done();
        }

        // POST api/Agency/Trips/{id}/Members/AutoAssign   → seats every rider without a bus, bus by bus
        [HttpPost("Trips/{id:int}/Members/AutoAssign")]
        public async Task<IActionResult> AutoAssign(int id)
        {
            var t = await MyTripAsync(id, full: true);
            if (t is null) return NotFound();
            var waiting = new Queue<TripMember>(t.Members.Where(m => m.Status == "Active" && m.BusId == null).OrderBy(m => m.JoinedAt));
            foreach (var bus in t.Buses.OrderBy(b => b.Name))
            {
                int free = bus.Capacity - t.Members.Count(m => m.BusId == bus.Id && m.Status == "Active");
                while (free-- > 0 && waiting.Count > 0) waiting.Dequeue().BusId = bus.Id;
            }
            await db.SaveChangesAsync();
            return Ok(new { message = waiting.Count == 0 ? "msg.all_seated" : "err.not_enough_seats", waiting = waiting.Count });
        }

        // POST api/Agency/Trips/{id}/Members/{memberId}/Remove
        [HttpPost("Trips/{id:int}/Members/{memberId:int}/Remove")]
        public async Task<IActionResult> RemoveMember(int id, int memberId)
        {
            var t = await MyTripAsync(id, full: true);
            var m = t?.Members.FirstOrDefault(x => x.Id == memberId);
            if (m is null) return NotFound();
            m.Status = "Removed"; m.BusId = null; m.RoomNumber = null;
            await db.SaveChangesAsync();
            await GuestAccess.RevokeAllAsync(db, m.Id); // a removed guest's phone and links stop at once
            return Done("msg.member_removed");
        }

        // GET api/Agency/Trips/{id}/Riders.csv   → the riders per bus (opens in Excel)
        [HttpGet("Trips/{id:int}/Riders.csv"), Produces("text/csv")]
        public async Task<IActionResult> RidersCsv(int id)
        {
            var t = await MyTripAsync(id, full: true);
            if (t is null) return NotFound();
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", T["csv.bus"], T["csv.plate"], T["csv.name"], T["csv.username"], T["field.room"], T["csv.joined"]));
            foreach (var m in t.Members.Where(m => m.Status == "Active").OrderBy(m => t.Buses.FirstOrDefault(b => b.Id == m.BusId)?.Name ?? "\uffff").ThenBy(m => m.Name))
            {
                var bus = t.Buses.FirstOrDefault(b => b.Id == m.BusId);
                sb.AppendLine(string.Join(",", Csv.Cell(bus?.Name ?? T["agency.no_bus"]), Csv.Cell(bus?.PlateNumber), Csv.Cell(m.Name), Csv.Cell(m.User?.UserName ?? T["guest.badge"]), Csv.Cell(m.RoomNumber), m.JoinedAt.ToString("yyyy-MM-dd")));
            }
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"riders-{t.Id}.csv");
        }

        // GET api/Agency/Trips/{id}/Qr.png   → the QR code of the campaign's public link
        [HttpGet("Trips/{id:int}/Qr.png"), Produces("image/png")]
        public async Task<IActionResult> Qr(int id)
        {
            var t = await MyTripAsync(id);
            if (t is null) return NotFound();
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(PublicUrl(t.PublicId), QRCodeGenerator.ECCLevel.M);
            return File(new PngByteQRCode(data).GetGraphic(10), "image/png");
        }
    }

    public static class Csv
    {
        /// <summary>A CSV cell, quoted, with spreadsheet formulas neutralised.</summary>
        public static string Cell(string? v)
        {
            string s = v ?? "";
            if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
