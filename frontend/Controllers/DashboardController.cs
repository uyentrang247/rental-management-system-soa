using System;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class DashboardController : Controller
{
    private readonly BackendApiClient _apiClient;

    public DashboardController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<IActionResult> Index()
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token))
        {
            return RedirectToAction("Login", "Auth");
        }

        var role = HttpContext.Session.GetString("Role");
        if (role == "TENANT")
        {
            return RedirectToAction(nameof(TenantHome));
        }

        var summary = new DashboardSummaryViewModel();
        try
        {
            var response = await _apiClient.GetAsync("/api/dashboard/summary");
            if (response.IsSuccessStatusCode)
            {
                var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<DashboardSummaryViewModel>>();
                if (apiResult?.Data != null)
                {
                    summary = apiResult.Data;
                }
            }
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Không thể kết nối đến Backend API để tải thống kê.";
        }

        return View(summary);
    }

    public async Task<IActionResult> SystemHealth()
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(role)) return RedirectToAction("Login", "Auth");
        if (role != "ADMIN") return RedirectToAction("AccessDenied", "Auth");

        var summary = new DashboardSummaryViewModel();
        try
        {
            var response = await _apiClient.GetAsync("/api/dashboard/summary");
            if (response.IsSuccessStatusCode)
            {
                var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<DashboardSummaryViewModel>>();
                if (apiResult?.Data != null) summary = apiResult.Data;
            }
        }
        catch (Exception)
        {
            ViewBag.ErrorMessage = "Lỗi kết nối API.";
        }

        return View(summary);
    }

    public IActionResult TenantHome()
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token))
        {
            return RedirectToAction("Login", "Auth");
        }

        return View();
    }
}
