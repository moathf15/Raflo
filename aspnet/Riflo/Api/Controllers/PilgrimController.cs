using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Core;
using Riflo.Core.Planning;
using Riflo.Models;

namespace Riflo.Api.Controllers
{
    public sealed record StopRequest(int Day, int Position, string? Op, int? ToDay);
    public sealed record AddStopRequest(string? PlaceId, int? Day);
    public sealed record GuestKeyRequest(string? Key);

    /// <summary>The new-plan form: the filled form and the campaigns the pilgrim has joined.</summary>
    public sealed class NewPlanForm
    {
        public required PlanInput Input { get; init; }
        public required List<AgencyTrip> Campaigns { get; init; }
    }

    // The pilgrim (a person): campaigns joined with a code, and their own plans
    // URL: api/Pilgrim
    // The plan endpoints also serve a guest (no account): their plans belong to their rider in the one trip they joined.
    [Route("api/[controller]"), Authorize(Roles = Roles.Pilgrim + "," + Roles.Guest)]
    public class PilgrimController(ApplicationDbContext db, CatalogueService catalogue, PlanService plans) : ApiBase
    {
        private bool IsGuest => User.IsInRole(Roles.Guest);
        private int GuestMemberId => int.Parse(User.FindFirst(GuestAccess.MemberClaim)?.Value ?? "0");
        private int GuestTripId => int.Parse(User.FindFirst(GuestAccess.TripClaim)?.Value ?? "0");

        /// <summary>The plans of whoever is asking: the account's, or the guest rider's.</summary>
        private IQueryable<PilgrimPlan> MyPlans(IQueryable<PilgrimPlan> q)
        {
            if (IsGuest) { int member = GuestMemberId; return q.Where(p => p.MemberId == member); }
            int user = UserId; return q.Where(p => p.UserId == user);
        }

        // GET api/Pilgrim/Dashboard
        [HttpGet("Dashboard"), Authorize(Roles = Roles.Pilgrim)]
        public async Task<PilgrimDashboard> Dashboard()
        {
            var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == UserId);
            var memberships = await db.TripMembers.AsNoTracking().Where(m => m.UserId == UserId && m.Status == "Active")
                .Include(m => m.Bus).Include(m => m.Trip!).ThenInclude(t => t.Agency)
                .Include(m => m.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.Places)
                .Include(m => m.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.CustomPlaces)
                .Include(m => m.Trip!).ThenInclude(t => t.Notices.OrderByDescending(n => n.CreatedAt).Take(5))
                .AsSplitQuery().OrderByDescending(m => m.Trip!.StartDate).ToListAsync();
            foreach (var m in memberships) m.Trip!.JoinCode = null;
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
            var ids = memberships.Select(m => m.Id).ToList();
            var boarded = (await db.BoardingChecks.AsNoTracking().Where(b => ids.Contains(b.MemberId) && b.CheckDate == today).Select(b => new { b.MemberId, b.Leg }).ToListAsync())
                .GroupBy(b => b.MemberId).ToDictionary(g => g.Key, g => g.Select(x => x.Leg).ToList());
            var myPlans = await db.PilgrimPlans.AsNoTracking().Where(p => p.UserId == UserId).OrderByDescending(p => p.UpdatedAt).ToListAsync();
            return new PilgrimDashboard { User = user, Memberships = memberships, BoardedToday = boarded, Plans = myPlans, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id) };
        }

        // GET api/Pilgrim/Guest   (guest key)   → the guest's one trip: bus, room, hotel, notices, programme, and their plans
        [HttpGet("Guest"), Authorize(Roles = Roles.Guest)]
        public async Task<PilgrimDashboard> Guest()
        {
            int memberId = GuestMemberId;
            var m = await db.TripMembers.AsNoTracking().Where(x => x.Id == memberId)
                .Include(x => x.Bus).Include(x => x.Trip!).ThenInclude(t => t.Agency)
                .Include(x => x.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.Places)
                .Include(x => x.Trip!).ThenInclude(t => t.Events).ThenInclude(e => e.CustomPlaces)
                .Include(x => x.Trip!).ThenInclude(t => t.Notices.OrderByDescending(n => n.CreatedAt).Take(5))
                .AsSplitQuery().FirstAsync();
            m.Trip!.JoinCode = null;
            var today = GuestAccess.Today;
            var legs = await db.BoardingChecks.AsNoTracking().Where(b => b.MemberId == memberId && b.CheckDate == today).Select(b => b.Leg).ToListAsync();
            var myPlans = await db.PilgrimPlans.AsNoTracking().Where(p => p.MemberId == memberId).OrderByDescending(p => p.UpdatedAt).ToListAsync();
            return new PilgrimDashboard
            {
                User = new User { DisplayName = m.GuestName! }, Memberships = new() { m }, IsGuest = true, GuestUntil = GuestAccess.LastDay(m.Trip),
                BoardedToday = legs.Count == 0 ? new() : new() { [memberId] = legs }, Plans = myPlans, Places = (await catalogue.AllAsync()).ToDictionary(p => p.Id)
            };
        }

        // POST api/Pilgrim/ClaimGuest   body: { key }   (pilgrim account)
        // A guest made an account (or signed in) on the same phone: their rider and plans move to the account,
        // and the guest key stops. Answers { data: tripId } or 404 when the key no longer opens anything.
        [HttpPost("ClaimGuest"), Authorize(Roles = Roles.Pilgrim)]
        public async Task<IActionResult> ClaimGuest([FromBody] GuestKeyRequest r)
        {
            var found = await GuestAccess.FindAsync(db, r.Key);
            if (found is null) return NotFound();
            var guest = await db.TripMembers.FirstAsync(x => x.Id == found.Id);
            var mine = await db.TripMembers.FirstOrDefaultAsync(x => x.TripId == guest.TripId && x.UserId == UserId);
            // one unit: the rider, the plans and the keys move together (retried as a whole if the connection drops)
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                if (mine is null)
                {
                    guest.UserId = UserId; guest.GuestName = null;
                }
                else
                {
                    // the account was already on this trip: it keeps its own rider, with the guest's bus and room when it had none
                    mine.Status = "Active"; mine.BusId ??= guest.BusId; mine.RoomNumber ??= guest.RoomNumber;
                    guest.Status = "Removed"; guest.BusId = null; guest.RoomNumber = null;
                }
                await db.SaveChangesAsync();
                await db.PilgrimPlans.Where(p => p.MemberId == guest.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, (int?)UserId).SetProperty(p => p.MemberId, (int?)null));
                await GuestAccess.RevokeAllAsync(db, guest.Id);
                await tx.CommitAsync();
            });
            return Done("msg.guest_claimed", guest.TripId);
        }

        // POST api/Pilgrim/Join   body: { code }   (the same code as on the campaign page)
        [HttpPost("Join"), Authorize(Roles = Roles.Pilgrim), EnableRateLimiting("auth")]
        public async Task<IActionResult> Join([FromBody] CodeRequest r)
        {
            string c = Codes.NormalizeJoinCode(r.Code);
            var trip = c.Length == 0 ? null : await db.AgencyTrips.Include(t => t.Agency).FirstOrDefaultAsync(t => t.JoinCode == c && t.Agency!.LicenseStatus == LicenseStatuses.Verified);
            if (trip is null) return Fail("err.bad_code");
            await AddMemberAsync(db, trip, UserId);
            return Done("msg.joined");
        }

        public static async Task AddMemberAsync(ApplicationDbContext db, AgencyTrip trip, int userId)
        {
            var existing = await db.TripMembers.FirstOrDefaultAsync(m => m.TripId == trip.Id && m.UserId == userId);
            if (existing is null) db.TripMembers.Add(new TripMember { TripId = trip.Id, UserId = userId });
            else if (existing.Status != "Active") { existing.Status = "Active"; existing.BusId = null; existing.JoinedAt = DateTime.UtcNow; }
            else return;
            Stats.Count(db, trip.Id, "joined");
            await db.SaveChangesAsync();
        }

        // POST api/Pilgrim/Leave/{tripId}
        [HttpPost("Leave/{tripId:int}"), Authorize(Roles = Roles.Pilgrim)]
        public async Task<IActionResult> Leave(int tripId)
        {
            var m = await db.TripMembers.FirstOrDefaultAsync(x => x.TripId == tripId && x.UserId == UserId && x.Status == "Active");
            if (m is null) return NotFound();
            m.Status = "Removed"; m.BusId = null;
            await db.SaveChangesAsync();
            return Done("msg.left");
        }

        // GET api/Pilgrim/Plans/New?trip=5
        [HttpGet("Plans/New")]
        public async Task<NewPlanForm> NewPlan([FromQuery] int? trip)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
            var input = new PlanInput { StartDate = today, EndDate = today.AddDays(2) };
            var campaign = trip is int id ? await MyCampaignAsync(id) : null;
            if (campaign is not null) { input.AgencyTripId = campaign.Id; input.StartDate = campaign.StartDate; input.EndDate = campaign.EndDate; input.Title = campaign.Title; }
            return new NewPlanForm { Input = input, Campaigns = await MyCampaignsAsync() };
        }

        // POST api/Pilgrim/Plans   body: PlanInput   → { data: id }
        [HttpPost("Plans")]
        public async Task<IActionResult> CreatePlan([FromBody] PlanInput input)
        {
            var errors = new Dictionary<string, string>();
            var campaign = input.AgencyTripId is int id ? await MyCampaignAsync(id) : null;
            if (input.AgencyTripId is not null && campaign is null) errors[nameof(input.AgencyTripId)] = "err.not_member";
            if (input.EndDate < input.StartDate || input.EndDate.DayNumber - input.StartDate.DayNumber >= Planner.MaxDays) errors[nameof(input.EndDate)] = "err.plan_dates";
            var interests = (input.Interests ?? new()).Where(Categories.All.Contains).Distinct().ToList();
            if (interests.Count == 0) errors[nameof(input.Interests)] = "err.interests";
            if (input.Travellers is < 1 or > 20) errors[nameof(input.Travellers)] = "err.travellers";
            int? rs = Minutes(input.RawdahStart), re = Minutes(input.RawdahEnd);
            bool rawdah = input.RawdahDate is not null && rs is not null && re is not null;
            if (rawdah && (re <= rs || input.RawdahDate < input.StartDate || input.RawdahDate > input.EndDate)) errors[nameof(input.RawdahDate)] = "err.rawdah";
            if (errors.Count > 0) return FormErrors(errors);
            string title = (input.Title ?? "").Trim();
            var plan = new PilgrimPlan
            {
                UserId = IsGuest ? null : UserId, MemberId = IsGuest ? GuestMemberId : null, AgencyTripId = campaign?.Id, Title = title.Length == 0 ? T["plan.default_title"] : title[..Math.Min(120, title.Length)],
                StartDate = input.StartDate, EndDate = input.EndDate, Travellers = input.Travellers, Interests = string.Join(",", interests), RelaxedPace = input.RelaxedPace,
                Transport = input.Transport is "walk" or "taxi" ? input.Transport : "auto", StartAfterFajr = input.StartAfterFajr,
                RestAfterDhuhr = input.RestAfterDhuhr is >= 30 and <= 240 ? input.RestAfterDhuhr : null,
                FirstDayStart = Minutes(input.FirstDayStart), LastDayEnd = Minutes(input.LastDayEnd),
                StartLat = campaign?.HotelLat, StartLng = campaign?.HotelLng, StartLabel = campaign?.HotelName,
                RawdahDate = rawdah ? input.RawdahDate : null, RawdahStart = rawdah ? rs : null, RawdahEnd = rawdah ? re : null
            };
            db.PilgrimPlans.Add(plan);
            await db.SaveChangesAsync();
            await plans.GenerateAsync(plan);
            if (campaign is not null) { Stats.Count(db, campaign.Id, "plan_created"); await db.SaveChangesAsync(); }
            return Done(null, plan.Id);
        }

        // GET api/Pilgrim/Plans/{id}   → the plan laid out day by day
        [HttpGet("Plans/{id:int}")]
        public async Task<IActionResult> Plan(int id)
        {
            var plan = await MyPlans(db.PilgrimPlans.AsNoTracking().Include(p => p.Stops)).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return NotFound();
            var (prefs, days, byId, unscheduled) = await plans.LayoutAsync(plan);
            return Ok(new PlanPage { Plan = plan, Prefs = prefs, Days = days, ById = byId, Unscheduled = unscheduled });
        }

        // POST api/Pilgrim/Plans/{id}/Regenerate
        [HttpPost("Plans/{id:int}/Regenerate")]
        public async Task<IActionResult> Regenerate(int id)
        {
            var plan = await MyPlans(db.PilgrimPlans).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return NotFound();
            await plans.GenerateAsync(plan);
            return Done("msg.plan_regenerated");
        }

        // POST api/Pilgrim/Plans/{id}/Stop   body: { day, position, op: remove | up | down | move, toDay }
        [HttpPost("Plans/{id:int}/Stop")]
        public async Task<IActionResult> EditStop(int id, [FromBody] StopRequest r)
        {
            var plan = await MyPlans(db.PilgrimPlans.Include(p => p.Stops)).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return NotFound();
            int dayCount = Planner.TripDates(plan.StartDate, plan.EndDate).Count;
            var lists = Enumerable.Range(0, dayCount).Select(d => plan.Stops.Where(s => s.DayIndex == d).OrderBy(s => s.Position).Select(s => s.PlaceId).ToList()).ToList();
            int day = r.Day, position = r.Position;
            if (day < 0 || day >= dayCount || position < 0 || position >= lists[day].Count) return Done();
            string placeId = lists[day][position];
            switch (r.Op)
            {
                case "remove": lists[day].RemoveAt(position); break;
                case "up" when position > 0: (lists[day][position - 1], lists[day][position]) = (lists[day][position], lists[day][position - 1]); break;
                case "down" when position < lists[day].Count - 1: (lists[day][position + 1], lists[day][position]) = (lists[day][position], lists[day][position + 1]); break;
                case "move" when r.ToDay is int td && td >= 0 && td < dayCount && td != day: lists[day].RemoveAt(position); lists[td].Add(placeId); break;
            }
            await SaveStopsAsync(plan, lists);
            return Done();
        }

        // POST api/Pilgrim/Plans/{id}/Add   body: { placeId, day }   → the day where it fits best (or the day asked)
        [HttpPost("Plans/{id:int}/Add")]
        public async Task<IActionResult> AddStop(int id, [FromBody] AddStopRequest r)
        {
            var plan = await MyPlans(db.PilgrimPlans.Include(p => p.Stops)).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return NotFound();
            var (prefs, days, byId, _) = await plans.LayoutAsync(plan);
            if (r.PlaceId is null || !byId.TryGetValue(r.PlaceId, out var place) || place.Status != "published") return Fail("err.no_room");
            var dates = days.Select(d => d.Date).ToList();
            var lists = days.Select((d, i) => (IReadOnlyList<string>)plan.Stops.Where(s => s.DayIndex == i).OrderBy(s => s.Position).Select(s => s.PlaceId).ToList()).ToList();
            (int DayIndex, List<string> PlaceIds)? fit = null;
            if (r.Day is int di && di >= 0 && di < dates.Count && Planner.BestInsertion(place, lists[di], dates[di], byId, prefs, PlanService.Prayers(dates[di])) is { } f) fit = (di, f.PlaceIds);
            fit ??= Planner.SuggestDay(place, lists, dates, byId, prefs, PlanService.Prayers);
            if (fit is null) return Fail("err.no_room");
            var next = lists.Select(l => l.ToList()).ToList();
            next[fit.Value.DayIndex] = fit.Value.PlaceIds;
            await SaveStopsAsync(plan, next);
            return Done("msg.place_added");
        }

        // POST api/Pilgrim/Plans/{id}/Delete
        [HttpPost("Plans/{id:int}/Delete")]
        public async Task<IActionResult> DeletePlan(int id)
        {
            var plan = await MyPlans(db.PilgrimPlans).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return NotFound();
            db.PilgrimPlans.Remove(plan);
            await db.SaveChangesAsync();
            return Done("msg.plan_deleted");
        }

        private async Task SaveStopsAsync(PilgrimPlan plan, List<List<string>> lists)
        {
            db.PlanStops.RemoveRange(plan.Stops);
            await db.SaveChangesAsync();
            for (int d = 0; d < lists.Count; d++)
                for (int i = 0; i < lists[d].Count; i++)
                    db.PlanStops.Add(new PlanStop { PlanId = plan.Id, DayIndex = d, Position = i, PlaceId = lists[d][i] });
            plan.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        private Task<AgencyTrip?> MyCampaignAsync(int tripId)
        {
            if (IsGuest) return tripId == GuestTripId ? db.AgencyTrips.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tripId) : Task.FromResult<AgencyTrip?>(null);
            int user = UserId;
            return db.AgencyTrips.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tripId && t.Members.Any(m => m.UserId == user && m.Status == "Active"));
        }

        private async Task<List<AgencyTrip>> MyCampaignsAsync()
        {
            int user = UserId, guestTrip = IsGuest ? GuestTripId : 0;
            var list = IsGuest ? await db.AgencyTrips.AsNoTracking().Where(t => t.Id == guestTrip).ToListAsync()
                : await db.TripMembers.AsNoTracking().Where(m => m.UserId == user && m.Status == "Active").Select(m => m.Trip!).ToListAsync();
            foreach (var t in list) t.JoinCode = null;
            return list;
        }
    }
}
