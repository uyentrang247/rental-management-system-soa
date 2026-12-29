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
            TenantCount = tenantCount
        };

        return ApiResponse<DashboardSummaryDto>.Ok(summary);
    }
}
