using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class AuthController : Controller
{
    public IActionResult Login()
    {
        ViewData["Title"] = "Đăng Nhập";
        return View();
    }
}

