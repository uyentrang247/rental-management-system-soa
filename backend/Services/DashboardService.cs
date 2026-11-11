using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Backend.Common;
using RentalManagement.Backend.Data;
using RentalManagement.Backend.Models.DTOs;

namespace RentalManagement.Backend.Services;

public interface IDashboardService
{
    Task<ApiResponse<DashboardSummaryDto>> GetSystemSummaryAsync();
}

public class DashboardService : IDashboardService
{
    private readonly AppDbContext _context;

    public DashboardService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ApiResponse<DashboardSummaryDto>> GetSystemSummaryAsync()
    {
        var totalUsers = await _context.Users.CountAsync(u => !u.IsDeleted);
        var activeUsers = await _context.Users.CountAsync(u => !u.IsDeleted && u.IsActive);
        var landlordCount = await _context.Users.CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Landlord);
        var tenantCount = await _context.Users.CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Tenant);

        var summary = new DashboardSummaryDto
        {
            TotalUsers = totalUsers,
            ActiveUsers = activeUsers,
            LandlordCount = landlordCount,
            TenantCount = tenantCount,
            ServicesStatus = new List<ServiceStatusDto>
            {
                new() { ServiceName = "Auth & Account Service", Endpoint = "/api/auth", Status = "Online" },
                new() { ServiceName = "Dashboard & Reporting Service", Endpoint = "/api/dashboard", Status = "Online" },
                new() { ServiceName = "Room & Branch Service", Endpoint = "/api/rooms", Status = "Pending Implementation" },
                new() { ServiceName = "Contract & Tenant Service", Endpoint = "/api/contracts", Status = "Pending Implementation" },
                new() { ServiceName = "Metering, Billing & QR Service", Endpoint = "/api/billing", Status = "Pending Implementation" },
                new() { ServiceName = "Commerce & Profit Analysis Service", Endpoint = "/api/commerce", Status = "Pending Implementation" }
            }
        };

        return ApiResponse<DashboardSummaryDto>.Ok(summary);
    }
}
