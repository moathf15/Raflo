using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Riflo.Api.Controllers;
using Riflo.Api.Models;
using Riflo.Models;

namespace Riflo.Controllers
{
    // The admin's pages (/admin): every page reads or saves its data using the API
    [Authorize(Roles = Roles.Admin), Route("admin")]
    public class AdminController : BaseController
    {
        // after a change: the API's message, or its reason for refusing
        private async Task<IActionResult> AfterChange(Riflo.Services.ApiResult<System.Text.Json.JsonElement> r, string action, object? routeValues = null)
        {
            if (r.Status != HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            if (r.Ok) Flash(r.Body.TryGetProperty("message", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.String ? m.GetString() : "msg.saved");
            else Flash(r.Message ?? "err.save", "danger");
            return RedirectToAction(action, routeValues);
        }

        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            var r = await Api.GetAsync<AdminDashboard>("api/Admin/Dashboard");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpGet("users")]
        public async Task<IActionResult> Users(string? q, string? role)
        {
            var r = await Api.GetAsync<List<User>>($"api/Admin/Users?q={Uri.EscapeDataString(q ?? "")}&role={Uri.EscapeDataString(role ?? "")}");
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["q"] = q; ViewData["role"] = role;
            return View(r.Data);
        }

        [HttpPost("users/{id:int}/active")]
        public async Task<IActionResult> SetActive(int id, bool active) =>
            await AfterChange(await Api.PostAsync($"api/Admin/Users/{id}/Active", new ActiveRequest(active)), nameof(Users));

        [HttpGet("agencies")]
        public async Task<IActionResult> Agencies(string? status)
        {
            var r = await Api.GetAsync<AdminAgenciesPage>($"api/Admin/Agencies?status={Uri.EscapeDataString(status ?? "")}");
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["Registry"] = r.Data!.Registry;
            ViewData["status"] = status;
            return View(r.Data.Agencies);
        }

        // the admin's decision on a licence after checking it (in the registry or with the Ministry)
        [HttpPost("agencies/{id:int}/license")]
        public async Task<IActionResult> SetLicense(int id, string status) =>
            await AfterChange(await Api.PostAsync($"api/Admin/Agencies/{id}/License", new LicenseStatusRequest(status)), nameof(Agencies));

        // trips a verified campaign may create without asking for a code
        [HttpPost("agencies/{id:int}/allowance")]
        public async Task<IActionResult> SetAllowance(int id, int allowance) =>
            await AfterChange(await Api.PostAsync($"api/Admin/Agencies/{id}/Allowance", new AllowanceRequest(allowance)), nameof(Agencies));

        [HttpGet("licenses")]
        public async Task<IActionResult> Licenses(string? q)
        {
            var r = await Api.GetAsync<List<LicensedCompany>>($"api/Licenses?q={Uri.EscapeDataString(q ?? "")}");
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["q"] = q;
            return View(r.Data);
        }

        [HttpPost("licenses")]
        public async Task<IActionResult> AddLicense(string licenseNumber, string nameAr, string? nameEn, string kind, string? source) =>
            await AfterChange(await Api.PostAsync("api/Licenses", new LicenseRequest(licenseNumber, nameAr, nameEn, kind, source)), nameof(Licenses));

        // imports licensed companies from a CSV file: license_number,name_ar,name_en,kind,source
        [HttpPost("licenses/import"), RequestSizeLimit(4_000_000)]
        public async Task<IActionResult> ImportLicenses(IFormFile? file)
        {
            if (file is null || file.Length == 0) { Flash("err.file", "danger"); return RedirectToAction(nameof(Licenses)); }
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
            var r = await Api.PostAsync("api/Licenses/Import", new LicenseImportRequest(await reader.ReadToEndAsync()));
            if (!r.Ok) return await AfterChange(r, nameof(Licenses));
            TempData["flashText"] = T.F("msg.imported", r.Body.GetProperty("added").GetInt32(), r.Body.GetProperty("skipped").GetInt32());
            return RedirectToAction(nameof(Licenses));
        }

        [HttpPost("licenses/{id:int}/delete")]
        public async Task<IActionResult> DeleteLicense(int id) =>
            await AfterChange(await Api.PostAsync($"api/Licenses/{id}/Delete"), nameof(Licenses));

        // campaigns and their join codes: the admin makes each code from the organization's name, with a welcome message
        [HttpGet("codes")]
        public async Task<IActionResult> Codes()
        {
            var r = await Api.GetAsync<AdminCodesPage>("api/Admin/Codes");
            if (await StopAsync(r) is { } stop) return stop;
            ViewData["Suggestions"] = r.Data!.Suggestions;
            return View(r.Data.Trips);
        }

        [HttpPost("codes/{tripId:int}")]
        public async Task<IActionResult> SaveCode(int tripId, string code, string? welcomeMessage, bool clear = false) =>
            await AfterChange(await Api.PostAsync($"api/Admin/Codes/{tripId}", new JoinCodeRequest(code, welcomeMessage, clear)), nameof(Codes));

        // trip-creation codes: a campaign creates a trip only with one of these (single use, shown once)
        [HttpGet("trip-codes")]
        public async Task<IActionResult> TripCodes()
        {
            var r = await Api.GetAsync<AdminTripCodesPage>("api/Admin/TripCodes");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpPost("trip-codes")]
        public async Task<IActionResult> NewTripCodes(int? agencyId, string? note, int? days, int count = 1)
        {
            var r = await Api.PostAsync("api/Admin/TripCodes", new TripCodeRequest(agencyId, note, days, count));
            if (r.Status != HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            if (r.Ok)
            {
                // shown on the next page only: the database keeps their hashes, not the codes
                // (the page's own card says "codes created", so no flash message on top of it)
                TempData["newCodes"] = string.Join("\n", r.Body.GetProperty("data").EnumerateArray().Select(x => x.GetString()));
            }
            else Flash(r.Message ?? "err.save", "danger");
            return RedirectToAction(nameof(TripCodes));
        }

        [HttpPost("trip-codes/{id:int}/revoke")]
        public async Task<IActionResult> RevokeTripCode(int id) => await AfterChange(await Api.PostAsync($"api/Admin/TripCodes/{id}/Revoke"), nameof(TripCodes));

        [HttpGet("places")]
        public async Task<IActionResult> Places(string? status)
        {
            var r = await Api.GetAsync<List<PlaceRow>>("api/Places/Rows" + (status is null ? "" : "?status=" + Uri.EscapeDataString(status)));
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpGet("places/{id}")]
        public async Task<IActionResult> EditPlace(string id)
        {
            var r = await Api.GetAsync<PlaceRow>($"api/Places/Rows/{Uri.EscapeDataString(id)}");
            return await StopAsync(r) ?? View(r.Data);
        }

        [HttpPost("places/{id}")]
        public async Task<IActionResult> EditPlace(string id, string nameAr, string summaryAr, string status, int visitMinutes, decimal? costPerPerson, string? openingHoursText, string? open, string? close, string? etiquette, string bestTime)
        {
            var r = await Api.PostAsync($"api/Places/Rows/{Uri.EscapeDataString(id)}",
                new PlaceEditRequest(nameAr, summaryAr, status, visitMinutes, costPerPerson, openingHoursText, open, close, etiquette, bestTime));
            if (r.Ok) { Flash("msg.saved"); return RedirectToAction(nameof(Places)); }
            if (r.Status != HttpStatusCode.BadRequest && await StopAsync(r) is { } stop) return stop;
            if (r.Message == "err.cannot_publish" && r.Body.TryGetProperty("missing", out var missing))
            {
                TempData["flashText"] = T["err.cannot_publish"] + " " + string.Join(", ", missing.EnumerateArray().Select(x => T["missing." + x.GetString()]));
                TempData["flashKind"] = "danger";
            }
            else Flash(r.Message ?? "err.place_fields", "danger");
            return RedirectToAction(nameof(EditPlace), new { id });
        }

        [HttpGet("export/{what}.csv")]
        public async Task<IActionResult> Export(string what)
        {
            var f = await Api.FileAsync($"api/Admin/Export/{Uri.EscapeDataString(what)}.csv");
            if (f.Status != HttpStatusCode.OK) return StatusCode((int)f.Status);
            return File(f.Bytes, "text/csv", f.FileName ?? $"riflo-{what}.csv");
        }
    }
}
