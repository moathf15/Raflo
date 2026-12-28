using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;
using Riflo.Api.Services;

namespace Riflo.Api.Controllers
{
    public sealed record LicenseRequest(string? LicenseNumber, string? NameAr, string? NameEn, string? Kind, string? Source);
    public sealed record LicenseImportRequest(string? Csv);

    // The registry of licensed Umrah companies (from the Ministry's published lists) and the licence check
    // URL: api/Licenses
    [Route("api/[controller]")]
    public class LicensesController(ApplicationDbContext db, ILicenseVerifier verifier) : ApiBase
    {
        // GET api/Licenses/Check?number=123   → is it in the registry, and is it already used by an account?
        [HttpGet("Check"), AllowAnonymous, EnableRateLimiting("lookup")]
        public async Task<IActionResult> Check([FromQuery] string? number, CancellationToken ct)
        {
            var r = await verifier.CheckAsync(number ?? "", ct);
            bool used = r.Number.Length > 0 && await db.Agencies.AnyAsync(a => a.LicenseNumber == r.Number && a.LicenseStatus != LicenseStatuses.Rejected, ct);
            return Ok(new { found = r.Found, number = r.Number, companyNameAr = r.CompanyNameAr, companyNameEn = r.CompanyNameEn, kind = r.Kind, alreadyRegistered = used });
        }

        // GET api/Licenses?q=   (admin)
        [HttpGet, Authorize(Roles = Roles.Admin)]
        public async Task<List<LicensedCompany>> List([FromQuery] string? q)
        {
            var list = db.LicensedCompanies.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) list = list.Where(c => c.LicenseNumber.Contains(q) || c.NameAr.Contains(q) || (c.NameEn != null && c.NameEn.Contains(q)));
            return await list.OrderBy(c => c.NameAr).Take(1000).ToListAsync();
        }

        // POST api/Licenses   (admin)
        [HttpPost, Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Add([FromBody] LicenseRequest r)
        {
            string n = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(r.LicenseNumber));
            if (n.Length is < 3 or > 40 || string.IsNullOrWhiteSpace(r.NameAr) || r.NameAr.Length > 150 || r.Kind is not ("umrah" or "hajj" or "foreign_agent")) return Fail("err.license_fields");
            if (await db.LicensedCompanies.AnyAsync(c => c.LicenseNumber == n)) return Fail("err.license_exists");
            db.LicensedCompanies.Add(new LicensedCompany
            {
                LicenseNumber = n, NameAr = r.NameAr.Trim(), NameEn = string.IsNullOrWhiteSpace(r.NameEn) ? null : r.NameEn.Trim(), Kind = r.Kind,
                Source = string.IsNullOrWhiteSpace(r.Source) ? null : r.Source.Trim()[..Math.Min(300, r.Source.Trim().Length)]
            });
            await db.SaveChangesAsync();
            await PromotePendingAsync();
            return Done("msg.saved");
        }

        // POST api/Licenses/Import   (admin)  body: { csv }  columns: license_number,name_ar,name_en,kind,source (header optional)
        // Existing numbers are skipped. Pending agencies whose number is now in the registry become verified.
        [HttpPost("Import"), Authorize(Roles = Roles.Admin), RequestSizeLimit(4_000_000)]
        public async Task<IActionResult> Import([FromBody] LicenseImportRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Csv)) return Fail("err.file");
            var existing = (await db.LicensedCompanies.Select(c => c.LicenseNumber).ToListAsync()).ToHashSet();
            int added = 0, skipped = 0;
            foreach (string line in r.Csv.Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                var cells = CsvParse(line.TrimEnd('\r'));
                if (cells.Count < 2) { skipped++; continue; }
                string n = RegistryLicenseVerifier.Normalize(RegistryLicenseVerifier.ToAsciiDigits(cells[0]));
                string kind = cells.Count > 3 && cells[3] is "umrah" or "hajj" or "foreign_agent" ? cells[3] : "umrah";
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
            return Ok(new { added, skipped });
        }

        // POST api/Licenses/{id}/Delete   (admin)
        [HttpPost("{id:int}/Delete"), Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var c = await db.LicensedCompanies.FindAsync(id);
            if (c is null) return NotFound();
            db.LicensedCompanies.Remove(c);
            await db.SaveChangesAsync();
            return Done("msg.deleted");
        }

        private async Task PromotePendingAsync()
        {
            var numbers = await db.LicensedCompanies.Select(c => c.LicenseNumber).ToListAsync();
            var pending = await db.Agencies.Where(a => a.LicenseStatus == LicenseStatuses.Pending && numbers.Contains(a.LicenseNumber)).ToListAsync();
            foreach (var a in pending) { a.LicenseStatus = LicenseStatuses.Verified; a.LicenseCheckedAt = DateTime.UtcNow; }
            await db.SaveChangesAsync();
        }

        public static List<string> CsvParse(string line)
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
}
