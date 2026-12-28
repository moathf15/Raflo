using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Web.Data;
using Riflo.Web.Models;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

[Authorize(Roles = Roles.Agency), Route("agency")]
public class AgencyController(RifloDb db, CatalogueService catalogue) : BaseController
{
    private async Task<Agency> MyAgencyAsync() => await db.Agencies.FirstAsync(a => a.OwnerUserId == UserId);

    /// <summary>A trip of this agency only; anything else is "not found".</summary>
    private async Task<AgencyTrip?> MyTripAsync(int id, bool full = false)
    {
        IQueryable<AgencyTrip> q = db.AgencyTrips.Include(t => t.Agency);
        if (full)
            q = q.Include(t => t.Events).ThenInclude(e => e.Places).Include(t => t.Events).ThenInclude(e => e.CustomPlaces)
                .Include(t => t.Buses).Include(t => t.Members).ThenInclude(m => m.User).AsSplitQuery();
        return await q.FirstOrDefaultAsync(t => t.Id == id && t.Agency!.OwnerUserId == UserId);
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var agency = await MyAgencyAsync();
        var trips = await db.AgencyTrips.AsNoTracking().Where(t => t.AgencyId == agency.Id).OrderByDescending(t => t.StartDate).ToListAsync();
        var stats = await Stats.ForTripsAsync(db, trips.Select(t => t.Id).ToList());
        return View(new AgencyDashboard { Agency = agency, Trips = trips.Select(t => (t, stats[t.Id])).ToList() });
    }

    [HttpGet("settings")]
    public async Task<IActionResult> Settings()
    {
        var a = await MyAgencyAsync();
        ViewData["Agency"] = a;
        return View(new AgencySettingsInput { NameAr = a.NameAr, NameEn = a.NameEn, CrNumber = a.CrNumber, GuideWhatsApp = a.GuideWhatsApp, BookingWhatsApp = a.BookingWhatsApp, BookingUrl = a.BookingUrl });
    }

    [HttpPost("settings")]
    public async Task<IActionResult> Settings(AgencySettingsInput input)
    {
        var a = await MyAgencyAsync();
        ViewData["Agency"] = a;
        if (string.IsNullOrWhiteSpace(input.NameAr) || input.NameAr.Trim().Length > 150) ModelState.AddModelError(nameof(input.NameAr), T["err.agency_name"]);
        string? guide = AccountRules.NormalizePhone(input.GuideWhatsApp), booking = AccountRules.NormalizePhone(input.BookingWhatsApp);
        if (!string.IsNullOrWhiteSpace(input.GuideWhatsApp) && guide is null) ModelState.AddModelError(nameof(input.GuideWhatsApp), T["err.phone"]);
        if (!string.IsNullOrWhiteSpace(input.BookingWhatsApp) && booking is null) ModelState.AddModelError(nameof(input.BookingWhatsApp), T["err.phone"]);
        string? url = string.IsNullOrWhiteSpace(input.BookingUrl) ? null : input.BookingUrl.Trim();
        if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && url.Length <= 500)) ModelState.AddModelError(nameof(input.BookingUrl), T["err.url"]);
        if (!ModelState.IsValid) return View(input);
        a.NameAr = input.NameAr.Trim(); a.NameEn = string.IsNullOrWhiteSpace(input.NameEn) ? null : input.NameEn.Trim();
        a.CrNumber = string.IsNullOrWhiteSpace(input.CrNumber) ? null : RegistryLicenseVerifier.ToAsciiDigits(input.CrNumber).Trim();
        a.GuideWhatsApp = guide; a.BookingWhatsApp = booking; a.BookingUrl = url;
        await db.SaveChangesAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("trips/new")]
    public IActionResult NewTrip()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        return View("TripForm", new TripInput { StartDate = today, EndDate = today.AddDays(3), HotelLat = Planner.ProphetsMosque.Lat, HotelLng = Planner.ProphetsMosque.Lng });
    }

    [HttpGet("trips/{id:int}/edit")]
    public async Task<IActionResult> EditTrip(int id)
    {
        var t = await MyTripAsync(id);
        if (t is null) return NotFound();
        return View("TripForm", new TripInput { Id = t.Id, Title = t.Title, HotelName = t.HotelName, HotelLat = t.HotelLat, HotelLng = t.HotelLng, StartDate = t.StartDate, EndDate = t.EndDate });
    }

    [HttpPost("trips/save")]
    public async Task<IActionResult> SaveTrip(TripInput input)
    {
        if (MapLinks.Parse(input.HotelLink) is { } fromLink) { input.HotelLat = fromLink.Lat; input.HotelLng = fromLink.Lng; }
        else if (!string.IsNullOrWhiteSpace(input.HotelLink)) ModelState.AddModelError(nameof(input.HotelLink), T["err.map_link"]);
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 150) ModelState.AddModelError(nameof(input.Title), T["err.title"]);
        if (string.IsNullOrWhiteSpace(input.HotelName) || input.HotelName.Trim().Length > 150) ModelState.AddModelError(nameof(input.HotelName), T["err.hotel"]);
        if (input.HotelLat is not double lat || input.HotelLng is not double lng || Geo.DistanceKm(new LatLng(lat, lng), Planner.ProphetsMosque) > 60) ModelState.AddModelError(nameof(input.HotelLat), T["err.hotel_location"]);
        if (input.EndDate < input.StartDate || input.EndDate.DayNumber - input.StartDate.DayNumber >= Planner.MaxDays) ModelState.AddModelError(nameof(input.EndDate), T["err.plan_dates"]);
        if (!ModelState.IsValid) return View("TripForm", input);
        AgencyTrip trip;
        if (input.Id == 0)
        {
            var agency = await MyAgencyAsync();
            trip = new AgencyTrip { AgencyId = agency.Id, PublicId = Codes.PublicId() };
            db.AgencyTrips.Add(trip);
        }
        else
        {
            var found = await MyTripAsync(input.Id, full: true);
            if (found is null) return NotFound();
            trip = found;
            var outside = trip.Events.Where(e => e.EventDate < input.StartDate || e.EventDate > input.EndDate).ToList();
            if (outside.Count > 0) { ModelState.AddModelError(nameof(input.StartDate), T["err.events_outside"]); return View("TripForm", input); }
        }
        trip.Title = input.Title.Trim(); trip.HotelName = input.HotelName.Trim(); trip.HotelLat = input.HotelLat!.Value; trip.HotelLng = input.HotelLng!.Value;
        trip.StartDate = input.StartDate; trip.EndDate = input.EndDate;
        await db.SaveChangesAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Trip), new { id = trip.Id });
    }

    [HttpPost("trips/{id:int}/delete")]
    public async Task<IActionResult> DeleteTrip(int id)
    {
        var t = await MyTripAsync(id);
        if (t is null) return NotFound();
        // Pilgrims' own plans keep their stops; they just no longer follow this programme.
        await db.PilgrimPlans.Where(p => p.AgencyTripId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.AgencyTripId, (int?)null));
        await db.TripMembers.Where(m => m.TripId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.BusId, (int?)null));
        db.AgencyTrips.Remove(t);
        await db.SaveChangesAsync();
        Flash("msg.deleted");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("trips/{id:int}")]
    public async Task<IActionResult> Trip(int id)
    {
        var t = await MyTripAsync(id, full: true);
        if (t is null) return NotFound();
        var stats = (await Stats.ForTripsAsync(db, new[] { id }))[id];
        return View(new TripDetail
        {
            Trip = t, Stats = stats, Places = await catalogue.PublishedAsync(), PublicUrl = $"{Request.Scheme}://{Request.Host}/t/{t.PublicId}",
            CanPublish = t.Agency!.LicenseStatus == LicenseStatuses.Verified
        });
    }

    [HttpPost("trips/{tripId:int}/events")]
    public async Task<IActionResult> SaveEvent(int tripId, EventInput input)
    {
        var id = tripId;
        var t = await MyTripAsync(id, full: true);
        if (t is null) return NotFound();
        int? start = Minutes(input.Start), end = Minutes(input.End);
        if (input.End == "24:00") end = 1440;
        string? error = null;
        if (input.EventDate < t.StartDate || input.EventDate > t.EndDate) error = "err.event_date";
        else if (start is null || end is null || end <= start) error = "err.event_times";
        else if (!LockedEvent.Types.Contains(input.EventType)) error = "err.event_type";
        else if ((input.Note ?? "").Length > 120) error = "err.note";
        var published = (await catalogue.PublishedAsync()).Select(p => p.Id).ToHashSet();
        var placeIds = input.PlaceIds.Where(published.Contains).Distinct().ToList();
        bool custom = !string.IsNullOrWhiteSpace(input.CustomName);
        if (error is null && custom && (input.CustomName!.Trim().Length > 80 || input.CustomLat is not double cl || input.CustomLng is not double cg || Geo.DistanceKm(new LatLng(cl, cg), Planner.ProphetsMosque) > 60)) error = "err.custom_place";
        var others = t.Events.Where(e => e.Id != input.Id && e.EventDate == input.EventDate);
        if (error is null && others.Any(e => e.StartMinute < end && start < e.EndMinute)) error = "err.event_overlap";
        if (error is not null) { Flash(error, "danger"); return RedirectToAction(nameof(Trip), new { id, tab = "programme" }); }

        LockedEventRow ev;
        if (input.Id == 0) { ev = new LockedEventRow { TripId = id }; db.LockedEvents.Add(ev); }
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
        Flash("msg.saved");
        return RedirectToAction(nameof(Trip), new { id, tab = "programme" });
    }

    [HttpPost("trips/{id:int}/events/{eventId:int}/delete")]
    public async Task<IActionResult> DeleteEvent(int id, int eventId)
    {
        var t = await MyTripAsync(id, full: true);
        var ev = t?.Events.FirstOrDefault(e => e.Id == eventId);
        if (ev is null) return NotFound();
        db.LockedEvents.Remove(ev);
        await db.SaveChangesAsync();
        Flash("msg.deleted");
        return RedirectToAction(nameof(Trip), new { id, tab = "programme" });
    }

    [HttpPost("trips/{id:int}/events/{eventId:int}/custom/{customId:int}/delete")]
    public async Task<IActionResult> DeleteCustomPlace(int id, int eventId, int customId)
    {
        var t = await MyTripAsync(id, full: true);
        var c = t?.Events.FirstOrDefault(e => e.Id == eventId)?.CustomPlaces.FirstOrDefault(x => x.Id == customId);
        if (c is null) return NotFound();
        db.LockedEventCustomPlaces.Remove(c);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Trip), new { id, tab = "programme" });
    }

    [HttpPost("trips/{tripId:int}/buses")]
    public async Task<IActionResult> SaveBus(int tripId, BusInput input)
    {
        var id = tripId;
        var t = await MyTripAsync(id, full: true);
        if (t is null) return NotFound();
        string? error = null;
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 60) error = "err.bus_name";
        else if (input.Capacity is < 1 or > 100) error = "err.bus_capacity";
        else if ((input.PlateNumber ?? "").Length > 20 || (input.DriverName ?? "").Length > 80) error = "err.bus_fields";
        var phone = AccountRules.NormalizePhone(input.DriverPhone);
        if (error is null && !string.IsNullOrWhiteSpace(input.DriverPhone) && phone is null) error = "err.phone";
        Bus? bus = input.Id == 0 ? null : t.Buses.FirstOrDefault(b => b.Id == input.Id);
        if (input.Id != 0 && bus is null) return NotFound();
        if (error is null && bus is not null && t.Members.Count(m => m.BusId == bus.Id && m.Status == "Active") > input.Capacity) error = "err.bus_below_riders";
        if (error is not null) { Flash(error, "danger"); return RedirectToAction(nameof(Trip), new { id, tab = "buses" }); }
        if (bus is null) { bus = new Bus { TripId = id }; db.Buses.Add(bus); }
        bus.Name = input.Name.Trim(); bus.PlateNumber = string.IsNullOrWhiteSpace(input.PlateNumber) ? null : input.PlateNumber.Trim(); bus.Capacity = input.Capacity;
        bus.DriverName = string.IsNullOrWhiteSpace(input.DriverName) ? null : input.DriverName.Trim(); bus.DriverPhone = phone;
        await db.SaveChangesAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Trip), new { id, tab = "buses" });
    }

    [HttpPost("trips/{id:int}/buses/{busId:int}/delete")]
    public async Task<IActionResult> DeleteBus(int id, int busId)
    {
        var t = await MyTripAsync(id, full: true);
        var bus = t?.Buses.FirstOrDefault(b => b.Id == busId);
        if (bus is null) return NotFound();
        foreach (var m in t!.Members.Where(m => m.BusId == busId)) m.BusId = null;
        db.Buses.Remove(bus);
        await db.SaveChangesAsync();
        Flash("msg.deleted");
        return RedirectToAction(nameof(Trip), new { id, tab = "buses" });
    }

    /// <summary>Puts a rider on a bus (or none), within the bus's seats.</summary>
    [HttpPost("trips/{id:int}/members/{memberId:int}/bus")]
    public async Task<IActionResult> AssignBus(int id, int memberId, int? busId)
    {
        var t = await MyTripAsync(id, full: true);
        var m = t?.Members.FirstOrDefault(x => x.Id == memberId && x.Status == "Active");
        if (m is null) return NotFound();
        if (busId is int b)
        {
            var bus = t!.Buses.FirstOrDefault(x => x.Id == b);
            if (bus is null) return NotFound();
            if (m.BusId != b && t.Members.Count(x => x.BusId == b && x.Status == "Active") >= bus.Capacity) { Flash("err.bus_full", "danger"); return RedirectToAction(nameof(Trip), new { id, tab = "riders" }); }
        }
        m.BusId = busId;
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Trip), new { id, tab = "riders" });
    }

    /// <summary>Seats every rider without a bus in the free seats, bus by bus.</summary>
    [HttpPost("trips/{id:int}/members/auto-assign")]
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
        Flash(waiting.Count == 0 ? "msg.all_seated" : "err.not_enough_seats", waiting.Count == 0 ? "success" : "warning");
        return RedirectToAction(nameof(Trip), new { id, tab = "riders" });
    }

    [HttpPost("trips/{id:int}/members/{memberId:int}/remove")]
    public async Task<IActionResult> RemoveMember(int id, int memberId)
    {
        var t = await MyTripAsync(id, full: true);
        var m = t?.Members.FirstOrDefault(x => x.Id == memberId);
        if (m is null) return NotFound();
        m.Status = "Removed"; m.BusId = null;
        await db.SaveChangesAsync();
        Flash("msg.member_removed");
        return RedirectToAction(nameof(Trip), new { id, tab = "riders" });
    }

    /// <summary>The riders list per bus, as CSV (opens in Excel).</summary>
    [HttpGet("trips/{id:int}/riders.csv")]
    public async Task<IActionResult> RidersCsv(int id)
    {
        var t = await MyTripAsync(id, full: true);
        if (t is null) return NotFound();
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", T["csv.bus"], T["csv.plate"], T["csv.name"], T["csv.username"], T["csv.joined"]));
        foreach (var m in t.Members.Where(m => m.Status == "Active").OrderBy(m => t.Buses.FirstOrDefault(b => b.Id == m.BusId)?.Name ?? "\uffff").ThenBy(m => m.User!.DisplayName))
        {
            var bus = t.Buses.FirstOrDefault(b => b.Id == m.BusId);
            sb.AppendLine(string.Join(",", Csv.Cell(bus?.Name ?? T["agency.no_bus"]), Csv.Cell(bus?.PlateNumber), Csv.Cell(m.User!.DisplayName), Csv.Cell(m.User.UserName), m.JoinedAt.ToString("yyyy-MM-dd")));
        }
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"riders-{t.Id}.csv");
    }

    [HttpGet("trips/{id:int}/qr.png")]
    public async Task<IActionResult> Qr(int id)
    {
        var t = await MyTripAsync(id);
        if (t is null) return NotFound();
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode($"{Request.Scheme}://{Request.Host}/t/{t.PublicId}", QRCodeGenerator.ECCLevel.M);
        return File(new PngByteQRCode(data).GetGraphic(10), "image/png");
    }
}

public static class Csv
{
    /// <summary>A CSV cell, quoted, with spreadsheet formulas neutralised.</summary>
    public static string Cell(string? v)
    {
        var s = v ?? "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
