using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

[AutoValidateAntiforgeryToken]
public class ContractsController : Controller
{
    public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            context.Result = RedirectToAction("Login", "Auth");
        else if (role is not ("ADMIN" or "LANDLORD" or "TENANT") ||
                 (role == "TENANT" && context.ActionDescriptor.RouteValues["action"] is not ("Index" or "Details")))
            context.Result = RedirectToAction("AccessDenied", "Auth");
        base.OnActionExecuting(context);
    }

    private readonly BackendApiClient _apiClient;

    public ContractsController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<IActionResult> Index(string? status, int page = 1)
    {
        var endpoint = string.IsNullOrWhiteSpace(status)
            ? "/api/contracts"
            : $"/api/contracts?status={status}";

        page = Math.Clamp(page, 1, 100000);
        endpoint += (endpoint.Contains('?') ? "&" : "?") + $"page={page}&pageSize=20";
        using var response = await _apiClient.GetAsync(endpoint);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return RedirectToAction("Login", "Auth");
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) return RedirectToAction("AccessDenied", "Auth");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<List<ContractViewModel>>>();
        ViewBag.Page = page;
        ViewBag.HasNext = response.Headers.TryGetValues("X-Has-Next", out var values) && values.Contains("true");
        ViewBag.Status = status;
        return View(result?.Data ?? new List<ContractViewModel>());
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var tenantsRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>("/api/tenants");
        ViewBag.Tenants = tenantsRes?.Data ?? new List<TenantViewModel>();
        return View(new CreateContractRequest());
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateContractRequest model)
    {
        if (!ModelState.IsValid)
        {
            var tenantsRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>("/api/tenants");
            ViewBag.Tenants = tenantsRes?.Data ?? new List<TenantViewModel>();
            return View(model);
        }

        var response = await _apiClient.PostAsync("/api/contracts", model);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<ContractViewModel>>();

        if (response.IsSuccessStatusCode && apiRes?.Success == true)
        {
            TempData["Success"] = apiRes.Message;
            return RedirectToAction(nameof(Details), new { id = apiRes.Data?.Id });
        }

        ViewBag.Error = apiRes?.Message ?? "Tạo hợp đồng thất bại.";
        var listRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>("/api/tenants");
        ViewBag.Tenants = listRes?.Data ?? new List<TenantViewModel>();
        return View(model);
    }

    public async Task<IActionResult> Details(int id)
    {
        var contractRes = await _apiClient.GetFromJsonAsync<ApiResponse<ContractViewModel>>($"/api/contracts/{id}");
        if (contractRes?.Data == null)
        {
            TempData["Error"] = "Không tìm thấy hợp đồng.";
            return RedirectToAction(nameof(Index));
        }

        var membersRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractMemberViewModel>>>($"/api/contracts/{id}/members");
        contractRes.Data.Members = membersRes?.Data ?? new List<ContractMemberViewModel>();
        return View(contractRes.Data);
    }

    [HttpPost]
    public async Task<IActionResult> AddMember(int contractId, int roomMaxOccupants, AddMemberRequest request)
    {
        var response = await _apiClient.PostAsync($"/api/contracts/{contractId}/members?roomMaxOccupants={roomMaxOccupants}", request);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();

        TempData[response.IsSuccessStatusCode && apiRes?.Success == true ? "Success" : "Error"] =
            apiRes?.Message ?? "Không thể thêm người ở ghép.";
        return RedirectToAction(nameof(Details), new { id = contractId });
    }

    [HttpPost]
    public async Task<IActionResult> RemoveMember(int contractId, int memberId)
    {
        var response = await _apiClient.DeleteAsync($"/api/contracts/{contractId}/members/{memberId}");
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();

        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = apiRes?.Message ?? "Đã xóa thành viên.";
        return RedirectToAction(nameof(Details), new { id = contractId });
    }

    [HttpPost]
    public async Task<IActionResult> Activate(int id)
    {
        var response = await _apiClient.PostAsync($"/api/contracts/{id}/activate", new { });
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();

        TempData[response.IsSuccessStatusCode && apiRes?.Success == true ? "Success" : "Error"] =
            apiRes?.Message ?? "Kích hoạt hợp đồng thất bại.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Recover(int id, string target)
    {
        if (HttpContext.Session.GetString("Role") != "ADMIN") return RedirectToAction("AccessDenied", "Auth");
        if (target is not ("ACTIVE" or "DRAFT")) return BadRequest();
        using var response = await _apiClient.PostAsync($"/api/contracts/{id}/recover?target={target}", new { });
        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = response.IsSuccessStatusCode
            ? "Đã phục hồi trạng thái Room/Auth và hợp đồng."
            : "Chưa phục hồi được. Vui lòng kiểm tra dịch vụ và thử lại.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Terminate(int id, TerminateContractRequest request)
    {
        if (HttpContext.Session.GetString("Role") is not ("ADMIN" or "LANDLORD"))
            return RedirectToAction("AccessDenied", "Auth");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Thông tin thanh lý không hợp lệ. Vui lòng kiểm tra lại.";
            return RedirectToAction(nameof(Details), new { id });
        }
        var response = await _apiClient.PostAsync($"/api/contracts/{id}/terminate", request);
        if (!response.IsSuccessStatusCode && response.Content.Headers.ContentLength == 0)
        {
            TempData["Error"] = "Không thể thanh lý. Vui lòng kiểm tra quyền truy cập và đăng nhập lại.";
            return RedirectToAction(nameof(Details), new { id });
        }
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();

        TempData[response.IsSuccessStatusCode && apiRes?.Success == true ? "Success" : "Error"] =
            apiRes?.Message ?? "Thanh lý hợp đồng thất bại.";
        return RedirectToAction(nameof(Details), new { id });
    }
}
