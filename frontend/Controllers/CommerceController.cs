using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class CommerceController : Controller
{
    public IActionResult Index()
    {
        ViewData["Title"] = "Dịch Vụ & Lãi/Lỗ";
        return View();
    }
}

