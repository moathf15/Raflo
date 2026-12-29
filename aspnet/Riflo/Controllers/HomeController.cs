using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Riflo.Controllers
{
    public class HomeController : BaseController
    {
        public async Task<IActionResult> Index()
        {
            if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", HomeFor(User.FindFirstValue(ClaimTypes.Role)));
            // a new installation with no admin yet: open the first-admin page (from this computer only)
            if (HttpContext.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip))
            {
                var r = await Api.GetAsync<JsonElement>("api/Auth/Setup");
                if (r.Ok && r.Data.GetProperty("needed").GetBoolean()) return RedirectToAction("Setup", "Account");
            }
            return View();
        }

        [Route("privacy")]
        public IActionResult Privacy() => View();

        [Route("error/{code?}")]
        public IActionResult Error([FromRoute] int? code)
        {
            ViewData["Code"] = code ?? 500;
            Response.StatusCode = code ?? 500;
            return View();
        }
    }
}
