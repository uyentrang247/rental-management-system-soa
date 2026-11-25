using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class TenantsController : Controller
{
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
        if (!ModelState.IsValid) return View(model);

        var response = await _apiClient.PostAsync("/api/tenants", model);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<TenantViewModel>>();

        if (response.IsSuccessStatusCode && apiRes?.Success == true)
        {
            TempData["Success"] = apiRes.Message;
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Error = apiRes?.Message ?? "Không thể thêm khách thuê.";
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var response = await _apiClient.DeleteAsync($"/api/tenants/{id}");
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = apiRes?.Message ?? "Thao tác hoàn tất.";
        return RedirectToAction(nameof(Index));
    }
}