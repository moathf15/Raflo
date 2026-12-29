using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Riflo.Tests;

[Collection("sql")]
public partial class WebTests(SqlFixture db)
{
    private HttpClient Client() => db.Factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<string> TokenAsync(HttpClient c, string url)
    {
        var html = await c.GetStringAsync(url);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient c, string pageUrl, string postUrl, Dictionary<string, string> form)
    {
        form["__RequestVerificationToken"] = await TokenAsync(c, pageUrl);
        return await c.PostAsync(postUrl, new FormUrlEncodedContent(form));
    }

    private static StringContent JsonContent(object o) => new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");

    private static string U(string p) => p + Guid.NewGuid().ToString("N")[..6];

    private async Task<HttpClient> RegisterAsync(string kind, string userName, string? license = null, string? nameEn = null)
    {
        var c = Client();
        var form = new Dictionary<string, string>
        {
            ["Kind"] = kind, ["UserName"] = userName, ["DisplayName"] = "Test " + kind, ["Password"] = "Secret123", ["ConfirmPassword"] = "Secret123", ["Lang"] = "en", ["AcceptTerms"] = "true"
        };
        if (kind == "Agency") { form["AgencyNameAr"] = "حملة الاختبار"; form["AgencyNameEn"] = nameEn ?? "Test Tours"; form["LicenseNumber"] = license!; }
        var r = await PostAsync(c, "/account/register", "/account/register", form);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return c;
    }

    // An admin: registered as a pilgrim, promoted in the database, then signed in afresh.
    private async Task<HttpClient> AdminAsync()
    {
        var name = U("adm");
        await RegisterAsync("Pilgrim", name);
        db.Scalar("UPDATE dbo.Users SET Role = N'Admin' WHERE UserName = @u", ("@u", name));
        var c = Client();
        var r = await PostAsync(c, "/account/login", "/account/login", new() { ["UserName"] = name, ["Password"] = "Secret123" });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return c;
    }

    // A trip-creation code as the admin page makes it (only the hash is stored). For an agency or for any agency.
    private string TripCode(string madeBy, string? forAgencyOwner = null, int expiresInDays = 30)
    {
        var plain = Riflo.Api.Services.Codes.NewTripCode();
        var norm = Riflo.Api.Services.Codes.NormalizeTripCode(plain)!;
        db.Scalar(@"INSERT INTO dbo.TripCreationCodes (CodeHash, Hint, AgencyId, CreatedByUserId, ExpiresAt)
                    VALUES (@h, @hint, (SELECT a.Id FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @owner),
                            (SELECT Id FROM dbo.Users WHERE UserName = @by), DATEADD(day, @d, SYSUTCDATETIME()))",
            ("@h", Riflo.Api.Services.Codes.HashTripCode(norm)), ("@hint", norm[^4..]), ("@owner", (object?)forAgencyOwner ?? DBNull.Value), ("@by", madeBy), ("@d", expiresInDays));
        return plain;
    }

    private static Dictionary<string, string> TripForm(string? code, string title = "Test trip") => new()
    {
        ["Id"] = "0", ["Title"] = title, ["HotelName"] = "Hotel", ["HotelLink"] = "https://www.google.com/maps/@24.4689,39.6105,17z",
        ["StartDate"] = "2027-02-01", ["EndDate"] = "2027-02-03", ["CreationCode"] = code ?? ""
    };

    [SqlFact]
    public void Scripts_create_every_table_and_the_catalogue()
    {
        Assert.Equal(20, (int)db.Scalar("SELECT COUNT(*) FROM sys.tables")!);
        Assert.Equal(42, (int)db.Scalar("SELECT COUNT(*) FROM dbo.Places")!);
        Assert.Equal(35, (int)db.Scalar("SELECT COUNT(*) FROM dbo.Places WHERE Status = N'published'")!);
        Assert.Equal(126, (int)db.Scalar("SELECT COUNT(*) FROM dbo.PlaceTranslations")!);
    }

    [SqlFact]
    public async Task Every_public_page_answers()
    {
        var c = Client();
        foreach (var url in new[] { "/", "/account/login", "/account/register", "/account/register?kind=Agency", "/privacy", "/api/Places?lang=ur", "/api/Places/Catalogue" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/t/doesnotexist000000000000")).StatusCode);
    }

    [SqlFact]
    public async Task Username_availability_api()
    {
        var name = U("taken");
        await RegisterAsync("Pilgrim", name);
        var c = Client();
        async Task<JsonElement> Check(string n) => JsonDocument.Parse(await c.GetStringAsync("/api/Auth/UsernameAvailable?userName=" + Uri.EscapeDataString(n))).RootElement;
        Assert.False((await Check(name.ToUpperInvariant())).GetProperty("available").GetBoolean());
        Assert.True((await Check(U("free"))).GetProperty("available").GetBoolean());
        Assert.Equal("invalid", (await Check("x")).GetProperty("reason").GetString());
        Assert.Equal("reserved", (await Check("admin")).GetProperty("reason").GetString());
    }

    [SqlFact]
    public async Task Licence_in_the_registry_is_verified_at_once_others_wait()
    {
        var number = "55" + Random.Shared.Next(10000000, 99999999);
        db.Scalar("INSERT INTO dbo.LicensedCompanies (LicenseNumber, NameAr, Kind) VALUES (@n, N'شركة مرخصة', N'umrah')", ("@n", number));
        var c = Client();
        var arabicDigits = string.Concat(number.Select(ch => (char)('٠' + (ch - '0'))));
        var check = JsonDocument.Parse(await c.GetStringAsync("/api/Licenses/Check?number=" + Uri.EscapeDataString(arabicDigits))).RootElement;
        Assert.True(check.GetProperty("found").GetBoolean());
        Assert.False(check.GetProperty("alreadyRegistered").GetBoolean());

        var user = U("verified");
        await RegisterAsync("Agency", user, number);
        Assert.Equal("Verified", db.Scalar("SELECT a.LicenseStatus FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", user)));
        check = JsonDocument.Parse(await c.GetStringAsync("/api/Licenses/Check?number=" + number)).RootElement;
        Assert.True(check.GetProperty("alreadyRegistered").GetBoolean());

        var other = U("pending");
        await RegisterAsync("Agency", other, "44" + Random.Shared.Next(10000000, 99999999));
        Assert.Equal("Pending", db.Scalar("SELECT a.LicenseStatus FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", other)));
    }

    [SqlFact]
    public async Task Posts_without_the_antiforgery_token_are_refused()
    {
        var c = Client();
        var r = await c.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["UserName"] = "a", ["Password"] = "b" }));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [SqlFact]
    public async Task Roles_keep_each_area_closed()
    {
        var anon = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/Agency/Summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/admin")).StatusCode);
        var name = U("p");
        var pilgrim = await RegisterAsync("Pilgrim", name);
        // the site's cookie never opens the API (no cross-site requests with the visitor's cookie)
        Assert.Equal(HttpStatusCode.Unauthorized, (await pilgrim.GetAsync("/api/Agency/Summary")).StatusCode);
        // a token from api/Auth/Login does, within its role
        var login = await Client().PostAsync("/api/Auth/Login", JsonContent(new { userName = name, password = "Secret123" }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = JsonDocument.Parse(await login.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString();
        var api = Client();
        api.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/Pilgrim/Dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/Agency/Summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/Admin/Stats")).StatusCode);
        var r = await pilgrim.GetAsync("/agency");
        Assert.Contains("/account/denied", r.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await pilgrim.GetAsync("/me")).StatusCode);
        // signing out ends every session of the account: the token and the site's cookie stop working
        Assert.Equal(HttpStatusCode.OK, (await api.PostAsync("/api/Auth/Logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("/api/Pilgrim/Dashboard")).StatusCode);
        Assert.Contains("/account/login", (await pilgrim.GetAsync("/me")).Headers.Location!.ToString());
    }

    [SqlFact]
    public async Task An_agency_cannot_touch_another_agencys_trip_and_pilgrims_join_with_the_code()
    {
        var lic = "66" + Random.Shared.Next(10000000, 99999999);
        db.Scalar("INSERT INTO dbo.LicensedCompanies (LicenseNumber, NameAr, Kind) VALUES (@n, N'مرخصة', N'umrah')", ("@n", lic));
        var ownerName = U("own");
        var owner = await RegisterAsync("Agency", ownerName, lic, "Owner Tours");
        var r = await PostAsync(owner, "/agency/trips/new", "/agency/trips/save", TripForm(TripCode(ownerName)));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var tripPath = r.Headers.Location!.ToString();
        var tripId = int.Parse(tripPath.Split('/').Last());

        var intruder = await RegisterAsync("Agency", U("bad"), "33" + Random.Shared.Next(10000000, 99999999));
        Assert.StartsWith("/agency/trips/", tripPath);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync(tripPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync(tripPath + "/riders.csv")).StatusCode);
        var del = await PostAsync(intruder, "/agency", tripPath + "/delete", new());
        Assert.Equal(HttpStatusCode.NotFound, del.StatusCode);
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!);

        // The admin's code (set here directly) lets a pilgrim join; a wrong code does not.
        var code = "OWNER-" + Random.Shared.Next(100, 999);
        db.Scalar("UPDATE dbo.AgencyTrips SET JoinCode = @c, WelcomeMessage = N'Welcome aboard' WHERE Id = @id", ("@c", code), ("@id", tripId));
        var pilgrim = await RegisterAsync("Pilgrim", U("joiner"));
        var bad = await PostAsync(pilgrim, "/me", "/me/join", new() { ["code"] = "NOPE-11" });
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.TripMembers WHERE TripId = @id", ("@id", tripId))!);
        await PostAsync(pilgrim, "/me", "/me/join", new() { ["code"] = code.ToLowerInvariant() });
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.TripMembers WHERE TripId = @id", ("@id", tripId))!);
        Assert.Contains("Welcome aboard", await pilgrim.GetStringAsync("/me"));

        // A plan with the campaign runs the planner end to end.
        var plan = await PostAsync(pilgrim, "/me/plans/new?trip=" + tripId, "/me/plans/new", new()
        {
            ["AgencyTripId"] = tripId.ToString(), ["StartDate"] = "2027-02-01", ["EndDate"] = "2027-02-03", ["Travellers"] = "2", ["Interests"] = "religious", ["Transport"] = "auto"
        });
        Assert.Equal(HttpStatusCode.Redirect, plan.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pilgrim.GetAsync(plan.Headers.Location!.ToString())).StatusCode);
        Assert.True((int)db.Scalar("SELECT COUNT(*) FROM dbo.PlanStops s JOIN dbo.PilgrimPlans p ON p.Id = s.PlanId WHERE p.AgencyTripId = @id", ("@id", tripId))! > 0);
        // Another pilgrim cannot open that plan.
        var stranger = await RegisterAsync("Pilgrim", U("stranger"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(plan.Headers.Location!.ToString())).StatusCode);
    }

    [SqlFact]
    public async Task Allowance_auto_join_code_booking_notices_boarding_and_room()
    {
        // A licensed (registry) campaign is verified at once; the admin gives it an allowance of one trip.
        var lic = "77" + Random.Shared.Next(10000000, 99999999);
        db.Scalar("INSERT INTO dbo.LicensedCompanies (LicenseNumber, NameAr, Kind) VALUES (@n, N'مرخصة', N'umrah')", ("@n", lic));
        var ownerName = U("allow");
        var owner = await RegisterAsync("Agency", ownerName, lic, "Allow Tours");
        int agencyId = (int)db.Scalar("SELECT a.Id FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", ownerName))!;
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(admin, "/admin/agencies", $"/admin/agencies/{agencyId}/allowance", new() { ["allowance"] = "1" })).StatusCode);
        Assert.Equal(1, (int)db.Scalar("SELECT TripAllowance FROM dbo.Agencies WHERE Id = @id", ("@id", agencyId))!);
        Assert.Contains("allowance", (await owner.GetStringAsync("/agency/trips/new")).ToLowerInvariant());

        // No code: the allowance is used once; the trip has a join code from the English name at once.
        var ok = await PostAsync(owner, "/agency/trips/new", "/agency/trips/save", TripForm(null));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var tripId = int.Parse(ok.Headers.Location!.ToString().Split('/').Last());
        Assert.Equal(0, (int)db.Scalar("SELECT TripAllowance FROM dbo.Agencies WHERE Id = @id", ("@id", agencyId))!);
        var joinCode = (string)db.Scalar("SELECT JoinCode FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!;
        Assert.StartsWith("ALLOW-", joinCode);
        // The allowance is gone: the next trip needs a code again.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(owner, "/agency/trips/new", "/agency/trips/save", TripForm(null))).StatusCode);

        // A visitor sends a booking request: it is kept, then the page opens the campaign's WhatsApp with the request number.
        db.Scalar("UPDATE dbo.Agencies SET BookingWhatsApp = N'966500000001' WHERE Id = @id", ("@id", agencyId));
        var publicId = (string)db.Scalar("SELECT PublicId FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!;
        var visitor = Client();
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(visitor, $"/t/{publicId}/book", $"/t/{publicId}/book", new() { ["Name"] = "A", ["People"] = "2" })).StatusCode);
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.BookingRequests WHERE TripId = @id", ("@id", tripId))!);
        var booked = await PostAsync(visitor, $"/t/{publicId}/book", $"/t/{publicId}/book", new() { ["Name"] = "Ahmad", ["People"] = "3", ["Phone"] = "0500000002" });
        var html = await booked.Content.ReadAsStringAsync();
        Assert.Contains("https://wa.me/966500000001?text=", html);
        int reqId = (int)db.Scalar("SELECT Id FROM dbo.BookingRequests WHERE TripId = @id", ("@id", tripId))!;
        Assert.Contains("#" + reqId, html);
        Assert.Equal("966500000002", db.Scalar("SELECT Phone FROM dbo.BookingRequests WHERE Id = @id", ("@id", reqId)));
        // The campaign sees it and marks it confirmed; another campaign cannot.
        Assert.Contains("Ahmad", await owner.GetStringAsync($"/agency/trips/{tripId}?tab=requests"));
        var intruder = await RegisterAsync("Agency", U("intr"), "34" + Random.Shared.Next(10000000, 99999999));
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "/agency", $"/agency/trips/{tripId}/requests/{reqId}/status", new() { ["status"] = "Declined" })).StatusCode);
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=requests", $"/agency/trips/{tripId}/requests/{reqId}/status", new() { ["status"] = "Confirmed" });
        Assert.Equal("Confirmed", db.Scalar("SELECT Status FROM dbo.BookingRequests WHERE Id = @id", ("@id", reqId)));

        // A pilgrim joins with the automatic code, then sees the notice, the room and that they boarded; and a WhatsApp button.
        var pilgrimName = U("rider");
        var pilgrim = await RegisterAsync("Pilgrim", pilgrimName);
        await PostAsync(pilgrim, "/me", "/me/join", new() { ["code"] = joinCode });
        int memberId = (int)db.Scalar("SELECT Id FROM dbo.TripMembers WHERE TripId = @id", ("@id", tripId))!;
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=notices", $"/agency/trips/{tripId}/notices", new() { ["kind"] = "meeting", ["text"] = "Gate 25 at 8:30" });
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/room", new() { ["room"] = "1204" });
        var day = (DateTime)db.Scalar("SELECT StartDate FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!;
        var board = await PostAsync(owner, $"/agency/trips/{tripId}?tab=boarding", $"/agency/trips/{tripId}/boarding",
            new() { ["memberId"] = memberId.ToString(), ["date"] = day.ToString("yyyy-MM-dd"), ["leg"] = "go", ["boarded"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, board.StatusCode);
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.BoardingChecks WHERE MemberId = @m", ("@m", memberId))!);
        // a day outside the trip is refused
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=boarding", $"/agency/trips/{tripId}/boarding",
            new() { ["memberId"] = memberId.ToString(), ["date"] = "2030-01-01", ["leg"] = "go", ["boarded"] = "true" });
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.BoardingChecks WHERE MemberId = @m", ("@m", memberId))!);
        var me = await pilgrim.GetStringAsync("/me");
        Assert.Contains("Gate 25 at 8:30", me);
        Assert.Contains("1204", me);
        Assert.Contains("https://wa.me/966500000001?text=", me);
        // the notice is for riders: a visitor of the public page does not see it
        Assert.DoesNotContain("Gate 25 at 8:30", await Client().GetStringAsync($"/t/{publicId}"));
        // the room is in the riders' list (CSV)
        Assert.Contains("1204", await owner.GetStringAsync($"/agency/trips/{tripId}/riders.csv"));
        // untick: off the bus again
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=boarding", $"/agency/trips/{tripId}/boarding",
            new() { ["memberId"] = memberId.ToString(), ["date"] = day.ToString("yyyy-MM-dd"), ["leg"] = "go", ["boarded"] = "false" });
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.BoardingChecks WHERE MemberId = @m", ("@m", memberId))!);
        // the trip can still be deleted with its notices, requests and boarding rows
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(owner, "/agency", $"/agency/trips/{tripId}/delete", new())).StatusCode);
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.BookingRequests WHERE TripId = @id", ("@id", tripId))!);
    }

    [SqlFact]
    public async Task A_trip_needs_a_code_from_the_admin_used_once()
    {
        var name = U("codes");
        var c = await RegisterAsync("Agency", name, "44" + Random.Shared.Next(10000000, 99999999));
        int Trips() => (int)db.Scalar("SELECT COUNT(*) FROM dbo.AgencyTrips t JOIN dbo.Agencies a ON a.Id = t.AgencyId JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", name))!;

        // No code, a made-up code: the form comes back with the reason and nothing is saved.
        var none = await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(null));
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Contains("CreationCode", await none.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm("RT-2345-6789"))).StatusCode);
        Assert.Equal(0, Trips());

        // Another agency's code does not work here.
        var otherName = U("other");
        await RegisterAsync("Agency", otherName, "45" + Random.Shared.Next(10000000, 99999999));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(TripCode(name, otherName)))).StatusCode);
        // An expired code does not work.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(TripCode(name, name, -1)))).StatusCode);
        Assert.Equal(0, Trips());

        // A good code, typed loosely (lower case, no dashes), creates the trip once; the same code a second time does not.
        var code = TripCode(name, name);
        var ok = await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(code.ToLowerInvariant().Replace("-", " ")));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(1, Trips());
        var tripId = int.Parse(ok.Headers.Location!.ToString().Split('/').Last());
        Assert.Equal(tripId, (int)db.Scalar("SELECT UsedTripId FROM dbo.TripCreationCodes WHERE Hint = @h AND UsedAt IS NOT NULL", ("@h", code[^4..]))!);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(code))).StatusCode);
        Assert.Equal(1, Trips());

        // Editing an existing trip needs no code.
        var edit = TripForm(null, "Renamed"); edit["Id"] = tripId.ToString();
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(c, "/agency/trips/" + tripId + "/edit", "/agency/trips/save", edit)).StatusCode);
        Assert.Equal("Renamed", db.Scalar("SELECT Title FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId)));
    }

    [SqlFact]
    public async Task Admin_makes_trip_codes_shows_them_once_and_can_revoke()
    {
        var admin = await AdminAsync();
        var page = await PostAsync(admin, "/admin/trip-codes", "/admin/trip-codes", new() { ["count"] = "2", ["days"] = "7", ["note"] = "test batch" });
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        var html = await admin.GetStringAsync("/admin/trip-codes");
        var shown = Regex.Matches(html, @"RT-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}").Select(m => m.Value).Distinct().ToList();
        Assert.Equal(2, shown.Count);
        // Shown once: the next visit lists only the last four characters.
        var again = await admin.GetStringAsync("/admin/trip-codes");
        Assert.DoesNotContain(shown[0], again);
        Assert.Contains(shown[0][^4..], again);
        // Not stored in the clear: only the hash and the last four characters.
        var norm = Riflo.Api.Services.Codes.NormalizeTripCode(shown[0])!;
        Assert.Equal(Riflo.Api.Services.Codes.HashTripCode(norm), db.Scalar("SELECT CodeHash FROM dbo.TripCreationCodes WHERE Hint = @h", ("@h", norm[^4..])));
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.TripCreationCodes WHERE CodeHash LIKE @c OR Note LIKE @c", ("@c", "%" + norm + "%"))!);

        // A revoked code no longer creates a trip.
        var id = (int)db.Scalar("SELECT Id FROM dbo.TripCreationCodes WHERE Hint = @h", ("@h", shown[0][^4..]))!;
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(admin, "/admin/trip-codes", "/admin/trip-codes/" + id + "/revoke", new())).StatusCode);
        Assert.NotNull(db.Scalar("SELECT RevokedAt FROM dbo.TripCreationCodes WHERE Id = @id", ("@id", id)));
        var c = await RegisterAsync("Agency", U("rev"), "46" + Random.Shared.Next(10000000, 99999999));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(shown[0]))).StatusCode);
        // The other code from the batch works for any agency.
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(shown[1]))).StatusCode);
    }

    [SqlFact]
    public async Task Pending_agency_pages_are_not_public()
    {
        var name = U("pend");
        var c = await RegisterAsync("Agency", name, "22" + Random.Shared.Next(10000000, 99999999));
        var r = await PostAsync(c, "/agency/trips/new", "/agency/trips/save", TripForm(TripCode(name, name), "Hidden"));
        var id = int.Parse(r.Headers.Location!.ToString().Split('/').Last());
        var publicId = (string)db.Scalar("SELECT PublicId FROM dbo.AgencyTrips WHERE Id = @id", ("@id", id))!;
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/t/" + publicId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/api/Campaigns/" + publicId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/t/" + publicId)).StatusCode);
    }

    [SqlFact]
    public async Task Five_wrong_passwords_lock_the_account_for_a_while()
    {
        var name = U("lock");
        await RegisterAsync("Pilgrim", name);
        var c = Client();
        for (int i = 0; i < 5; i++) await PostAsync(c, "/account/login", "/account/login", new() { ["UserName"] = name, ["Password"] = "Wrong1234" });
        var r = await PostAsync(c, "/account/login", "/account/login", new() { ["UserName"] = name, ["Password"] = "Secret123" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode); // the form again, with the "locked" message — not a sign-in redirect
    }
}
