using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

[AutoValidateAntiforgeryToken]
public class TenantsController : Controller
{
    public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            context.Result = RedirectToAction("Login", "Auth");
        else if (HttpContext.Session.GetString("Role") is not ("ADMIN" or "LANDLORD"))
            context.Result = RedirectToAction("AccessDenied", "Auth");
        base.OnActionExecuting(context);
    }

    private readonly BackendApiClient _apiClient;

    public TenantsController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<IActionResult> Index(string? keyword)
    {
        var endpoint = string.IsNullOrWhiteSpace(keyword)
            ? "/api/tenants"
            : $"/api/tenants?keyword={System.Uri.EscapeDataString(keyword)}";

        var result = await _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>(endpoint);
        ViewBag.Keyword = keyword;
        return View(result?.Data ?? new List<TenantViewModel>());
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new TenantViewModel { LandlordId = 1 });
    }

    [HttpPost]
    public async Task<IActionResult> Create(TenantViewModel model)
    {
        var today = DateTime.UtcNow.AddHours(7).Date;
        if (model.DateOfBirth is null)
            ModelState.AddModelError(nameof(model.DateOfBirth), "Vui lòng nhập ngày sinh.");
        else if (model.DateOfBirth > today.AddYears(-18) || model.DateOfBirth < today.AddYears(-120))
            ModelState.AddModelError(nameof(model.DateOfBirth), "Ngày sinh không hợp lệ: khách đứng tên hợp đồng phải đủ 18 tuổi.");
        if (!ModelState.IsValid) return View(model);

        var response = await _apiClient.PostAsync("/api/tenants", model);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<TenantViewModel>>();

        if (response.IsSuccessStatusCode && apiRes?.Success == true)
        {
            TempData["Success"] = apiRes.Message;
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Error = string.IsNullOrWhiteSpace(apiRes?.Message)
            ? "Không thể thêm khách thuê. Vui lòng kiểm tra CCCD, số điện thoại và email."
            : apiRes.Message;
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        using var response = await _apiClient.DeleteAsync($"/api/tenants/{id}");
        string? message = null;
        try { message = (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())?.Message; }
        catch (System.Text.Json.JsonException) { } // 401/403 không có nội dung
        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = message ?? "Không thể xóa hồ sơ khách thuê này.";
        return RedirectToAction(nameof(Index));
    }
}
