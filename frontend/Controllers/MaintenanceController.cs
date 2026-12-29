using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class MaintenanceController(BackendApiClient api) : Controller
{
    private const string Endpoint = "/api/commerce/maintenance-tickets";
    private string? Role => HttpContext.Session.GetString("Role");

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");
        if (Role is not ("TENANT" or "LANDLORD" or "ADMIN"))
            return RedirectToAction("AccessDenied", "Auth");

        var page = new MaintenancePage { IsTenant = Role == "TENANT" };
        var tickets = await SendAsync<List<MaintenanceTicketView>>(() => api.GetAsync(Endpoint));
        if (!tickets.Success)
            ViewData["MaintenanceError"] = tickets.Message;

        page.Tickets = tickets.Data ?? [];
        if (page.IsTenant)
        {
            var contracts = await SendAsync<List<CommerceContract>>(() => api.GetAsync("/api/commerce/contracts"));
            if (!contracts.Success)
                ViewData["MaintenanceError"] = contracts.Message;
            page.Contracts = contracts.Data ?? [];
        }

        return View(page);
    }

    [HttpGet]
    public async Task<IActionResult> Details(long id)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");
        if (Role is not ("TENANT" or "LANDLORD" or "ADMIN"))
            return RedirectToAction("AccessDenied", "Auth");

        var response = await SendAsync<MaintenanceTicketView>(() => api.GetAsync($"{Endpoint}/{id}"));
        if (response is { Success: true, Data: not null })
        {
            ViewData["IsTenant"] = Role == "TENANT";
            return View(response.Data);
        }

        TempData["MaintenanceError"] = response.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(long contractId, string description, string location)
    {
        if (Role != "TENANT")
            return RedirectToAction(nameof(Index));
        if (!ModelState.IsValid)
        {
            TempData["MaintenanceError"] = "Mô tả và vị trí sự cố là bắt buộc.";
            return RedirectToAction(nameof(Index));
        }

        var response = await SendAsync<MaintenanceTicketView>(() =>
            api.PostAsync(Endpoint, new { contractId, description, location }));
        if (response is { Success: true, Data: not null })
        {
            TempData["MaintenanceSuccess"] = "Đã gửi phiếu báo hỏng.";
            return RedirectToAction(nameof(Details), new { id = response.Data.Id });
        }

        TempData["MaintenanceError"] = response.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Accept(long id) => TransitionAsync(id, "LANDLORD", "accept", new { });

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Cancel(long id) => TransitionAsync(id, "TENANT", "cancel", new { });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(long id, decimal? repairCost, decimal? tenantCharge)
    {
        if (!ModelState.IsValid || repairCost is null || tenantCharge is null)
        {
            TempData["MaintenanceError"] = "Vui lòng nhập đầy đủ hai khoản chi phí.";
            return RedirectToAction(nameof(Details), new { id });
        }

        return await TransitionAsync(id, "LANDLORD", "resolve", new { repairCost, tenantCharge });
    }

    private async Task<IActionResult> TransitionAsync<T>(long id, string role, string action, T body)
    {
        if (Role != role)
            return RedirectToAction(nameof(Index));

        var response = await SendAsync<bool>(() => api.PostAsync($"{Endpoint}/{id}/{action}", body));
        TempData[response.Success ? "MaintenanceSuccess" : "MaintenanceError"] =
            response.Success ? "Đã cập nhật phiếu." : response.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    private static async Task<ApiResponse<T>> SendAsync<T>(Func<Task<HttpResponseMessage>> send)
    {
        try
        {
            using var response = await send();
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden &&
                response.Content.Headers.ContentType is null)
                return new() { Message = "Bạn chưa có quyền thực hiện thao tác này." };

            return await response.Content.ReadFromJsonAsync<ApiResponse<T>>() ??
                new() { Message = "Dịch vụ báo hỏng chưa trả về kết quả." };
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                           NotSupportedException or TaskCanceledException)
        {
            return new() { Message = "Chưa thể kết nối đến dịch vụ báo hỏng. Vui lòng thử lại." };
        }
    }
}
