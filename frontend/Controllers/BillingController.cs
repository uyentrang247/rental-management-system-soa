using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class BillingController : Controller
{
    public IActionResult Index()
    {
        ViewData["Title"] = "Điện Nước & Hóa Đơn VietQR";
        return View();
    }
}

