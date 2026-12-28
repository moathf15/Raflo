using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Riflo.Web.Services;

namespace Riflo.Web.Controllers;

public abstract class BaseController : Controller
{
    protected RequestText T => HttpContext.RequestServices.GetRequiredService<RequestText>();
    protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");

    protected void Flash(string key, string kind = "success") { TempData["flash"] = key; TempData["flashKind"] = kind; }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        ViewData["T"] = T;
        base.OnActionExecuting(context);
    }

    protected static int? Minutes(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm) || !TimeOnly.TryParse(hhmm, System.Globalization.CultureInfo.InvariantCulture, out var t)) return null;
        return t.Hour * 60 + t.Minute;
    }

    /// <summary>Only local return paths, never another site.</summary>
    protected IActionResult LocalOr(string? returnUrl, string action, string controller) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(action, controller);
}
