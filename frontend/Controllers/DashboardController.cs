using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class DashboardController : Controller
{
    private readonly BackendApiClient _apiClient;

    public DashboardController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<IActionResult> Index()
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token))
        {
            ViewData["Title"] = "Cổng Tìm Phòng Trọ Công Khai";
            return View("GuestHome");
        }

        var role = HttpContext.Session.GetString("Role");
        if (role == "TENANT")
        {
            return RedirectToAction(nameof(TenantHome));
        }

        if (role is not ("ADMIN" or "LANDLORD")) return RedirectToAction("AccessDenied", "Auth");

        var summary = new DashboardSummaryViewModel();

        // Admin: tài khoản hệ thống từ Auth; chủ trọ: hồ sơ thuộc quyền từ Contract.
        try
        {
            if (role == "LANDLORD")
            {
                var tenants = await _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>("/api/tenants");
                if (tenants?.Data is null || !tenants.Success) throw new InvalidOperationException("Tenant statistics unavailable");
                summary.TenantCount = tenants.Data.Count;
            }
            else
            {
                using var authResp = await _apiClient.GetAsync("/api/dashboard/summary");
                authResp.EnsureSuccessStatusCode();
                var apiResult = await authResp.Content.ReadFromJsonAsync<ApiResponse<DashboardAccountSummaryViewModel>>();
                if (apiResult?.Data is null || !apiResult.Success) throw new InvalidOperationException("Account statistics unavailable");
                summary.TotalUsers = apiResult.Data.TotalUsers;
                summary.ActiveUsers = apiResult.Data.ActiveUsers;
                summary.LandlordCount = apiResult.Data.LandlordCount;
                summary.TenantCount = apiResult.Data.TenantCount;
            }
        }
        catch
        {
            ViewData["PartialData"] = true;
            // Chịu lỗi SOA (Graceful Degradation): AuthService lỗi không làm sập trang
        }

        // 2. Thống kê phòng, chi nhánh, khách chờ từ RoomService (:5002)
        try
        {
            var branchesTask = _apiClient.GetFromJsonAsync<ApiResponseDto<List<BranchViewModel>>>("/api/branches");
            var roomsTask = _apiClient.GetFromJsonAsync<ApiResponseDto<RoomGridSummaryViewModel>>("/api/rooms");

            await Task.WhenAll(branchesTask, roomsTask);

            var branches = branchesTask.Result?.Data;
            if (branches != null)
            {
                summary.TotalBranches = branches.Count;
            }

            var grid = roomsTask.Result?.Data;
            if (grid != null)
            {
                summary.TotalRooms = grid.TotalRooms;
                summary.AvailableRooms = grid.AvailableCount;
                summary.OccupiedRooms = grid.OccupiedCount;
                summary.MaintenanceRooms = grid.MaintenanceCount;
                summary.WaitlistCount = grid.TotalWaitingCount;
            }
        }
        catch
        {
            ViewData["PartialData"] = true;
            // RoomService lỗi thì các chỉ số phòng tạm thời là 0, các phân hệ khác vẫn chạy bình thường
        }

        // 3. Thống kê hợp đồng từ ContractService (:5003)
        try
        {
            var contractsResp = await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractViewModel>>>("/api/contracts");
            var contracts = contractsResp?.Data;
            if (contracts != null)
            {
                summary.ActiveContracts = contracts.Count(c => c.Status?.ToUpperInvariant() == "ACTIVE");
            }
            if (role == "LANDLORD")
            {
                ViewBag.Expiring = (await _apiClient.GetFromJsonAsync<ApiResponse<List<ExpiringContractViewModel>>>("/api/contracts/expiring"))?.Data;
                ViewBag.RenewalRequests = (await _apiClient.GetFromJsonAsync<ApiResponse<List<PendingRenewalRequestViewModel>>>("/api/contracts/renewal-requests/pending"))?.Data;
            }
        }
        catch
        {
            ViewData["PartialData"] = true;
            // ContractService lỗi thì giữ giá trị mặc định
        }

        // 4. Thống kê hóa đơn chưa thanh toán từ BillingService (:5004)
        try
        {
            var invoicesResp = await _apiClient.GetFromJsonAsync<ApiResponse<List<InvoiceViewModel>>>("/api/invoices");
            var invoices = invoicesResp?.Data;
            if (invoices != null)
            {
                summary.UnpaidInvoices = invoices.Count(i => i.Status?.ToUpperInvariant() != "PAID" && i.Status?.ToUpperInvariant() != "CANCELLED");
            }
        }
        catch
        {
            ViewData["PartialData"] = true;
            // BillingService lỗi thì giữ giá trị mặc định
        }

        // 5. Thống kê sự cố bảo trì từ CommerceService (:5005)
        try
        {
            var ticketsResp = await _apiClient.GetFromJsonAsync<ApiResponse<List<MaintenanceTicketView>>>("/api/commerce/maintenance-tickets");
            var tickets = ticketsResp?.Data;
            if (tickets != null)
            {
                summary.OpenTickets = tickets.Count(t => t.Status?.ToUpperInvariant() != "RESOLVED" && t.Status?.ToUpperInvariant() != "CLOSED" && t.Status?.ToUpperInvariant() != "CANCELLED");
            }
        }
        catch
        {
            ViewData["PartialData"] = true;
            // CommerceService lỗi thì giữ giá trị mặc định
        }

        return View(summary);
    }

    public async Task<IActionResult> TenantHome()
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token))
        {
            return RedirectToAction("Login", "Auth");
        }

        if (HttpContext.Session.GetString("Role") == "TENANT")
        {
            try
            {
                ViewBag.RenewalNotices = (await _apiClient.GetFromJsonAsync<ApiResponse<List<RenewalNoticeViewModel>>>("/api/contracts/renewal-requests/notices"))?.Data;
            }
            catch
            {
                // ContractService lỗi thì vẫn mở được trang chủ của khách
            }
        }
        return View();
    }
}
