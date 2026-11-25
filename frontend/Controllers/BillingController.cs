using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RentalManagement.Frontend.Models;

namespace RentalManagement.Frontend.Controllers;

public class BillingController : Controller
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _billingBaseUrl;
    private readonly string _roomBaseUrl;
    private readonly string _contractBaseUrl;

    public BillingController(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _billingBaseUrl = configuration["ServiceUrls:BillingService"] ?? "http://localhost:5004";
        _roomBaseUrl = configuration["ServiceUrls:RoomService"] ?? "http://localhost:5002";
        _contractBaseUrl = configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003";
    }

    private HttpClient CreateAuthorizedClient()
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(_billingBaseUrl);
        var token = HttpContext.Session.GetString("AccessToken");
        if (!string.IsNullOrEmpty(token))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    private async Task<List<ExternalRoomOptionViewModel>> FetchRoomsAsync()
    {
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.BaseAddress = new Uri(_roomBaseUrl);
            client.DefaultRequestHeaders.Add("X-User-Role", "ADMIN");
            var res = await client.GetAsync("/api/rooms");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<RoomGridWrapper>>();
                return wrapper?.Data?.Rooms ?? new();
            }
        }
        catch { }
        return new();
    }

    private async Task<List<ExternalContractOptionViewModel>> FetchActiveContractsAsync()
    {
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.BaseAddress = new Uri(_contractBaseUrl);
            var res = await client.GetAsync("/api/contracts?status=ACTIVE");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<List<ExternalContractOptionViewModel>>>();
                return wrapper?.Data ?? new();
            }
        }
        catch { }
        return new();
    }

    private class RoomGridWrapper
    {
        public List<ExternalRoomOptionViewModel> Rooms { get; set; } = new();
    }

    [HttpGet("/Billing")]
    [HttpGet("/Billing/Index")]
    public Task<IActionResult> Index(string? tab = null, int? month = null, int? year = null, string? status = null)
    {
        if (tab == "meters")
            return Meters(month, year);

        return Invoices(month, year, status);
    }

    // ==================== TRANG 1: GHI CHỈ SỐ ĐIỆN - NƯỚC ====================
    [HttpGet("/Billing/Meters")]
    public async Task<IActionResult> Meters(int? month = null, int? year = null)
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token)) return RedirectToAction("Login", "Auth");

        var role = HttpContext.Session.GetString("Role") ?? "TENANT";
        if (role != "ADMIN" && role != "LANDLORD") return RedirectToAction(nameof(Invoices));

        ViewData["Title"] = "Ghi chỉ số Điện - Nước";
        var model = new BillingPageViewModel
        {
            ActiveTab = "meters",
            CurrentRole = role,
            FilterMonth = month,
            FilterYear = year
        };

        try
        {
            using var client = CreateAuthorizedClient();

            var q = new List<string>();
            if (month.HasValue) q.Add($"month={month.Value}");
            if (year.HasValue) q.Add($"year={year.Value}");
            var query = q.Count > 0 ? "?" + string.Join("&", q) : "";

            var meterResp = await client.GetAsync("/api/meter-readings" + query);
            if (meterResp.IsSuccessStatusCode)
            {
                var meterResult = await meterResp.Content.ReadFromJsonAsync<ApiResponse<List<MeterReadingViewModel>>>();
                model.MeterReadings = meterResult?.Data ?? new();
            }

            var invResp = await client.GetAsync("/api/invoices");
            if (invResp.IsSuccessStatusCode)
            {
                var invResult = await invResp.Content.ReadFromJsonAsync<ApiResponse<List<InvoiceViewModel>>>();
                model.Invoices = invResult?.Data ?? new();
            }
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Không thể kết nối đến Billing Service (:5004).";
        }

        model.Rooms = await FetchRoomsAsync();
        model.Rooms = await FetchRoomsAsync();
        model.ActiveContracts = await FetchActiveContractsAsync();
        return View("Meters", model);
    }

    // ==================== TRANG 2: HÓA ĐƠN & VIETQR ====================
    [HttpGet("/Billing/Invoices")]
    public async Task<IActionResult> Invoices(int? month = null, int? year = null, string? status = null)
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token)) return RedirectToAction("Login", "Auth");

        var role = HttpContext.Session.GetString("Role") ?? "TENANT";
        var isManager = role == "ADMIN" || role == "LANDLORD";

        ViewData["Title"] = "Hóa đơn & Thanh toán VietQR";
        var model = new BillingPageViewModel
        {
            ActiveTab = "invoices",
            CurrentRole = role,
            FilterMonth = month,
            FilterYear = year,
            FilterStatus = status
        };

        try
        {
            using var client = CreateAuthorizedClient();

            var q = new List<string>();
            if (month.HasValue) q.Add($"month={month.Value}");
            if (year.HasValue) q.Add($"year={year.Value}");
            if (!string.IsNullOrWhiteSpace(status)) q.Add($"status={status}");
            var query = q.Count > 0 ? "?" + string.Join("&", q) : "";

            var invResp = await client.GetAsync("/api/invoices" + query);
            if (invResp.IsSuccessStatusCode)
            {
                var invResult = await invResp.Content.ReadFromJsonAsync<ApiResponse<List<InvoiceViewModel>>>();
                model.Invoices = invResult?.Data ?? new();
            }

            if (isManager)
            {
                var meterResp = await client.GetAsync("/api/meter-readings");
                if (meterResp.IsSuccessStatusCode)
                {
                    var meterResult = await meterResp.Content.ReadFromJsonAsync<ApiResponse<List<MeterReadingViewModel>>>();
                    model.MeterReadings = meterResult?.Data ?? new();
                }
            }
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Không thể kết nối đến Billing Service (:5004).";
        }

        if (isManager)
        {
            model.Rooms = await FetchRoomsAsync();
            model.ActiveContracts = await FetchActiveContractsAsync();
        }

        return View("Invoices", model);
    }

    // ==================== CRUD CHỈ SỐ ĐIỆN NƯỚC ====================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordMeter(long roomId, string roomCode, int billingMonth, int billingYear, int electricityOld, int electricityNew, int waterOld, int waterNew)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.PostAsJsonAsync("/api/meter-readings", new
            {
                roomId,
                roomCode,
                billingMonth,
                billingYear,
                electricityOld,
                electricityNew,
                waterOld,
                waterNew
            });
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Ghi chỉ số thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Meters));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMeter(long id, int electricityOld, int electricityNew, int waterOld, int waterNew)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.PutAsJsonAsync($"/api/meter-readings/{id}", new
            {
                electricityOld,
                electricityNew,
                waterOld,
                waterNew
            });
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Cập nhật chỉ số thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Meters));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMeter(long id)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.DeleteAsync($"/api/meter-readings/{id}");
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Xóa chỉ số thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Meters));
    }

    // ==================== CRUD HÓA ĐƠN & THANH TOÁN ====================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateInvoice(long roomId, string roomCode, string tenantName, long? tenantUserId, int billingMonth, int billingYear, decimal monthlyRent, decimal electricityUnitPrice, decimal waterUnitPrice, decimal serviceCharge, string? notes)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.PostAsJsonAsync("/api/invoices/generate", new
            {
                roomId,
                roomCode,
                tenantName,
                tenantUserId,
                billingMonth,
                billingYear,
                monthlyRent,
                electricityUnitPrice,
                waterUnitPrice,
                serviceCharge,
                notes
            });
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Lập hóa đơn thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Invoices));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateBatchInvoices(int billingMonth, int billingYear, decimal defaultMonthlyRent, decimal defaultElectricityUnitPrice, decimal defaultWaterUnitPrice, decimal defaultServiceCharge, string? notes)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.PostAsJsonAsync("/api/invoices/generate-batch", new
            {
                billingMonth,
                billingYear,
                defaultMonthlyRent,
                defaultElectricityUnitPrice,
                defaultWaterUnitPrice,
                defaultServiceCharge,
                notes
            });
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Lập hóa đơn hàng loạt thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Invoices));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateInvoice(long id, decimal serviceCharge, string? notes)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.PutAsJsonAsync($"/api/invoices/{id}", new { serviceCharge, notes });
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Cập nhật hóa đơn thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Invoices));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteInvoice(long id)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.DeleteAsync($"/api/invoices/{id}");
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Xóa hóa đơn thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Invoices));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PayInvoice(long invoiceId, decimal amount, string paymentMethod, string? notes, string? idempotencyKey)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var key = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey;

            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
            {
                Content = JsonContent.Create(new { invoiceId, amount, paymentMethod, notes })
            };
            req.Headers.Add("IdempotencyKey", key);

            var resp = await client.SendAsync(req);
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] =
                result?.Message ?? "Ghi nhận thanh toán thất bại.";
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004).";
        }
        return RedirectToAction(nameof(Invoices));
    }

    [HttpGet("/Billing/PaymentHistory/{invoiceId:long}")]
    public async Task<IActionResult> GetPaymentHistory(long invoiceId)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.GetAsync($"/api/payments/invoice/{invoiceId}");
            var content = await resp.Content.ReadAsStringAsync();
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return Json(new { success = false, message = "Không tải được lịch sử thanh toán.", data = Array.Empty<object>() });
        }
    }
    [HttpGet("/Billing/PreviousMeter")]
    public async Task<IActionResult> GetPreviousMeter(long roomId, int month, int year)
    {
        try
        {
            using var client = CreateAuthorizedClient();
            var resp = await client.GetAsync($"/api/meter-readings/room/{roomId}");
            if (!resp.IsSuccessStatusCode)
            {
                return Json(new { success = false, message = $"Billing Service trả lỗi {(int)resp.StatusCode}", data = (object?)null });
            }

            var wrapper = await resp.Content.ReadFromJsonAsync<ApiResponse<List<MeterReadingViewModel>>>();
            MeterReadingViewModel? prev = null;

            if (wrapper?.Data != null)
            {
                foreach (var m in wrapper.Data)
                {
                    var isBefore = m.BillingYear < year || (m.BillingYear == year && m.BillingMonth < month);
                    if (!isBefore) continue;

                    if (prev == null ||
                        m.BillingYear > prev.BillingYear ||
                        (m.BillingYear == prev.BillingYear && m.BillingMonth > prev.BillingMonth))
                    {
                        prev = m;
                    }
                }
            }

            return Json(new { success = true, data = prev });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message, data = (object?)null });
        }
    }
}