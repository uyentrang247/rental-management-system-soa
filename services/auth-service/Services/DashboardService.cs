using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.DTOs;

namespace RentalManagement.Services.Auth.Services;

public interface IDashboardService
{
    Task<ApiResponse<DashboardSummaryDto>> GetSystemSummaryAsync();
}

public class DashboardService : IDashboardService
{
    private readonly AuthDbContext _context;

    public DashboardService(AuthDbContext context)
    {
        _context = context;
    }

    public async Task<ApiResponse<DashboardSummaryDto>> GetSystemSummaryAsync()
    {
        // Thống kê tài khoản trực tiếp từ CSDL độc lập auth.db
        var totalUsers = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted);
        var activeUsers = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.IsActive);
        var landlordCount = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Landlord);
        var tenantCount = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Tenant);

        var summary = new DashboardSummaryDto
        {
            TotalUsers = totalUsers,
            ActiveUsers = activeUsers,
            LandlordCount = landlordCount,
            TenantCount = tenantCount,

            // Các chỉ số phòng, hợp đồng, hóa đơn do các Microservices tương ứng (Room, Contract, Billing)
            // quản lý độc lập trên CSDL riêng và sẽ được tổng hợp qua REST API
            TotalBranches = 0,
            TotalRooms = 0,
            AvailableRooms = 0,
            OccupiedRooms = 0,
            MaintenanceRooms = 0,
            ActiveContracts = 0,
            UnpaidInvoices = 0,
            OpenTickets = 0,
            WaitlistCount = 0
        };

        return ApiResponse<DashboardSummaryDto>.Ok(summary);
    }
}
