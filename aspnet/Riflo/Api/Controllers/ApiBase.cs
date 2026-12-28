using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Riflo.Services;

namespace Riflo.Api.Controllers
{
    // Base of every API controller: JSON answers, the signed-in user's id from the token,
    // and the same error shapes everywhere:
    //   400 { message: "err.key" }               one problem
    //   400 { errors: { Field: "err.key" } }     problems in a form
    // The API is called with a JWT (Authorization: Bearer), never with the site's cookie, so no antiforgery token is needed.
    // The API controllers have the same names as the site's (AgencyController, AdminController...): the "api" area keeps
    // the site's links and redirects (RedirectToAction) on the site's pages, never on an API address.
    [Area("api")]
    [ApiController]
    [IgnoreAntiforgeryToken]
    [Produces("application/json")]
    public abstract class ApiBase : ControllerBase
    {
        protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
        protected RequestText T => HttpContext.RequestServices.GetRequiredService<RequestText>();

        protected IActionResult Fail(string key, object? extra = null) => BadRequest(extra is null ? new { message = key } : new { message = key, extra });
        protected IActionResult FormErrors(Dictionary<string, string> errors) => BadRequest(new { errors });
        protected IActionResult Done(string? message = null, object? data = null) => Ok(new { message, data });

        protected static int? Minutes(string? hhmm)
        {
            if (hhmm == "24:00") return 1440;
            if (string.IsNullOrWhiteSpace(hhmm) || !TimeOnly.TryParse(hhmm, System.Globalization.CultureInfo.InvariantCulture, out var t)) return null;
            return t.Hour * 60 + t.Minute;
        }

        protected string PublicUrl(string publicId) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/t/{publicId}";
    }
}
