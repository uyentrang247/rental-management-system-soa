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
            return RedirectToAction("Login", "Auth");
        }

        var role = HttpContext.Session.GetString("Role");
        if (role == "TENANT")
        {
            return RedirectToAction(nameof(TenantHome));
        }

        var summary = new DashboardSummaryViewModel();

        // 1. Thống kê tài khoản từ AuthService (:5001)
        try
        {
            var authResp = await _apiClient.GetAsync("/api/dashboard/summary");
            if (authResp.IsSuccessStatusCode)
            {
                var apiResult = await authResp.Content.ReadFromJsonAsync<ApiResponse<DashboardSummaryViewModel>>();
                if (apiResult?.Data != null)
                {
                    summary.TotalUsers = apiResult.Data.TotalUsers;
                    summary.ActiveUsers = apiResult.Data.ActiveUsers;
                    summary.LandlordCount = apiResult.Data.LandlordCount;
                    summary.TenantCount = apiResult.Data.TenantCount;
                }
            }
        }
        catch
        {
            // Chịu lỗi SOA (Graceful Degradation): AuthService lỗi không làm sập trang
        }

        // 2. Thống kê phòng, chi nhánh, khách chờ từ RoomService (:5002)
        try
        {
            var branchesTask = _apiClient.GetFromJsonAsync<ApiResponseDto<List<BranchViewModel>>>("/api/branches");
            var roomsTask = _apiClient.GetFromJsonAsync<ApiResponseDto<List<RoomItemViewModel>>>("/api/rooms");
            var waitlistTask = _apiClient.GetFromJsonAsync<ApiResponseDto<List<WaitlistItemViewModel>>>("/api/rooms/waitlist");

            await Task.WhenAll(branchesTask, roomsTask, waitlistTask);

            var branches = branchesTask.Result?.Data;
            if (branches != null)
            {
                summary.TotalBranches = branches.Count;
            }

            var rooms = roomsTask.Result?.Data;
            if (rooms != null)
            {
                summary.TotalRooms = rooms.Count;
                summary.AvailableRooms = rooms.Count(r => r.Status?.ToUpperInvariant() == "AVAILABLE");
                summary.OccupiedRooms = rooms.Count(r => r.Status?.ToUpperInvariant() == "OCCUPIED");
                summary.MaintenanceRooms = rooms.Count(r => r.Status?.ToUpperInvariant() == "MAINTENANCE");
            }

            var waitlists = waitlistTask.Result?.Data;
            if (waitlists != null)
            {
                summary.WaitlistCount = waitlists.Count(w => w.Status?.ToUpperInvariant() == "WAITING");
            }
        }
        catch
        {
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
        }
        catch
        {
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
            // CommerceService lỗi thì giữ giá trị mặc định
        }

        return View(summary);
    }

    public IActionResult TenantHome()
    {
        var token = HttpContext.Session.GetString("AccessToken");
        if (string.IsNullOrEmpty(token))
        {
            return RedirectToAction("Login", "Auth");
        }

        return View();
    }
}
