using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class RoomsController : Controller
{
    public IActionResult Index()
    {
        ViewData["Title"] = "Quản lý Phòng Trọ";
        return View();
    }
}

