using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Riflo.Core;
using Riflo.Web.Data;
using Riflo.Web.Models;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

[Authorize(Roles = Roles.Admin), Route("admin")]
public class AdminController(RifloDb db, CatalogueService catalogue) : BaseController
{
    [HttpGet("")]
    public async Task<IActionResult> Index()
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
        return View(m);
    }

    [HttpGet("users")]
    public async Task<IActionResult> Users(string? q, string? role)
    {
        var users = db.Users.AsNoTracking().Include(u => u.Agency).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) users = users.Where(u => u.UserName.Contains(q) || u.DisplayName.Contains(q));
        if (role is Roles.Admin or Roles.Agency or Roles.Pilgrim) users = users.Where(u => u.Role == role);
        ViewData["q"] = q; ViewData["role"] = role;
        return View(await users.OrderByDescending(u => u.CreatedAt).Take(500).ToListAsync());
    }

    [HttpPost("users/{id:int}/active")]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var u = await db.Users.FindAsync(id);
        if (u is null) return NotFound();
        if (u.Id == UserId) { Flash("err.self", "danger"); return RedirectToAction(nameof(Users)); }
        u.IsActive = active;
        await db.SaveChangesAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Users));
    }

    [HttpGet("agencies")]
    public async Task<IActionResult> Agencies(string? status)
    {
        var q = db.Agencies.AsNoTracking().Include(a => a.Owner).Include(a => a.Trips).AsQueryable();
        if (status is LicenseStatuses.Pending or LicenseStatuses.Verified or LicenseStatuses.Rejected) q = q.Where(a => a.LicenseStatus == status);
        var list = await q.OrderBy(a => a.LicenseStatus == LicenseStatuses.Pending ? 0 : 1).ThenByDescending(a => a.CreatedAt).ToListAsync();
        var numbers = list.Select(a => a.LicenseNumber).ToList();
        ViewData["Registry"] = await db.LicensedCompanies.AsNoTracking().Where(c => numbers.Contains(c.LicenseNumber)).ToDictionaryAsync(c => c.LicenseNumber);
        ViewData["status"] = status;
        return View(list);
    }

    /// <summary>The admin's decision on a licence after checking it (in the registry or with the Ministry).</summary>
    [HttpPost("agencies/{id:int}/license")]
    public async Task<IActionResult> SetLicense(int id, string status)
    {
        var a = await db.Agencies.FindAsync(id);
        if (a is null || status is not (LicenseStatuses.Pending or LicenseStatuses.Verified or LicenseStatuses.Rejected)) return NotFound();
        a.LicenseStatus = status; a.LicenseCheckedAt = DateTime.UtcNow; a.VerifiedByUserId = status == LicenseStatuses.Verified ? UserId : null;
        await db.SaveChangesAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Agencies));
    }

    [HttpGet("licenses")]
    public async Task<IActionResult> Licenses(string? q)
    {
        var list = db.LicensedCompanies.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) list = list.Where(c => c.LicenseNumber.Contains(q) || c.NameAr.Contains(q) || (c.NameEn != null && c.NameEn.Contains(q)));
        ViewData["q"] = q;
        return View(await list.OrderBy(c => c.NameAr).Take(1000).ToListAsync());
    }

    [HttpPost("licenses")]
    public async Task<IActionResult> AddLicense(string licenseNumber, string nameAr, string? nameEn, string kind, string? source)
    {
        var n = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(licenseNumber));
        if (n.Length is < 3 or > 40 || string.IsNullOrWhiteSpace(nameAr) || nameAr.Length > 150 || kind is not ("umrah" or "hajj" or "foreign_agent")) { Flash("err.license_fields", "danger"); return RedirectToAction(nameof(Licenses)); }
        if (await db.LicensedCompanies.AnyAsync(c => c.LicenseNumber == n)) { Flash("err.license_exists", "danger"); return RedirectToAction(nameof(Licenses)); }
        db.LicensedCompanies.Add(new LicensedCompany { LicenseNumber = n, NameAr = nameAr.Trim(), NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(), Kind = kind, Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim()[..Math.Min(300, source.Trim().Length)] });
        await db.SaveChangesAsync();
        await PromotePendingAsync();
        Flash("msg.saved");
        return RedirectToAction(nameof(Licenses));
    }

    /// <summary>
    /// Imports licensed companies from CSV: license_number,name_ar,name_en,kind,source (header row optional).
    /// Existing numbers are skipped. Pending agencies whose number is now in the registry become verified.
    /// </summary>
    [HttpPost("licenses/import"), RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> ImportLicenses(IFormFile? file)
    {
        if (file is null || file.Length == 0) { Flash("err.file", "danger"); return RedirectToAction(nameof(Licenses)); }
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
        var existing = (await db.LicensedCompanies.Select(c => c.LicenseNumber).ToListAsync()).ToHashSet();
        int added = 0, skipped = 0;
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            var cells = CsvParse(line);
            if (cells.Count < 2) { skipped++; continue; }
            var n = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(cells[0]));
            var kind = cells.Count > 3 && cells[3] is "umrah" or "hajj" or "foreign_agent" ? cells[3] : "umrah";
            if (n.Length is < 3 or > 40 || !n.Any(char.IsDigit) || string.IsNullOrWhiteSpace(cells[1]) || existing.Contains(n)) { skipped++; continue; }
            db.LicensedCompanies.Add(new LicensedCompany
            {
                LicenseNumber = n, NameAr = cells[1].Trim()[..Math.Min(150, cells[1].Trim().Length)],
                NameEn = cells.Count > 2 && !string.IsNullOrWhiteSpace(cells[2]) ? cells[2].Trim()[..Math.Min(150, cells[2].Trim().Length)] : null, Kind = kind,
                Source = cells.Count > 4 && !string.IsNullOrWhiteSpace(cells[4]) ? cells[4].Trim()[..Math.Min(300, cells[4].Trim().Length)] : null
            });
            existing.Add(n);
            added++;
        }
        await db.SaveChangesAsync();
        await PromotePendingAsync();
        TempData["flashText"] = T.F("msg.imported", added, skipped);
        return RedirectToAction(nameof(Licenses));
    }

    [HttpPost("licenses/{id:int}/delete")]
    public async Task<IActionResult> DeleteLicense(int id)
    {
        var c = await db.LicensedCompanies.FindAsync(id);
        if (c is not null) { db.LicensedCompanies.Remove(c); await db.SaveChangesAsync(); Flash("msg.deleted"); }
        return RedirectToAction(nameof(Licenses));
    }

    private async Task PromotePendingAsync()
    {
        var numbers = await db.LicensedCompanies.Select(c => c.LicenseNumber).ToListAsync();
        var pending = await db.Agencies.Where(a => a.LicenseStatus == LicenseStatuses.Pending && numbers.Contains(a.LicenseNumber)).ToListAsync();
        foreach (var a in pending) { a.LicenseStatus = LicenseStatuses.Verified; a.LicenseCheckedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
    }

    /// <summary>Campaigns and their join codes: the admin makes each code from the organization's name, with a welcome message.</summary>
    [HttpGet("codes")]
    public async Task<IActionResult> Codes()
    {
        var trips = await db.AgencyTrips.AsNoTracking().Include(t => t.Agency).OrderBy(t => t.JoinCode == null ? 0 : 1).ThenByDescending(t => t.StartDate).ToListAsync();
        var suggestions = new Dictionary<int, string>();
        var taken = trips.Where(t => t.JoinCode != null).Select(t => t.JoinCode!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in trips.Where(t => t.JoinCode == null))
        {
            for (int i = 0; i < 50; i++)
            {
                var s = Services.Codes.NormalizeJoinCode(Services.Codes.SuggestJoinCode(t.Agency!.NameAr, t.Agency.NameEn, t.StartDate, i));
                if (taken.Add(s)) { suggestions[t.Id] = s; break; }
            }
        }
        ViewData["Suggestions"] = suggestions;
        return View(trips);
    }

    [HttpPost("codes/{tripId:int}")]
    public async Task<IActionResult> SaveCode(int tripId, string code, string? welcomeMessage, bool clear = false)
    {
        var t = await db.AgencyTrips.Include(x => x.Agency).FirstOrDefaultAsync(x => x.Id == tripId);
        if (t is null) return NotFound();
        if (clear) { t.JoinCode = null; await db.SaveChangesAsync(); Flash("msg.code_cleared"); return RedirectToAction(nameof(Codes)); }
        if (t.Agency!.LicenseStatus != LicenseStatuses.Verified) { Flash("err.agency_not_verified", "danger"); return RedirectToAction(nameof(Codes)); }
        var c = Services.Codes.NormalizeJoinCode(code);
        if (!Services.Codes.ValidJoinCode(c)) { Flash("err.code_format", "danger"); return RedirectToAction(nameof(Codes)); }
        if (await db.AgencyTrips.AnyAsync(x => x.JoinCode == c && x.Id != tripId)) { Flash("err.code_taken", "danger"); return RedirectToAction(nameof(Codes)); }
        if ((welcomeMessage ?? "").Length > 500) { Flash("err.welcome_long", "danger"); return RedirectToAction(nameof(Codes)); }
        t.JoinCode = c;
        t.WelcomeMessage = string.IsNullOrWhiteSpace(welcomeMessage) ? null : welcomeMessage.Trim();
        t.CodeCreatedByUserId = UserId; t.CodeCreatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Flash("msg.code_saved");
        return RedirectToAction(nameof(Codes));
    }

    [HttpGet("places")]
    public async Task<IActionResult> Places(string? status) => View(await db.Places.AsNoTracking().Where(p => status == null || p.Status == status).OrderBy(p => p.Status).ThenBy(p => p.NameAr).ToListAsync());

    [HttpGet("places/{id}")]
    public async Task<IActionResult> EditPlace(string id)
    {
        var p = await db.Places.Include(x => x.Translations).FirstOrDefaultAsync(x => x.Id == id);
        return p is null ? NotFound() : View(p);
    }

    [HttpPost("places/{id}")]
    public async Task<IActionResult> EditPlace(string id, string nameAr, string summaryAr, string status, int visitMinutes, decimal? costPerPerson, string? openingHoursText, string? open, string? close, string? etiquette, string bestTime)
    {
        var p = await db.Places.Include(x => x.Translations).FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        int? o = Minutes(open), c = close == "24:00" ? 1440 : Minutes(close);
        if (string.IsNullOrWhiteSpace(nameAr) || status is not ("draft" or "review" or "published" or "hidden") || visitMinutes is < 5 or > 600 || bestTime is not ("morning" or "afternoon" or "evening" or "any")
            || (o is null) != (c is null) || (o is not null && c <= o))
        { Flash("err.place_fields", "danger"); return RedirectToAction(nameof(EditPlace), new { id }); }
        p.NameAr = nameAr.Trim(); p.SummaryAr = (summaryAr ?? "").Trim(); p.VisitMinutes = visitMinutes; p.CostPerPerson = costPerPerson;
        p.OpeningHoursText = string.IsNullOrWhiteSpace(openingHoursText) ? null : openingHoursText.Trim(); p.Etiquette = string.IsNullOrWhiteSpace(etiquette) ? null : etiquette.Trim();
        p.BestTime = bestTime;
        if (o != p.OpenMinute || c != p.CloseMinute) { p.OpenMinute = o; p.CloseMinute = c; p.HoursByDay = null; p.ClosedWeekdays = null; }
        // Publishing needs the same completeness the import checks.
        if (status == "published")
        {
            var problems = Riflo.Core.Content.MadinahImporter.PublishProblems(CatalogueService.ToPlace(p), PlanService.Madinah);
            if (problems.Count > 0) { TempData["flashText"] = T["err.cannot_publish"] + " " + string.Join(", ", problems.Select(x => T["missing." + x])); TempData["flashKind"] = "danger"; return RedirectToAction(nameof(EditPlace), new { id }); }
        }
        p.Status = status; p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        catalogue.Invalidate();
        Flash("msg.saved");
        return RedirectToAction(nameof(Places));
    }

    [HttpGet("export/{what}.csv")]
    public async Task<IActionResult> Export(string what)
    {
        var sb = new StringBuilder();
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
                var stats = await Stats.ForTripsAsync(db, trips.Select(t => t.Id).ToList());
                foreach (var t in trips)
                    sb.AppendLine(string.Join(",", t.Id, Csv.Cell(t.Agency!.NameAr), Csv.Cell(t.Title), t.StartDate.ToString("yyyy-MM-dd"), t.EndDate.ToString("yyyy-MM-dd"), Csv.Cell(t.JoinCode), stats[t.Id].Members, stats[t.Id].Buses, stats[t.Id].Seats));
                break;
            case "places":
                sb.AppendLine("id,name_ar,category,status,lat,lng,visit_minutes,cost,hours,source");
                foreach (var p in await db.Places.AsNoTracking().OrderBy(p => p.Id).ToListAsync())
                    sb.AppendLine(string.Join(",", Csv.Cell(p.Id), Csv.Cell(p.NameAr), p.Category, p.Status, p.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Lng.ToString(System.Globalization.CultureInfo.InvariantCulture), p.VisitMinutes, p.CostPerPerson?.ToString(System.Globalization.CultureInfo.InvariantCulture), Csv.Cell(p.OpeningHoursText), Csv.Cell(p.Source)));
                break;
            default: return NotFound();
        }
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"riflo-{what}.csv");
    }

    private static List<string> CsvParse(string line)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cur.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { cells.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(ch);
        }
        cells.Add(cur.ToString());
        return cells.Select(c => c.Trim().TrimStart('\uFEFF')).ToList();
    }
}
