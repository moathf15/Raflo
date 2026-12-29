using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Riflo.Api.Services;
using Xunit;

namespace Riflo.Tests;

// Joining as a guest: the join code and a name, no account (acceptance points 1 to 8).
public partial class WebTests
{
    // a guest's phone: https, so the Secure cookie is kept and sent like on the real site
    // (in English, as if the visitor had picked it: the texts checked below are the English ones)
    private HttpClient Phone()
    {
        var handler = new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, UseCookies = true, CookieContainer = new CookieContainer() };
        handler.CookieContainer.Add(new Cookie("lang", "en", "/", "localhost"));
        var c = db.Factory!.CreateDefaultClient(new Uri("https://localhost"), new CookieHandler(handler.CookieContainer));
        return c;
    }

    /// <summary>Keeps cookies like a browser (in front of the test server's handler).</summary>
    private sealed class CookieHandler(CookieContainer jar) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var header = jar.GetCookieHeader(request.RequestUri!);
            if (header.Length > 0) request.Headers.Add("Cookie", header);
            var r = await base.SendAsync(request, ct);
            if (r.Headers.TryGetValues("Set-Cookie", out var set)) foreach (var c in set) jar.SetCookies(request.RequestUri!, c);
            return r;
        }
    }

    /// <summary>A verified campaign (registry licence) with one trip and its join code. Returns the agency's client too.</summary>
    private async Task<(HttpClient Owner, int TripId, string PublicId, string JoinCode)> GuestTripAsync(string nameEn = "Guest Tours")
    {
        var lic = "77" + Random.Shared.Next(10000000, 99999999);
        db.Scalar("INSERT INTO dbo.LicensedCompanies (LicenseNumber, NameAr, Kind) VALUES (@n, N'مرخصة', N'umrah')", ("@n", lic));
        var ownerName = U("gown");
        var owner = await RegisterAsync("Agency", ownerName, lic, nameEn);
        db.Scalar("UPDATE a SET TripAllowance = 1 FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", ownerName));
        var ok = await PostAsync(owner, "/agency/trips/new", "/agency/trips/save", TripForm(null, "Guest trip"));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        int tripId = int.Parse(ok.Headers.Location!.ToString().Split('/').Last());
        db.Scalar("UPDATE a SET BookingWhatsApp = N'966500000009' FROM dbo.Agencies a JOIN dbo.Users u ON u.Id = a.OwnerUserId WHERE u.UserName = @u", ("@u", ownerName));
        // the trip is on now (so the key is live), whatever day the tests run
        db.Scalar("UPDATE dbo.AgencyTrips SET StartDate = CAST(SYSUTCDATETIME() AS date), EndDate = DATEADD(day, 2, CAST(SYSUTCDATETIME() AS date)) WHERE Id = @id", ("@id", tripId));
        return (owner, tripId, (string)db.Scalar("SELECT PublicId FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!,
            (string)db.Scalar("SELECT JoinCode FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!);
    }

    private static string? GuestCookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var all) ? all.FirstOrDefault(c => c.StartsWith(GuestAccess.CookieName + "=")) : null;

    private async Task<(HttpClient Phone, string Key, int MemberId)> JoinAsGuestAsync(string publicId, string code, string name)
    {
        var phone = Phone();
        var r = await PostAsync(phone, $"/t/{publicId}", $"/t/{publicId}/guest", new() { ["Code"] = code, ["Name"] = name });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/g", r.Headers.Location!.ToString());
        string key = Regex.Match(GuestCookie(r)!, GuestAccess.CookieName + "=([^;]+)").Groups[1].Value;
        int memberId = (int)db.Scalar("SELECT Id FROM dbo.TripMembers WHERE GuestName = @n", ("@n", name))!;
        return (phone, key, memberId);
    }

    private static string LinkKey(string html) => Regex.Match(WebUtility.UrlDecode(html), "/g/k/([A-Za-z0-9_-]{43})").Groups[1].Value;

    [SqlFact]
    public async Task Guest_joins_with_the_code_and_a_name_only_and_the_phone_is_remembered()
    {
        var (owner, tripId, publicId, code) = await GuestTripAsync();
        var phone = Phone();
        var page = await phone.GetStringAsync($"/t/{publicId}");
        Assert.Contains($"action=\"/t/{publicId}/guest\"", page);
        // the form asks for the code and a name, nothing else (no phone, e-mail or ID)
        var form = Regex.Match(page, $"<form[^>]*action=\"/t/{publicId}/guest\"[\\s\\S]*?</form>").Value;
        var fields = Regex.Matches(form, "name=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Where(n => n != "__RequestVerificationToken").ToList();
        Assert.Equal(new[] { "Code", "Name" }, fields);

        // a wrong code: a clear message, nobody joins; a missing name too
        var bad = await PostAsync(phone, $"/t/{publicId}", $"/t/{publicId}/guest", new() { ["Code"] = "NOPE-99", ["Name"] = "Abu Salem" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("join code", (await bad.Content.ReadAsStringAsync()).ToLowerInvariant());
        Assert.Null(GuestCookie(bad));
        var noName = await PostAsync(phone, $"/t/{publicId}", $"/t/{publicId}/guest", new() { ["Code"] = code, ["Name"] = " " });
        Assert.Contains("Type your name", await noName.Content.ReadAsStringAsync());
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.TripMembers WHERE TripId = @id", ("@id", tripId))!);

        // 1. the code (any case) and a name: straight to the guest's page, no account made
        int users = (int)db.Scalar("SELECT COUNT(*) FROM dbo.Users")!;
        var name = U("Abu Salem ");
        var ok = await PostAsync(phone, $"/t/{publicId}", $"/t/{publicId}/guest", new() { ["Code"] = code.ToLowerInvariant(), ["Name"] = name });
        Assert.Equal("/g", ok.Headers.Location!.ToString());
        Assert.Equal(users, (int)db.Scalar("SELECT COUNT(*) FROM dbo.Users")!);
        var cookie = GuestCookie(ok)!.ToLowerInvariant();
        Assert.Contains("httponly", cookie); Assert.Contains("secure", cookie); Assert.Contains("samesite=lax", cookie);
        // the cookie lasts until the trip's end + 7 days
        var end = DateOnly.FromDateTime((DateTime)db.Scalar("SELECT EndDate FROM dbo.AgencyTrips WHERE Id = @id", ("@id", tripId))!);
        var expires = DateTimeOffset.Parse(Regex.Match(cookie, "expires=([^;]+)").Groups[1].Value);
        Assert.Equal(GuestAccess.ExpiresAt(end.AddDays(7)), expires);
        // the key is long and random; only its hash is stored
        string key = Regex.Match(GuestCookie(ok)!, GuestAccess.CookieName + "=([^;]+)").Groups[1].Value;
        Assert.Equal(43, key.Length); // 256 bits
        int memberId = (int)db.Scalar("SELECT Id FROM dbo.TripMembers WHERE TripId = @id AND UserId IS NULL AND GuestName = @n", ("@id", tripId), ("@n", name))!;
        Assert.Equal(GuestAccess.Hash(key), db.Scalar("SELECT TokenHash FROM dbo.GuestTokens WHERE MemberId = @m", ("@m", memberId)));
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.GuestTokens WHERE TokenHash = @k", ("@k", key))!);
        var me = await phone.GetStringAsync("/g");
        Assert.Contains(name, me);
        Assert.Contains("/g/k/" + key, me); // "save my personal link"

        // 2. the campaign sees the guest, puts them on a bus, gives a room, ticks them on board
        var riders = await owner.GetStringAsync($"/agency/trips/{tripId}?tab=riders");
        Assert.Contains(name, riders);
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=buses", $"/agency/trips/{tripId}/buses", new() { ["Name"] = "Bus Green", ["Capacity"] = "40" });
        int busId = (int)db.Scalar("SELECT Id FROM dbo.Buses WHERE TripId = @id", ("@id", tripId))!;
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/bus", new() { ["busId"] = busId.ToString() });
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/room", new() { ["room"] = "733" });
        var today = DateTime.UtcNow.AddHours(3).ToString("yyyy-MM-dd");
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=boarding", $"/agency/trips/{tripId}/boarding",
            new() { ["memberId"] = memberId.ToString(), ["date"] = today, ["leg"] = "go", ["boarded"] = "true" });
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=notices", $"/agency/trips/{tripId}/notices", new() { ["kind"] = "meeting", ["text"] = "Gate 21 after Asr" });
        Assert.Contains(name, await owner.GetStringAsync($"/agency/trips/{tripId}?tab=boarding&date={today}&leg=go"));
        Assert.Contains(name, await (await owner.GetAsync($"/agency/trips/{tripId}/riders.csv")).Content.ReadAsStringAsync());
        me = await phone.GetStringAsync("/g");
        Assert.Contains("Bus Green", me); Assert.Contains("733", me); Assert.Contains("Gate 21 after Asr", me);
        Assert.Contains("On the bus today (going)", me);
        Assert.Contains("https://wa.me/", me); // the campaign's WhatsApp (guide number from the registration)
        // the campaign page knows this phone's guest: the notices, and "you have joined"
        var own = await phone.GetStringAsync($"/t/{publicId}");
        Assert.Contains("Gate 21 after Asr", own); Assert.Contains("You have joined this campaign on this phone", own);

        // 3. the browser closed and opened again: the cookie is still there, no code needed
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/g")).StatusCode);

        // 4. cookies cleared: the personal link puts the key back (and leaves the address bar clean)
        var fresh = Phone();
        Assert.Equal(HttpStatusCode.Gone, (await fresh.GetAsync("/g")).StatusCode);
        var back = await fresh.GetAsync("/g/k/" + key);
        Assert.Equal("/g", back.Headers.Location!.ToString());
        Assert.Contains(name, await fresh.GetStringAsync("/g"));
        Assert.Equal(HttpStatusCode.Gone, (await Phone().GetAsync("/g/k/" + new string('A', 43))).StatusCode);
    }

    [SqlFact]
    public async Task Campaign_sends_or_renews_a_guests_link_and_removing_the_guest_stops_cookie_and_link()
    {
        var (owner, tripId, publicId, code) = await GuestTripAsync();
        var name = U("Umm Ali ");
        var (phone, key, memberId) = await JoinAsGuestAsync(publicId, code, name);

        // "send their link": WhatsApp with a personal link (a new key; the phone's key still works)
        var sent = await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/guest-link", new());
        var html = await sent.Content.ReadAsStringAsync();
        Assert.Contains("https://wa.me/?text=", html);
        var link1 = LinkKey(html);
        Assert.NotEqual(key, link1);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/g")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Phone().GetAsync("/g/k/" + link1)).StatusCode);
        // another campaign cannot make links for this rider
        var intruder = await RegisterAsync("Agency", U("gint"), "34" + Random.Shared.Next(10000000, 99999999));
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "/agency", $"/agency/trips/{tripId}/members/{memberId}/guest-link", new())).StatusCode);

        // the link reached someone else: a new link, and every earlier key stops at once
        var renewed = await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/guest-link", new() { ["renew"] = "true" });
        var link2 = LinkKey(await renewed.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/g")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Phone().GetAsync("/g/k/" + link1)).StatusCode);
        var phone2 = Phone();
        Assert.Equal(HttpStatusCode.Redirect, (await phone2.GetAsync("/g/k/" + link2)).StatusCode);
        Assert.Contains(name, await phone2.GetStringAsync("/g"));

        // 5. the campaign removes the guest: neither the cookie nor the personal link opens anything
        await PostAsync(owner, $"/agency/trips/{tripId}?tab=riders", $"/agency/trips/{tripId}/members/{memberId}/remove", new());
        Assert.Equal(HttpStatusCode.Gone, (await phone2.GetAsync("/g")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Phone().GetAsync("/g/k/" + link2)).StatusCode);
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.GuestTokens WHERE MemberId = @m AND RevokedAt IS NULL", ("@m", memberId))!);
    }

    [SqlFact]
    public async Task Guest_key_stops_when_the_trip_is_over_and_joining_needs_a_verified_campaign()
    {
        var (owner, tripId, publicId, code) = await GuestTripAsync();
        var (phone, key, _) = await JoinAsGuestAsync(publicId, code, U("Late "));
        // the trip ended more than 7 days ago: the key stops, and nobody can join any more
        db.Scalar("UPDATE dbo.AgencyTrips SET StartDate = DATEADD(day, -12, CAST(SYSUTCDATETIME() AS date)), EndDate = DATEADD(day, -9, CAST(SYSUTCDATETIME() AS date)) WHERE Id = @id", ("@id", tripId));
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/g")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Phone().GetAsync("/g/k/" + key)).StatusCode);
        var late = await PostAsync(Phone(), $"/t/{publicId}", $"/t/{publicId}/guest", new() { ["Code"] = code, ["Name"] = "Someone" });
        Assert.Contains("This trip is over", await late.Content.ReadAsStringAsync());
        // within 7 days of the end it still works
        db.Scalar("UPDATE dbo.AgencyTrips SET EndDate = DATEADD(day, -6, CAST(SYSUTCDATETIME() AS date)), StartDate = DATEADD(day, -8, CAST(SYSUTCDATETIME() AS date)) WHERE Id = @id", ("@id", tripId));
        var again = Phone();
        Assert.Equal(HttpStatusCode.Redirect, (await again.GetAsync("/g/k/" + key)).StatusCode);

        // a campaign whose licence is not verified: no guest can join (the page itself is not public)
        db.Scalar("UPDATE a SET LicenseStatus = N'Pending' FROM dbo.Agencies a JOIN dbo.AgencyTrips t ON t.AgencyId = a.Id WHERE t.Id = @id", ("@id", tripId));
        Assert.Equal(HttpStatusCode.Gone, (await again.GetAsync("/g")).StatusCode);
        var c = Phone();
        var token = await TokenAsync(c, "/account/login");
        var r = await c.PostAsync($"/t/{publicId}/guest", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["Code"] = code, ["Name"] = "Someone" }));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);

        // joining is rate limited like signing in
        foreach (var m in new[] { typeof(Riflo.Controllers.CampaignController).GetMethod("GuestJoin")!, typeof(Riflo.Api.Controllers.CampaignsController).GetMethod("GuestJoin")!, typeof(Riflo.Controllers.GuestController).GetMethod("Personal")! })
            Assert.Equal("auth", m.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
    }

    [SqlFact]
    public async Task Guest_plans_free_time_then_makes_an_account_and_keeps_it()
    {
        var (_, tripId, publicId, code) = await GuestTripAsync();
        var name = U("Abu Omar ");
        var (phone, key, memberId) = await JoinAsGuestAsync(publicId, code, name);
        var start = DateTime.UtcNow.AddHours(3).ToString("yyyy-MM-dd");
        var end = DateTime.UtcNow.AddHours(3).AddDays(2).ToString("yyyy-MM-dd");

        // 6. a free-time plan as a guest: kept on the guest's rider, not on an account
        Assert.Contains("name=\"AgencyTripId\"", await phone.GetStringAsync($"/g/plans/new?trip={tripId}"));
        var plan = await PostAsync(phone, $"/g/plans/new?trip={tripId}", "/g/plans/new", new()
        {
            ["AgencyTripId"] = tripId.ToString(), ["Title"] = "Guest free time", ["StartDate"] = start, ["EndDate"] = end, ["Travellers"] = "1", ["Interests"] = "religious", ["Transport"] = "auto"
        });
        Assert.Equal(HttpStatusCode.Redirect, plan.StatusCode);
        var planUrl = plan.Headers.Location!.ToString();
        Assert.StartsWith("/g/plans/", planUrl);
        int planId = int.Parse(planUrl.Split('/').Last());
        Assert.Equal(memberId, db.Scalar("SELECT MemberId FROM dbo.PilgrimPlans WHERE Id = @p AND UserId IS NULL", ("@p", planId)));
        Assert.Contains("Guest free time", await phone.GetStringAsync(planUrl));
        Assert.True((int)db.Scalar("SELECT COUNT(*) FROM dbo.PlanStops WHERE PlanId = @p", ("@p", planId))! > 0);
        await PostAsync(phone, planUrl, $"{planUrl}/regenerate", new());
        Assert.Contains("Guest free time", await phone.GetStringAsync("/g"));

        // the guest makes an account on the same phone: the trip and the plan move to it, the guest key stops
        var form = new Dictionary<string, string>
        {
            ["Kind"] = "Pilgrim", ["UserName"] = U("conv"), ["DisplayName"] = "Abu Omar", ["Password"] = "Secret123", ["ConfirmPassword"] = "Secret123", ["Lang"] = "en", ["AcceptTerms"] = "true"
        };
        var reg = await PostAsync(phone, "/account/register", "/account/register", form);
        Assert.Equal("/me", reg.Headers.Location!.ToString());
        int userId = (int)db.Scalar("SELECT Id FROM dbo.Users WHERE UserName = @u", ("@u", form["UserName"]))!;
        Assert.Equal(userId, db.Scalar("SELECT UserId FROM dbo.TripMembers WHERE Id = @m", ("@m", memberId)));
        Assert.Equal(userId, db.Scalar("SELECT UserId FROM dbo.PilgrimPlans WHERE Id = @p", ("@p", planId)));
        Assert.Equal(DBNull.Value, db.Scalar("SELECT MemberId FROM dbo.PilgrimPlans WHERE Id = @p", ("@p", planId)) ?? DBNull.Value);
        var mine = await phone.GetStringAsync("/me");
        Assert.Contains("Guest trip", mine); Assert.Contains("Guest free time", mine);
        Assert.Contains("now in your account", mine);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync($"/me/plans/{planId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Phone().GetAsync("/g/k/" + key)).StatusCode);
    }

    [SqlFact]
    public async Task A_guest_sees_only_their_own_trip_and_plans()
    {
        var (_, tripA, publicA, codeA) = await GuestTripAsync("Alpha Tours");
        var (ownerB, tripB, publicB, codeB) = await GuestTripAsync("Beta Tours");
        var (guestA, keyA, _) = await JoinAsGuestAsync(publicA, codeA, U("Guest A "));
        var (guestB, _, memberB) = await JoinAsGuestAsync(publicB, codeB, U("Guest B "));
        await PostAsync(ownerB, $"/agency/trips/{tripB}?tab=notices", $"/agency/trips/{tripB}/notices", new() { ["kind"] = "urgent", ["text"] = "Only for trip B" });
        var start = DateTime.UtcNow.AddHours(3).ToString("yyyy-MM-dd");
        var planB = await PostAsync(guestB, "/g/plans/new", "/g/plans/new", new()
        {
            ["AgencyTripId"] = tripB.ToString(), ["StartDate"] = start, ["EndDate"] = start, ["Travellers"] = "1", ["Interests"] = "religious", ["Transport"] = "auto"
        });
        var planBUrl = planB.Headers.Location!.ToString();
        int planBId = int.Parse(planBUrl.Split('/').Last());

        // 8. guest A: trip B's page is only the public page (no notices, not "joined"), B's plan is "not found"
        var pageB = await guestA.GetStringAsync($"/t/{publicB}");
        Assert.DoesNotContain("Only for trip B", pageB);
        Assert.DoesNotContain("You have joined", pageB);
        Assert.Equal(HttpStatusCode.NotFound, (await guestA.GetAsync(planBUrl)).StatusCode);
        await PostAsync(guestA, "/g", $"{planBUrl}/delete", new()); // refused by the API: the plan stays
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.PilgrimPlans WHERE Id = @p", ("@p", planBId))!);
        // a plan tied to trip B is refused
        await PostAsync(guestA, "/g/plans/new", "/g/plans/new", new()
        {
            ["AgencyTripId"] = tripB.ToString(), ["StartDate"] = start, ["EndDate"] = start, ["Travellers"] = "1", ["Interests"] = "religious", ["Transport"] = "auto"
        });
        Assert.Equal(1, (int)db.Scalar("SELECT COUNT(*) FROM dbo.PilgrimPlans WHERE AgencyTripId = @t", ("@t", tripB))!);
        Assert.DoesNotContain("Only for trip B", await guestA.GetStringAsync("/g"));

        // the key opens nothing else in the API: not the pilgrim, agency or admin areas, not another rider
        var api = db.Factory!.CreateClient();
        api.DefaultRequestHeaders.Add(GuestAccess.Header, keyA);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/Pilgrim/Guest")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/Pilgrim/Dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync($"/api/Agency/Trips/{tripB}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/Admin/Agencies")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync($"/api/Pilgrim/Plans/{planBId}")).StatusCode);
        // a made-up key is refused
        var fake = db.Factory!.CreateClient();
        fake.DefaultRequestHeaders.Add(GuestAccess.Header, GuestAccess.NewToken());
        Assert.Equal(HttpStatusCode.Unauthorized, (await fake.GetAsync("/api/Pilgrim/Guest")).StatusCode);

        // deleting trip B takes its guests and their plans with it
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(ownerB, $"/agency/trips/{tripB}", $"/agency/trips/{tripB}/delete", new())).StatusCode);
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.PilgrimPlans WHERE MemberId = @m", ("@m", memberB))!);
        Assert.Equal(0, (int)db.Scalar("SELECT COUNT(*) FROM dbo.GuestTokens WHERE MemberId = @m", ("@m", memberB))!);
    }
}
