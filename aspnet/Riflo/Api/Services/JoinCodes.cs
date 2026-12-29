using Microsoft.EntityFrameworkCore;
using Riflo.Api.Data;
using Riflo.Api.Models;

namespace Riflo.Api.Services;

/// <summary>
/// Gives a verified campaign's trips a join code made from the organization's name (the same rule the admin uses),
/// so a campaign does not wait for the admin. The admin can still change or clear any code.
/// </summary>
public static class JoinCodes
{
    public static async Task<int> AssignMissingAsync(ApplicationDbContext db, Agency agency, int byUserId)
    {
        if (agency.LicenseStatus != LicenseStatuses.Verified) return 0;
        var trips = await db.AgencyTrips.Where(t => t.AgencyId == agency.Id && t.JoinCode == null).ToListAsync();
        int done = 0;
        foreach (var t in trips)
        {
            for (int i = 0; i < 60; i++)
            {
                string c = Codes.NormalizeJoinCode(Codes.SuggestJoinCode(agency.NameAr, agency.NameEn, t.StartDate, i));
                if (!Codes.ValidJoinCode(c)) break;
                if (await db.AgencyTrips.AnyAsync(x => x.JoinCode == c) || db.AgencyTrips.Local.Any(x => x.JoinCode == c)) continue;
                t.JoinCode = c; t.CodeCreatedAt = DateTime.UtcNow; t.CodeCreatedByUserId = byUserId; done++;
                break;
            }
        }
        if (done > 0) await db.SaveChangesAsync();
        return done;
    }
}
