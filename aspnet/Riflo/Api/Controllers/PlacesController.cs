using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;
using Riflo.Core;
using Riflo.Core.Content;
using Riflo.Services;

namespace Riflo.Api.Controllers
{
    public sealed record PlaceEditRequest(string? NameAr, string? SummaryAr, string? Status, int VisitMinutes, decimal? CostPerPerson,
        string? OpeningHoursText, string? Open, string? Close, string? Etiquette, string? BestTime);

    // Places of the city (the catalogue)
    // URL: api/Places
    [Route("api/[controller]")]
    public class PlacesController(ApplicationDbContext db, CatalogueService catalogue) : ApiBase
    {
        // GET api/Places?lang=ur   → the published places in a language
        [HttpGet, AllowAnonymous]
        public async Task<IActionResult> List([FromQuery] string? lang, [FromQuery] string city = "madinah")
        {
            string l = Texts.Normalize(lang);
            var places = await catalogue.PublishedAsync(city);
            return Ok(places.Select(p =>
            {
                var t = p.Text(l);
                return new { p.Id, name = t.Name, summary = t.Summary, p.Category, lat = p.Location.Lat, lng = p.Location.Lng, p.VisitMinutes, p.CostPerPerson, hours = t.Hours, etiquette = t.Etiquette, p.BestTime, p.Sacred, p.Source };
            }));
        }

        // GET api/Places/Catalogue   → every place as the planner sees it (used by the site's pages)
        [HttpGet("Catalogue"), AllowAnonymous]
        public async Task<IReadOnlyList<Place>> Catalogue() => await catalogue.AllAsync();

        // GET api/Places/Rows?status=   (admin)  → the stored rows
        [HttpGet("Rows"), Authorize(Roles = Roles.Admin)]
        public async Task<List<PlaceRow>> Rows([FromQuery] string? status) =>
            await db.Places.AsNoTracking().Where(p => status == null || p.Status == status).OrderBy(p => p.Status).ThenBy(p => p.NameAr).ToListAsync();

        // GET api/Places/Rows/{id}   (admin)
        [HttpGet("Rows/{id}"), Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Row(string id)
        {
            var p = await db.Places.AsNoTracking().Include(x => x.Translations).FirstOrDefaultAsync(x => x.Id == id);
            return p is null ? NotFound() : Ok(p);
        }

        // POST api/Places/Rows/{id}   (admin)   Publishing needs the same completeness as the import.
        [HttpPost("Rows/{id}"), Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save(string id, [FromBody] PlaceEditRequest r)
        {
            var p = await db.Places.Include(x => x.Translations).FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return NotFound();
            int? o = Minutes(r.Open), c = Minutes(r.Close);
            if (string.IsNullOrWhiteSpace(r.NameAr) || r.Status is not ("draft" or "review" or "published" or "hidden") || r.VisitMinutes is < 5 or > 600
                || r.BestTime is not ("morning" or "afternoon" or "evening" or "any") || (o is null) != (c is null) || (o is not null && c <= o))
                return Fail("err.place_fields");
            p.NameAr = r.NameAr.Trim(); p.SummaryAr = (r.SummaryAr ?? "").Trim(); p.VisitMinutes = r.VisitMinutes; p.CostPerPerson = r.CostPerPerson;
            p.OpeningHoursText = string.IsNullOrWhiteSpace(r.OpeningHoursText) ? null : r.OpeningHoursText.Trim();
            p.Etiquette = string.IsNullOrWhiteSpace(r.Etiquette) ? null : r.Etiquette.Trim();
            p.BestTime = r.BestTime;
            if (o != p.OpenMinute || c != p.CloseMinute) { p.OpenMinute = o; p.CloseMinute = c; p.HoursByDay = null; p.ClosedWeekdays = null; }
            if (r.Status == "published")
            {
                var problems = MadinahImporter.PublishProblems(CatalogueService.ToPlace(p), PlanService.Madinah);
                if (problems.Count > 0) return BadRequest(new { message = "err.cannot_publish", missing = problems });
            }
            p.Status = r.Status; p.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            catalogue.Invalidate();
            return Done("msg.saved");
        }
    }
}
