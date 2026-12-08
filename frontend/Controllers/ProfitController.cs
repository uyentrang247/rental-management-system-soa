using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class ProfitController(BackendApiClient api) : Controller
{
    public async Task<IActionResult> Index(int? year, int? month)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken"))) return RedirectToAction("Login", "Auth");
        if (HttpContext.Session.GetString("Role") != "LANDLORD") return RedirectToAction("AccessDenied", "Auth");
        var today = DateTime.UtcNow.AddHours(7);
        var page = new ProfitPage { Year = year ?? today.Year, Month = month ?? today.Month };
        if (page.Year is < 2020 or > 2100 || page.Month is < 1 or > 12)
        {
            page.Error = "Chọn tháng từ 1 đến 12 và năm từ 2020 đến 2100.";
            return View(page);
        }
        try
        {
            using var response = await api.GetAsync($"/api/commerce/profit?year={page.Year}&month={page.Month}");
            if (response.StatusCode == HttpStatusCode.Unauthorized) return RedirectToAction("Login", "Auth");
            if (response.StatusCode == HttpStatusCode.Forbidden) return RedirectToAction("AccessDenied", "Auth");
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<ProfitPage>>();
            if (result is { Success: true, Data: not null }) page = result.Data;
            else page.Error = "Chưa tải được báo cáo. Vui lòng thử lại.";
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            page.Error = "Dịch vụ báo cáo đang gián đoạn. Vui lòng thử lại.";
        }
        return View(page);
    }
}
