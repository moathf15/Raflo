using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Riflo.Web.Data;

namespace Riflo.Web.Controllers;

public class HomeController : BaseController
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", AccountController.HomeFor(User.FindFirstValue(ClaimTypes.Role) ?? Roles.Pilgrim));
        return View();
    }

    [Route("privacy")]
    public IActionResult Privacy() => View();

    [Route("error/{code?}")]
    public IActionResult Error(int? code)
    {
        ViewData["Code"] = code ?? 500;
        Response.StatusCode = code ?? 500;
        return View();
    }
}
