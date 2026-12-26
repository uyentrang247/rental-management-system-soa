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
    private readonly bool _enableDemoWebhook;

    public BillingController(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _billingBaseUrl = configuration["ServiceUrls:BillingService"] ?? "http://localhost:5004";
        _roomBaseUrl = configuration["ServiceUrls:RoomService"] ?? "http://localhost:5002";
        _contractBaseUrl = configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003";
        _enableDemoWebhook = configuration.GetValue<bool>("Payments:EnableDemoWebhook");
    }

    private string? AccessToken => HttpContext.Session.GetString("AccessToken");
    private string CurrentRole => HttpContext.Session.GetString("Role") ?? string.Empty;
    private bool IsLoggedIn => !string.IsNullOrEmpty(AccessToken);
    private bool IsManager => CurrentRole is "ADMIN" or "LANDLORD";

    private IActionResult? RequireManager() =>
        !IsLoggedIn ? RedirectToAction("Login", "Auth") : (!IsManager ? RedirectToAction("AccessDenied", "Auth") : null);

    private HttpClient CreateClient(string? baseUrl = null)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(baseUrl ?? _billingBaseUrl);
        if (!string.IsNullOrEmpty(AccessToken))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        return client;
    }

    private static async Task<T?> GetDataAsync<T>(HttpClient client, string url) where T : class
    {
        using var resp = await client.GetAsync(url);
        if (!resp.IsSuccessStatusCode) return null;
        var wrapper = await resp.Content.ReadFromJsonAsync<ApiResponse<T>>();
        return wrapper?.Data;
    }

    private async Task<IActionResult> SendActionAsync(Func<HttpClient, Task<HttpResponseMessage>> call, string failMsg, string redirect)
    {
        if (RequireManager() is { } denied) return denied;
        try
        {
            using var client = CreateClient();
            using var resp = await call(client);
            var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode && result?.Success == true ? "SuccessMessage" : "ErrorMessage"] = result?.Message ?? failMsg;
        }
        catch { TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004)."; }
        return RedirectToAction(redirect);
    }

    private async Task LoadRoomAndContractsAsync(BillingPageViewModel model)
    {
        try
        {
            using var roomClient = CreateClient(_roomBaseUrl);
            model.Rooms = (await GetDataAsync<RoomGridWrapper>(roomClient, "/api/rooms"))?.Rooms ?? new();
        }
        catch { }

        try
        {
            using var ctClient = CreateClient(_contractBaseUrl);
            model.ActiveContracts = await GetDataAsync<List<ExternalContractOptionViewModel>>(ctClient, "/api/contracts?status=ACTIVE") ?? new();
        }
        catch { }
    }

    private class RoomGridWrapper { public List<ExternalRoomOptionViewModel> Rooms { get; set; } = new(); }

    [HttpGet("/Billing"), HttpGet("/Billing/Index")]
    public Task<IActionResult> Index(string? tab = null, int? month = null, int? year = null, string? status = null, long? roomId = null, long? branchId = null) =>
        tab == "meters" ? Meters(month, year, branchId) : Invoices(month, year, status, roomId, branchId);

    [HttpGet("/Billing/Meters")]
    public async Task<IActionResult> Meters(int? month = null, int? year = null, long? branchId = null)
    {
        if (!IsLoggedIn) return RedirectToAction("Login", "Auth");
        if (!IsManager) return RedirectToAction(nameof(Invoices));

        ViewData["Title"] = "Ghi chỉ số Điện - Nước";
        var model = new BillingPageViewModel
        {
            ActiveTab = "meters",
            CurrentRole = CurrentRole,
            FilterMonth = month,
            FilterYear = year,
            FilterBranchId = branchId
        };
        try
        {
            using var client = CreateClient();
            var q = new List<string>();
            if (month.HasValue) q.Add($"month={month.Value}");
            if (year.HasValue) q.Add($"year={year.Value}");
            var query = q.Count > 0 ? "?" + string.Join("&", q) : "";

            model.MeterReadings = await GetDataAsync<List<MeterReadingViewModel>>(client, "/api/meter-readings" + query) ?? new();
            model.Invoices = await GetDataAsync<List<InvoiceViewModel>>(client, "/api/invoices") ?? new();
        }
        catch { TempData["ErrorMessage"] = "Không thể kết nối đến Billing Service (:5004)."; }

        await LoadRoomAndContractsAsync(model);
        if (branchId is > 0 && model.Rooms.Count > 0)
        {
            var branchRoomIds = model.Rooms
                .Where(r => r.BranchId == branchId.Value)
                .Select(r => r.Id)
                .ToHashSet();
            model.MeterReadings = model.MeterReadings.Where(m => branchRoomIds.Contains(m.RoomId)).ToList();
        }
        return View("Meters", model);
    }

    [HttpGet("/Billing/Invoices")]
    public async Task<IActionResult> Invoices(int? month = null, int? year = null, string? status = null, long? roomId = null, long? branchId = null)
    {
        if (!IsLoggedIn) return RedirectToAction("Login", "Auth");

        ViewData["Title"] = "Hóa đơn & Thanh toán VietQR";
        ViewData["EnableDemoWebhook"] = _enableDemoWebhook;
        var model = new BillingPageViewModel
        {
            ActiveTab = "invoices",
            CurrentRole = CurrentRole,
            FilterMonth = month,
            FilterYear = year,
            FilterBranchId = branchId,
            FilterStatus = status,
            FilterRoomId = roomId
        };

        try
        {
            using var client = CreateClient();
            var q = new List<string>();
            if (month.HasValue) q.Add($"month={month.Value}");
            if (year.HasValue) q.Add($"year={year.Value}");
            if (!string.IsNullOrWhiteSpace(status)) q.Add($"status={Uri.EscapeDataString(status)}");
            if (roomId.HasValue && roomId.Value > 0) q.Add($"roomId={roomId.Value}");
            var query = q.Count > 0 ? "?" + string.Join("&", q) : "";

            model.Invoices = await GetDataAsync<List<InvoiceViewModel>>(client, "/api/invoices" + query) ?? new();
            if (IsManager)
            {
                var allInvoices = q.Count == 0
                    ? model.Invoices
                    : (await GetDataAsync<List<InvoiceViewModel>>(client, "/api/invoices") ?? model.Invoices);
                model.AllInvoicedKeys = allInvoices
                    .Select(i => $"{i.RoomId}-{i.BillingMonth}-{i.BillingYear}")
                    .ToHashSet();

                model.MeterReadings = await GetDataAsync<List<MeterReadingViewModel>>(client, "/api/meter-readings") ?? new();
                model.ReminderLogs = await GetDataAsync<List<InvoiceReminderLogViewModel>>(client, "/api/invoices/reminder-logs") ?? new();
                model.BillingSettings = await GetDataAsync<LandlordBillingSettingsViewModel>(client, "/api/billing/pricing");
                if (CurrentRole == "LANDLORD")
                    model.BankAccount = await GetDataAsync<LandlordBankAccountViewModel>(client, "/api/billing/bank-account");
            }
        }
        catch { TempData["ErrorMessage"] = "Không thể kết nối đến Billing Service (:5004)."; }

        if (IsManager)
        {
            await LoadRoomAndContractsAsync(model);
            if (branchId is > 0 && model.Rooms.Count > 0)
            {
                var branchRoomIds = model.Rooms
                    .Where(r => r.BranchId == branchId.Value)
                    .Select(r => r.Id)
                    .ToHashSet();
                model.Invoices = model.Invoices.Where(i => branchRoomIds.Contains(i.RoomId)).ToList();
            }
        }
        return View("Invoices", model);
    }

    // ==================== CHỈ SỐ ĐIỆN NƯỚC ====================
    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RecordMeter(long roomId, string roomCode, int billingMonth, int billingYear, int electricityOld, int electricityNew, int waterOld, int waterNew) =>
        SendActionAsync(c => c.PostAsJsonAsync("/api/meter-readings", new { roomId, roomCode, billingMonth, billingYear, electricityOld, electricityNew, waterOld, waterNew }), "Ghi chỉ số thất bại.", nameof(Meters));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateMeter(long id, int electricityOld, int electricityNew, int waterOld, int waterNew) =>
        SendActionAsync(c => c.PutAsJsonAsync($"/api/meter-readings/{id}", new { electricityOld, electricityNew, waterOld, waterNew }), "Cập nhật chỉ số thất bại.", nameof(Meters));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteMeter(long id) =>
        SendActionAsync(c => c.DeleteAsync($"/api/meter-readings/{id}"), "Xóa chỉ số thất bại.", nameof(Meters));

    // ==================== HÓA ĐƠN, THANH TOÁN, WEBHOOK, NHẮC NỢ & STK ====================
    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> GenerateInvoice(long roomId, string roomCode, string tenantName, long? tenantUserId, int billingMonth, int billingYear, decimal monthlyRent, decimal electricityUnitPrice, decimal waterUnitPrice, decimal serviceCharge, string? notes) =>
        SendActionAsync(c => c.PostAsJsonAsync("/api/invoices/generate", new { roomId, roomCode, tenantName, tenantUserId, billingMonth, billingYear, monthlyRent, electricityUnitPrice, waterUnitPrice, serviceCharge, notes }), "Lập hóa đơn thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> GenerateBatchInvoices(int billingMonth, int billingYear, decimal defaultMonthlyRent, decimal defaultElectricityUnitPrice, decimal defaultWaterUnitPrice, decimal defaultServiceCharge, string? notes) =>
        SendActionAsync(c => c.PostAsJsonAsync("/api/invoices/generate-batch", new { billingMonth, billingYear, defaultMonthlyRent, defaultElectricityUnitPrice, defaultWaterUnitPrice, defaultServiceCharge, notes }), "Lập hóa đơn hàng loạt thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateInvoice(long id, decimal serviceCharge, string? notes) =>
        SendActionAsync(c => c.PutAsJsonAsync($"/api/invoices/{id}", new { serviceCharge, notes }), "Cập nhật hóa đơn thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteInvoice(long id) =>
        SendActionAsync(c => c.DeleteAsync($"/api/invoices/{id}"), "Xóa hóa đơn thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> PayInvoice(long invoiceId, decimal amount, string paymentMethod, string? notes, string? idempotencyKey, string? bankTransactionReference, DateTime? bankTransferredAt) =>
        SendActionAsync(c =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments") { Content = JsonContent.Create(new { invoiceId, amount, paymentMethod, notes, bankTransactionReference, bankTransferredAt }) };
            req.Headers.Add("IdempotencyKey", string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey);
            return c.SendAsync(req);
        }, "Ghi nhận thanh toán thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SimulateWebhook(long invoiceId, decimal? amount, string? transactionId) =>
        _enableDemoWebhook
            ? SendActionAsync(c => c.PostAsJsonAsync("/api/payments/simulate-webhook", new { invoiceId, amount, transactionId }), "Mô phỏng webhook thất bại.", nameof(Invoices))
            : Task.FromResult<IActionResult>(NotFound());

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SendReminder(long invoiceId, string recipientMode, string? recipientEmail, string? customNote) =>
        SendActionAsync(c => c.PostAsJsonAsync($"/api/invoices/{invoiceId}/remind", new { recipientMode, recipientEmail, customNote }), "Gửi nhắc nợ thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SaveBankAccount(string bankId, string accountNo, string accountName) =>
        CurrentRole != "LANDLORD"
            ? Task.FromResult<IActionResult>(IsLoggedIn ? RedirectToAction("AccessDenied", "Auth") : RedirectToAction("Login", "Auth"))
            : SendActionAsync(c => c.PutAsJsonAsync("/api/billing/bank-account", new { bankId, accountNo, accountName }), "Lưu STK ngân hàng thất bại.", nameof(Invoices));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> SaveBillingSettings(decimal electricityUnitPrice, decimal waterUnitPrice, decimal defaultServiceCharge) =>
        CurrentRole != "LANDLORD"
            ? Task.FromResult<IActionResult>(IsLoggedIn ? RedirectToAction("AccessDenied", "Auth") : RedirectToAction("Login", "Auth"))
            : SendActionAsync(c => c.PutAsJsonAsync("/api/billing/pricing", new { electricityUnitPrice, waterUnitPrice, defaultServiceCharge }), "Lưu biểu giá điện nước thất bại.", nameof(Invoices));

    [HttpGet("/Billing/BatchInvoicePreview")]
    public async Task<IActionResult> GetBatchInvoicePreview(int month, int year, long? branchId = null)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        if (!IsManager) return StatusCode(403, new { success = false, message = "Bạn không có quyền truy cập chức năng này." });
        try
        {
            using var client = CreateClient();
            var url = $"/api/invoices/batch-preview?month={month}&year={year}" + (branchId is > 0 ? $"&branchId={branchId.Value}" : "");
            using var resp = await client.GetAsync(url);
            var body = await resp.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)resp.StatusCode,
                Content = string.IsNullOrWhiteSpace(body)
                    ? "{\"success\":false,\"message\":\"Không tải được danh sách phòng chờ lập hóa đơn.\"}"
                    : body,
                ContentType = "application/json; charset=utf-8"
            };
        }
        catch
        {
            return StatusCode(503, new { success = false, message = "Lỗi kết nối Billing Service (:5004)." });
        }
    }

    [HttpPost("/Billing/GenerateSelectedInvoices"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateSelectedInvoices([FromBody] GenerateSelectedInvoicesRequest? request)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        if (!IsManager) return StatusCode(403, new { success = false, message = "Bạn không có quyền lập hóa đơn." });
        if (request == null || request.Items == null || request.Items.Count == 0)
            return BadRequest(new { success = false, message = "Vui lòng chọn ít nhất 1 phòng để phát hành hóa đơn." });

        try
        {
            using var client = CreateClient();
            using var resp = await client.PostAsJsonAsync("/api/invoices/generate-batch", request);
            var body = await resp.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)resp.StatusCode,
                Content = string.IsNullOrWhiteSpace(body)
                    ? "{\"success\":false,\"message\":\"Lập hóa đơn thất bại.\"}"
                    : body,
                ContentType = "application/json; charset=utf-8"
            };
        }
        catch
        {
            return StatusCode(503, new { success = false, message = "Lỗi kết nối Billing Service (:5004)." });
        }
    }

    [HttpGet("/Billing/PaymentHistory/{invoiceId:long}")]
    public async Task<IActionResult> GetPaymentHistory(long invoiceId)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        try { using var c = CreateClient(); return Content(await (await c.GetAsync($"/api/payments/invoice/{invoiceId}")).Content.ReadAsStringAsync(), "application/json"); }
        catch { return Json(new { success = false, message = "Không tải được lịch sử thanh toán.", data = Array.Empty<object>() }); }
    }

    [HttpGet("/Billing/InvoicePaymentStatus/{invoiceId:long}")]
    public async Task<IActionResult> GetInvoicePaymentStatus(long invoiceId)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        try
        {
            using var c = CreateClient();
            using var resp = await c.GetAsync($"/api/invoices/{invoiceId}/payment-status");
            var body = await resp.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)resp.StatusCode,
                Content = string.IsNullOrWhiteSpace(body)
                    ? "{\"success\":false,\"message\":\"Không kiểm tra được trạng thái thanh toán.\"}"
                    : body,
                ContentType = "application/json; charset=utf-8"
            };
        }
        catch
        {
            return StatusCode(503, new { success = false, message = "Lỗi kết nối Billing Service (:5004)." });
        }
    }

    [HttpGet("/Billing/PreviousMeter")]
    public async Task<IActionResult> GetPreviousMeter(long roomId, int month, int year)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        if (!IsManager) return Forbid();
        try { using var c = CreateClient(); return Content(await (await c.GetAsync($"/api/meter-readings/room/{roomId}/previous?month={month}&year={year}")).Content.ReadAsStringAsync(), "application/json"); }
        catch (Exception ex) { return Json(new { success = false, message = ex.Message, data = (object?)null }); }
    }

    [HttpGet("/Billing/DownloadMeterTemplate")]
    public async Task<IActionResult> DownloadMeterTemplate(int month, int year, long? branchId = null)
    {
        if (RequireManager() is { } denied) return denied;
        try
        {
            using var client = CreateClient();
            var url = $"/api/meter-readings/import-template?month={month}&year={year}" + (branchId is > 0 ? $"&branchId={branchId.Value}" : "");
            using var resp = await client.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
                TempData["ErrorMessage"] = err?.Message ?? "Không thể tải file mẫu chỉ số điện nước.";
                return RedirectToAction(nameof(Meters));
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync();
            var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
                ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                ?? $"Mau_ChiSo_DienNuoc_T{month:D2}_{year}.xlsx";
            return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }
        catch
        {
            TempData["ErrorMessage"] = "Lỗi kết nối Billing Service (:5004) khi tải file mẫu.";
            return RedirectToAction(nameof(Meters));
        }
    }

    [HttpPost("/Billing/ImportMeters"), ValidateAntiForgeryToken, RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> ImportMeters(IFormFile? file, int billingMonth, int billingYear, bool overwriteExisting = false, bool dryRun = true, long? branchId = null)
    {
        if (!IsLoggedIn) return Unauthorized(new { success = false, message = "Vui lòng đăng nhập." });
        if (!IsManager) return StatusCode(403, new { success = false, message = "Bạn không có quyền import chỉ số điện nước." });
        if (file == null || file.Length == 0)
            return BadRequest(new { success = false, message = "Vui lòng chọn file Excel (.xlsx) hoặc CSV (.csv)." });

        try
        {
            using var client = CreateClient();
            using var form = new MultipartFormDataContent();
            await using var stream = file.OpenReadStream();
            using var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
            form.Add(fileContent, "file", System.IO.Path.GetFileName(file.FileName));
            form.Add(new StringContent(billingMonth.ToString()), "billingMonth");
            form.Add(new StringContent(billingYear.ToString()), "billingYear");
            form.Add(new StringContent(overwriteExisting ? "true" : "false"), "overwriteExisting");
            form.Add(new StringContent(dryRun ? "true" : "false"), "dryRun");
            if (branchId is > 0)
                form.Add(new StringContent(branchId.Value.ToString()), "branchId");

            using var resp = await client.PostAsync("/api/meter-readings/import", form);
            var body = await resp.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)resp.StatusCode,
                Content = string.IsNullOrWhiteSpace(body)
                    ? "{\"success\":false,\"message\":\"Billing Service không trả về dữ liệu.\"}"
                    : body,
                ContentType = "application/json; charset=utf-8"
            };
        }
        catch
        {
            return StatusCode(503, new { success = false, message = "Lỗi kết nối Billing Service (:5004) khi xử lý file Excel." });
        }
    }
}
