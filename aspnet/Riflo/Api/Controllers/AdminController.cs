using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Models;

namespace Riflo.Api.Controllers
{
    public sealed record ActiveRequest(bool Active);
    public sealed record LicenseStatusRequest(string? Status);
    public sealed record AllowanceRequest(int Allowance);
    public sealed record JoinCodeRequest(string? Code, string? WelcomeMessage, bool Clear);

    public sealed class AdminAgenciesPage
    {
        public required List<Agency> Agencies { get; init; }
        /// <summary>Licence number → the company in the registry, for the agencies listed.</summary>
        public required Dictionary<string, LicensedCompany> Registry { get; init; }
    }

    public sealed record TripCodeRequest(int? AgencyId, string? Note, int? Days, int Count = 1);

    public sealed class AdminTripCodesPage
    {
        public required List<TripCreationCode> Codes { get; init; }
        /// <summary>Campaigns a code can be tied to (id → Arabic name).</summary>
        public required Dictionary<int, string> Agencies { get; init; }
    }

    public sealed class AdminCodesPage
    {
        public required List<AgencyTrip> Trips { get; init; }
        /// <summary>Trip id → a free code made from the organization's name.</summary>
        public required Dictionary<int, string> Suggestions { get; init; }
    }

    // The admin: numbers, users, agencies and their licences, join codes, exports
    // (the licence registry is in api/Licenses and the places in api/Places)
    // URL: api/Admin
    [Route("api/[controller]"), Authorize(Roles = Roles.Admin)]
    public class AdminController(ApplicationDbContext db) : ApiBase
    {
        // GET api/Admin/Stats
        [HttpGet("Stats")]
        public async Task<IActionResult> Stats() => Ok(new
        {
            users = await db.Users.CountAsync(), pilgrims = await db.Users.CountAsync(u => u.Role == Roles.Pilgrim),
            agencies = await db.Agencies.CountAsync(), agenciesPending = await db.Agencies.CountAsync(a => a.LicenseStatus == LicenseStatuses.Pending),
            trips = await db.AgencyTrips.CountAsync(), members = await db.TripMembers.CountAsync(m => m.Status == "Active"),
            buses = await db.Buses.CountAsync(), places = await db.Places.CountAsync(), placesPublished = await db.Places.CountAsync(p => p.Status == "published")
        });

        // GET api/Admin/Dashboard
        [HttpGet("Dashboard")]
        public async Task<AdminDashboard> Dashboard()
        {
            var m = new AdminDashboard
            {
                Users = await db.Users.CountAsync(), Pilgrims = await db.Users.CountAsync(u => u.Role == Roles.Pilgrim), Agencies = await db.Agencies.CountAsync(),
                AgenciesPending = await db.Agencies.CountAsync(a => a.LicenseStatus == LicenseStatuses.Pending), AgenciesVerified = await db.Agencies.CountAsync(a => a.LicenseStatus == LicenseStatuses.Verified),
                Trips = await db.AgencyTrips.CountAsync(), Members = await db.TripMembers.CountAsync(x => x.Status == "Active"), Buses = await db.Buses.CountAsync(),
                Seats = await db.Buses.SumAsync(b => (int?)b.Capacity) ?? 0, Places = await db.Places.CountAsync(), PlacesPublished = await db.Places.CountAsync(p => p.Status == "published"),
                LicensedCompanies = await db.LicensedCompanies.CountAsync(), Plans = await db.PilgrimPlans.CountAsync()
            };
            m.Events = (await db.AgencyTripEvents.GroupBy(e => e.EventType).Select(g => new { g.Key, C = g.Count() }).ToListAsync()).Select(x => (x.Key, x.C)).ToList();
            return m;
        }

        // GET api/Admin/Users?q=&role=
        [HttpGet("Users")]
        public async Task<List<User>> Users([FromQuery] string? q, [FromQuery] string? role)
        {
            var users = db.Users.AsNoTracking().Include(u => u.Agency).AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) users = users.Where(u => u.UserName.Contains(q) || u.DisplayName.Contains(q));
            if (role is Roles.Admin or Roles.Agency or Roles.Pilgrim) users = users.Where(u => u.Role == role);
            return await users.OrderByDescending(u => u.CreatedAt).Take(500).ToListAsync();
        }

        // POST api/Admin/Users/{id}/Active   body: { active }   (a stopped account is signed out everywhere)
        [HttpPost("Users/{id:int}/Active")]
        public async Task<IActionResult> SetActive(int id, [FromBody] ActiveRequest r)
        {
            var u = await db.Users.FindAsync(id);
            if (u is null) return NotFound();
            if (u.Id == UserId) return Fail("err.self");
            u.IsActive = r.Active;
            if (!r.Active) u.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // GET api/Admin/Agencies?status=Pending
        [HttpGet("Agencies")]
        public async Task<AdminAgenciesPage> Agencies([FromQuery] string? status)
        {
            var q = db.Agencies.AsNoTracking().Include(a => a.Owner).Include(a => a.Trips).AsSplitQuery().AsQueryable();
            if (status is LicenseStatuses.Pending or LicenseStatuses.Verified or LicenseStatuses.Rejected) q = q.Where(a => a.LicenseStatus == status);
            var list = await q.OrderBy(a => a.LicenseStatus == LicenseStatuses.Pending ? 0 : 1).ThenByDescending(a => a.CreatedAt).ToListAsync();
            var numbers = list.Select(a => a.LicenseNumber).ToList();
            return new AdminAgenciesPage
            {
                Agencies = list,
                Registry = await db.LicensedCompanies.AsNoTracking().Where(c => numbers.Contains(c.LicenseNumber)).ToDictionaryAsync(c => c.LicenseNumber)
            };
        }

        // POST api/Admin/Agencies/{id}/License   body: { status: Pending | Verified | Rejected }
        [HttpPost("Agencies/{id:int}/License")]
        public async Task<IActionResult> SetLicense(int id, [FromBody] LicenseStatusRequest r)
        {
            var a = await db.Agencies.FindAsync(id);
            if (a is null || r.Status is not (LicenseStatuses.Pending or LicenseStatuses.Verified or LicenseStatuses.Rejected)) return NotFound();
            a.LicenseStatus = r.Status; a.LicenseCheckedAt = DateTime.UtcNow; a.VerifiedByUserId = r.Status == LicenseStatuses.Verified ? UserId : null;
            await db.SaveChangesAsync();
            // once verified, its trips get join codes from its name at once
            await JoinCodes.AssignMissingAsync(db, a, UserId);
            return Done("msg.saved");
        }

        // POST api/Admin/Agencies/{id}/Allowance   body: { allowance }   → trips this campaign may create without a code (0–50)
        [HttpPost("Agencies/{id:int}/Allowance")]
        public async Task<IActionResult> SetAllowance(int id, [FromBody] AllowanceRequest r)
        {
            var a = await db.Agencies.FindAsync(id);
            if (a is null) return NotFound();
            if (r.Allowance is < 0 or > 50) return Fail("err.allowance");
            if (r.Allowance > 0 && a.LicenseStatus != LicenseStatuses.Verified) return Fail("err.agency_not_verified");
            a.TripAllowance = r.Allowance;
            await db.SaveChangesAsync();
            return Done("msg.saved");
        }

        // GET api/Admin/Codes   → every campaign, with a suggested code (from the organization's name) for those without one
        [HttpGet("Codes")]
        public async Task<AdminCodesPage> Codes()
        {
            var trips = await db.AgencyTrips.AsNoTracking().Include(t => t.Agency).OrderBy(t => t.JoinCode == null ? 0 : 1).ThenByDescending(t => t.StartDate).ToListAsync();
            var suggestions = new Dictionary<int, string>();
            var taken = trips.Where(t => t.JoinCode != null).Select(t => t.JoinCode!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var t in trips.Where(t => t.JoinCode == null))
            {
                for (int i = 0; i < 50; i++)
                {
                    string s = Services.Codes.NormalizeJoinCode(Services.Codes.SuggestJoinCode(t.Agency!.NameAr, t.Agency.NameEn, t.StartDate, i));
                    if (taken.Add(s)) { suggestions[t.Id] = s; break; }
                }
            }
            return new AdminCodesPage { Trips = trips, Suggestions = suggestions };
        }

        // POST api/Admin/Codes/{tripId}   body: { code, welcomeMessage, clear }
        [HttpPost("Codes/{tripId:int}")]
        public async Task<IActionResult> SaveCode(int tripId, [FromBody] JoinCodeRequest r)
        {
            var t = await db.AgencyTrips.Include(x => x.Agency).FirstOrDefaultAsync(x => x.Id == tripId);
            if (t is null) return NotFound();
            if (r.Clear) { t.JoinCode = null; await db.SaveChangesAsync(); return Done("msg.code_cleared"); }
            if (t.Agency!.LicenseStatus != LicenseStatuses.Verified) return Fail("err.agency_not_verified");
            string c = Services.Codes.NormalizeJoinCode(r.Code);
            if (!Services.Codes.ValidJoinCode(c)) return Fail("err.code_format");
            if (await db.AgencyTrips.AnyAsync(x => x.JoinCode == c && x.Id != tripId)) return Fail("err.code_taken");
            if ((r.WelcomeMessage ?? "").Length > 500) return Fail("err.welcome_long");
            t.JoinCode = c;
            t.WelcomeMessage = string.IsNullOrWhiteSpace(r.WelcomeMessage) ? null : r.WelcomeMessage.Trim();
            t.CodeCreatedByUserId = UserId; t.CodeCreatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Done("msg.code_saved");
        }

        // GET api/Admin/TripCodes   → every trip-creation code (newest first) and the campaigns a code can be tied to
        [HttpGet("TripCodes")]
        public async Task<AdminTripCodesPage> TripCodes() => new()
        {
            Codes = await db.TripCreationCodes.AsNoTracking().Include(c => c.Agency).Include(c => c.UsedByAgency).Include(c => c.UsedTrip)
                .OrderByDescending(c => c.Id).Take(500).ToListAsync(),
            Agencies = await db.Agencies.AsNoTracking().OrderBy(a => a.NameAr).ToDictionaryAsync(a => a.Id, a => a.NameAr)
        };

        // POST api/Admin/TripCodes   body: { agencyId?, note?, days?, count }   → { message, data: ["RT-XXXX-XXXX", ...] }
        // The codes are returned this once: only their hashes are stored.
        [HttpPost("TripCodes")]
        public async Task<IActionResult> NewTripCodes([FromBody] TripCodeRequest r)
        {
            if (r.Count is < 1 or > 20) return Fail("err.trip_code_count");
            if (r.Days is < 1 or > 365) return Fail("err.trip_code_days");
            if ((r.Note ?? "").Trim().Length > 200) return Fail("err.trip_code_note");
            if (r.AgencyId is int aid && !await db.Agencies.AnyAsync(a => a.Id == aid)) return Fail("err.trip_code_agency");
            var made = new List<string>();
            for (int i = 0; i < r.Count; i++)
            {
                var code = Services.Codes.NewTripCode();
                var norm = Services.Codes.NormalizeTripCode(code)!;
                db.TripCreationCodes.Add(new TripCreationCode
                {
                    CodeHash = Services.Codes.HashTripCode(norm), Hint = norm[^4..], AgencyId = r.AgencyId,
                    Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim(), CreatedByUserId = UserId,
                    ExpiresAt = r.Days is int d ? DateTime.UtcNow.AddDays(d) : null
                });
                made.Add(code);
            }
            await db.SaveChangesAsync();
            return Done("msg.trip_codes_made", made);
        }

        // POST api/Admin/TripCodes/{id}/Revoke   (a used code stays used; its trip is not touched)
        [HttpPost("TripCodes/{id:int}/Revoke")]
        public async Task<IActionResult> RevokeTripCode(int id)
        {
            var n = await db.TripCreationCodes.Where(c => c.Id == id && c.UsedAt == null && c.RevokedAt == null)
                .ExecuteUpdateAsync(x => x.SetProperty(c => c.RevokedAt, DateTime.UtcNow));
            return n == 0 ? Fail("err.trip_code_not_ready") : Done("msg.trip_code_revoked");
        }

        // GET api/Admin/Export/agencies.csv | trips.csv | places.csv
        [HttpGet("Export/{what}.csv"), Produces("text/csv")]
        public async Task<IActionResult> Export(string what)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            switch (what)
            {
                case "agencies":
                    sb.AppendLine("id,name_ar,name_en,license_number,cr_number,status,owner,trips,created");
                    foreach (var a in await db.Agencies.AsNoTracking().Include(a => a.Owner).Include(a => a.Trips).ToListAsync())
                        sb.AppendLine(string.Join(",", a.Id, Csv.Cell(a.NameAr), Csv.Cell(a.NameEn), Csv.Cell(a.LicenseNumber), Csv.Cell(a.CrNumber), a.LicenseStatus, Csv.Cell(a.Owner!.UserName), a.Trips.Count, a.CreatedAt.ToString("yyyy-MM-dd")));
                    break;
                case "trips":
                    sb.AppendLine("id,agency,title,start,end,join_code,members,buses,seats");
                    var trips = await db.AgencyTrips.AsNoTracking().Include(t => t.Agency).ToListAsync();
                    var stats = await Services.Stats.ForTripsAsync(db, trips.Select(t => t.Id).ToList());
                    foreach (var t in trips)
                        sb.AppendLine(string.Join(",", t.Id, Csv.Cell(t.Agency!.NameAr), Csv.Cell(t.Title), t.StartDate.ToString("yyyy-MM-dd"), t.EndDate.ToString("yyyy-MM-dd"), Csv.Cell(t.JoinCode), stats[t.Id].Members, stats[t.Id].Buses, stats[t.Id].Seats));
                    break;
                case "places":
                    sb.AppendLine("id,name_ar,category,status,lat,lng,visit_minutes,cost,hours,source");
                    foreach (var p in await db.Places.AsNoTracking().OrderBy(p => p.Id).ToListAsync())
                        sb.AppendLine(string.Join(",", Csv.Cell(p.Id), Csv.Cell(p.NameAr), p.Category, p.Status, p.Lat.ToString(inv), p.Lng.ToString(inv), p.VisitMinutes, p.CostPerPerson?.ToString(inv), Csv.Cell(p.OpeningHoursText), Csv.Cell(p.Source)));
                    break;
                default: return NotFound();
            }
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"riflo-{what}.csv");
        }
    }
}
