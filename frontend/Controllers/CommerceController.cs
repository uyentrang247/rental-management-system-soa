using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class CommerceController(BackendApiClient api) : Controller
{
    public async Task<IActionResult> Index(long? contractId, string? tab, int productPage = 1, int orderPage = 1, string? status = null)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");
        if (tab == "tickets") return RedirectToAction("Index", "Maintenance");
        if (tab == "profit") return RedirectToAction("Index", "Profit");
        if (!string.IsNullOrEmpty(tab)) return NotFound();

        var role = HttpContext.Session.GetString("Role");
        if (role == "ADMIN")
        {
            if (productPage is < 1 or > 100000 || orderPage is < 1 or > 100000) return BadRequest();
            var result = await SendAsync<CommerceMonitorPage>(() => api.GetAsync($"/api/commerce/monitor?productPage={productPage}&orderPage={orderPage}"));
            var monitor = result.Data ?? new CommerceMonitorPage { ProductPage = productPage, OrderPage = orderPage };
            if (!result.Success || result.Data is null) monitor.Error = string.IsNullOrWhiteSpace(result.Message)
                ? "Chưa tải được dữ liệu giám sát. Vui lòng thử lại." : result.Message;
            return View("Monitor", monitor);
        }
        var page = new CommercePage { IsLandlord = role == "LANDLORD" };
        if (role is not ("LANDLORD" or "TENANT")) return RedirectToAction("AccessDenied", "Auth");

        if (page.IsLandlord)
        {
            page.Products = await LoadAsync<CommerceProduct>("/api/commerce/products", page);
            if (orderPage is < 1 or > 100000 || status is not (null or "" or "PAID" or "UNPAID")) return BadRequest();
            page.OrderPage = orderPage;
            page.Status = status;
            var orders = await SendAsync<CommerceOrderPage>(() => api.GetAsync($"/api/commerce/orders/paged?page={orderPage}&status={status}"));
            if (!orders.Success || orders.Data is null) page.Error = string.IsNullOrWhiteSpace(orders.Message) ? "Chưa tải được đơn dịch vụ." : orders.Message;
            else { page.Orders = orders.Data.Items; page.OrderTotal = orders.Data.TotalCount; }
        }
        else
        {
            page.Contracts = await LoadAsync<CommerceContract>("/api/commerce/contracts", page);
            page.ContractId = contractId ?? (page.Contracts.Count == 1 ? page.Contracts[0].Id : null);
            if (page.ContractId is long selectedId)
                page.Products = await LoadAsync<CommerceProduct>($"/api/commerce/catalog?contractId={selectedId}", page);
        }

        return View(page);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Collect(long id, int orderPage = 1, string? status = null)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD") return RedirectToAction("AccessDenied", "Auth");
        var result = await SendAsync<bool>(() => api.PostAsync($"/api/commerce/orders/{id}/collect", new { }));
        TempData[result.Success ? "CommerceSuccess" : "CommerceError"] = result.Success ? "Đã xác nhận thu tiền dịch vụ." : result.Message;
        return RedirectToAction(nameof(Index), new { orderPage = Math.Clamp(orderPage, 1, 100000), status = status is "PAID" or "UNPAID" ? status : null });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveProduct(long? id, string name, decimal unitPrice, decimal costPrice, int stockQuantity)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction("Index");
        if (!ModelState.IsValid)
        {
            TempData["CommerceError"] = "Dữ liệu mặt hàng không hợp lệ.";
            return RedirectToAction("Index");
        }

        var request = new { name, unitPrice, costPrice, stockQuantity };
        var result = await SendAsync<CommerceProduct>(() => id is long productId
            ? api.PutAsync($"/api/commerce/products/{productId}", request)
            : api.PostAsync("/api/commerce/products", request));
        TempData[result.Success ? "CommerceSuccess" : "CommerceError"] =
            result.Success ? "Đã lưu mặt hàng." : result.Message;
        return RedirectToAction("Index");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PlaceOrder(long contractId, long productId, int quantity)
    {
        if (HttpContext.Session.GetString("Role") != "TENANT")
            return RedirectToAction("Index");
        if (!ModelState.IsValid)
        {
            TempData["CommerceError"] = "Số lượng đặt không hợp lệ.";
            return RedirectToAction("Index", new { contractId });
        }

        var result = await SendAsync<CommerceReceipt>(() =>
            api.PostAsync("/api/commerce/orders", new { contractId, productId, quantity }));
        if (result is { Success: true, Data: not null })
            TempData["CommerceSuccess"] = $"Đã đặt đơn #{result.Data.Id}. Tổng tiền {result.Data.TotalAmount:N0} đ.";
        else
            TempData["CommerceError"] = result.Message;
        return RedirectToAction("Index", new { contractId });
    }

    private async Task<List<T>> LoadAsync<T>(string endpoint, CommercePage page)
    {
        var result = await SendAsync<List<T>>(() => api.GetAsync(endpoint));
        if (!result.Success)
            page.Error = result.Message;
        return result.Data ?? [];
    }

    private static async Task<ApiResponse<T>> SendAsync<T>(Func<Task<HttpResponseMessage>> send)
    {
        try
        {
            using var response = await send();
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden &&
                response.Content.Headers.ContentType is null)
                return new() { Message = "Bạn chưa có quyền thực hiện thao tác này. Vui lòng đăng nhập lại." };

            var result = await response.Content.ReadFromJsonAsync<ApiResponse<T>>();
            if (result is not null)
                return result;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                           NotSupportedException or TaskCanceledException)
        {
            return new() { Message = "Chưa thể kết nối đến dịch vụ tiện ích. Vui lòng thử lại." };
        }

        return new() { Message = "Dịch vụ tiện ích chưa trả về kết quả." };
    }
}
