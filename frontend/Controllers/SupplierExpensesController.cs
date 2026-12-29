using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class SupplierExpensesController(BackendApiClient api) : Controller
{
    private const string Endpoint = "/api/commerce/supplier-expenses";

    [HttpGet]
    public async Task<IActionResult> Edit(long id)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken"))) return RedirectToAction("Login", "Auth");
        if (HttpContext.Session.GetString("Role") != "LANDLORD") return RedirectToAction("AccessDenied", "Auth");
        using var response = await api.GetAsync($"{Endpoint}/{id}");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return NotFound();
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<SupplierExpenseView>>();
        return result?.Data is not null ? View(result.Data) : NotFound();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(long id, string period, string category, string supplierName, string paidOn, long amount, string? note)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD") return RedirectToAction("AccessDenied", "Auth");
        if (!ModelState.IsValid || !TryParsePeriod(period, out var selected) ||
            !DateOnly.TryParseExact(paidOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            TempData["ExpenseError"] = "Vui lòng kiểm tra kỳ, ngày chi và số tiền nhập.";
            return RedirectToAction(nameof(Edit), new { id });
        }
        var result = await SendAsync<SupplierExpenseView>(() => api.PutAsync($"{Endpoint}/{id}", new { year = selected.Year, month = selected.Month, category, supplierName, paidOn = date, amount, note }));
        TempData[result.Success ? "ExpenseSuccess" : "ExpenseError"] = result.Success ? "Đã cập nhật khoản chi." : result.Message;
        return result.Success ? RedirectToAction(nameof(Index), new { period }) : RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id, string period)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD") return RedirectToAction("AccessDenied", "Auth");
        var result = await SendAsync<bool>(() => api.DeleteAsync($"{Endpoint}/{id}"));
        TempData[result.Success ? "ExpenseSuccess" : "ExpenseError"] = result.Success ? "Đã xóa khoản chi." : result.Message;
        return RedirectToAction(nameof(Index), new { period });
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? period)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction("AccessDenied", "Auth");

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        ViewData["Today"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var selected = today;
        if (period is not null && !TryParsePeriod(period, out selected))
        {
            ViewData["ExpenseError"] = "Kỳ chi phí không hợp lệ.";
            return View(new SupplierExpensePeriodView(today.Year, today.Month, [], 0));
        }

        var response = await SendAsync<SupplierExpensePeriodView>(() =>
            api.GetAsync($"{Endpoint}?year={selected.Year}&month={selected.Month}"));
        if (!response.Success)
            ViewData["ExpenseError"] = response.Message;

        return View(response.Data ?? new SupplierExpensePeriodView(selected.Year, selected.Month, [], 0));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string period, string category, string supplierName,
        string paidOn, long amount, string? note)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction(nameof(Index));

        if (!ModelState.IsValid || !TryParsePeriod(period, out var selected) ||
            !DateOnly.TryParseExact(paidOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            TempData["ExpenseError"] = "Vui lòng kiểm tra kỳ, ngày chi và số tiền nhập.";
            return RedirectToAction(nameof(Index), new { period });
        }

        var result = await SendAsync<SupplierExpenseView>(() => api.PostAsync(Endpoint,
            new { year = selected.Year, month = selected.Month, category, supplierName, paidOn = date, amount, note }));
        TempData[result.Success ? "ExpenseSuccess" : "ExpenseError"] =
            result.Success ? "Đã ghi nhận khoản chi." : result.Message;
        return RedirectToAction(nameof(Index), new { period });
    }

    private static bool TryParsePeriod(string period, out DateOnly selected) =>
        DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selected);

    private static async Task<ApiResponse<T>> SendAsync<T>(Func<Task<HttpResponseMessage>> send)
    {
        try
        {
            using var response = await send();
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return new() { Message = "Bạn chưa có quyền truy cập chi phí nhà cung cấp." };

            return await response.Content.ReadFromJsonAsync<ApiResponse<T>>() ??
                new() { Message = "Dịch vụ chi phí chưa trả về kết quả." };
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                           NotSupportedException or TaskCanceledException)
        {
            return new() { Message = "Chưa thể kết nối đến dịch vụ chi phí. Vui lòng thử lại." };
        }
    }
}
