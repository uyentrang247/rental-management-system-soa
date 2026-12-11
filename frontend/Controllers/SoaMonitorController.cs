using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

[AutoValidateAntiforgeryToken]
public class SoaMonitorController(BackendApiClient api) : Controller
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken"))) context.Result = RedirectToAction("Login", "Auth");
        else if (HttpContext.Session.GetString("Role") != "ADMIN") context.Result = RedirectToAction("AccessDenied", "Auth");
        base.OnActionExecuting(context);
    }

    public async Task<IActionResult> Index(string? status, long? contractId, int page = 1)
    {
        if (status is not (null or "" or "RUNNING" or "SUCCEEDED" or "FAILED") || contractId is <= 0) return BadRequest();
        page = Math.Clamp(page, 1, 100000);
        using var response = await api.GetAsync($"/api/soa/operations?page={page}&status={status}&contractId={contractId}");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<SoaOperationPage>>();
        var model = result?.Data ?? new SoaOperationPage();
        model.FilterStatus = status;
        model.ContractId = contractId;
        return View(model);
    }
    public async Task<IActionResult> Details(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return NotFound();
        using var response = await api.GetAsync($"/api/soa/operations/{id}");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return NotFound();
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<SoaOperationDetail>>();
        return result?.Data is not null ? View(result.Data) : NotFound();
    }
    [HttpPost]
    public async Task<IActionResult> Recover(string id, string target)
    {
        if (!Guid.TryParseExact(id, "N", out _) || target is not ("ACTIVE" or "DRAFT")) return BadRequest();
        using var detailResponse = await api.GetAsync($"/api/soa/operations/{id}");
        detailResponse.EnsureSuccessStatusCode();
        var detail = (await detailResponse.Content.ReadFromJsonAsync<ApiResponse<SoaOperationDetail>>())?.Data;
        if (detail?.CanRecover != true)
        {
            TempData["SoaError"] = "Giao dịch không còn cho phép phục hồi. Hãy tải lại trạng thái.";
            return RedirectToAction(nameof(Details), new { id });
        }
        using var response = await api.PostAsync($"/api/contracts/{detail.Operation.ContractId}/recover?target={target}", new { });
        if (response.Headers.TryGetValues("X-Soa-Operation-Id", out var operationIds))
        {
            TempData[response.IsSuccessStatusCode ? "SoaSuccess" : "SoaError"] = response.IsSuccessStatusCode
                ? "Đã phục hồi. Đây là nhật ký của lần phục hồi mới."
                : "Phục hồi chưa thành công. Xem bước lỗi trong lần xử lý mới.";
            return RedirectToAction(nameof(Details), new { id = operationIds.First() });
        }
        TempData["SoaError"] = "Chưa phục hồi được, có thể hợp đồng đang được xử lý. Vui lòng tải lại trạng thái.";
        return RedirectToAction(nameof(Details), new { id });
    }
}
