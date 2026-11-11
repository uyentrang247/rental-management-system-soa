using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class ContractsController : Controller
{
    public IActionResult Index()
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction("Login", "Auth");
        if (role != "LANDLORD" && role != "ADMIN") return RedirectToAction("AccessDenied", "Auth");

        return View();
    }
}
