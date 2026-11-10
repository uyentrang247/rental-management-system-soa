using Microsoft.AspNetCore.Mvc;

namespace RentalManagement.Frontend.Controllers;

public class ContractsController : Controller
{
    public IActionResult Index()
    {
        ViewData["Title"] = "Quản lý Hợp Đồng";
        return View();
    }
}

