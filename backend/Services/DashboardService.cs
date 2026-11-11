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
        var summary = new DashboardSummaryDto
        {
            TotalUsers = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted),
            ActiveUsers = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.IsActive),
            LandlordCount = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Landlord),
            TenantCount = await _context.Users.AsNoTracking().CountAsync(u => !u.IsDeleted && u.Role == UserRoles.Tenant),

            TotalBranches = await _context.Branches.AsNoTracking().CountAsync(b => !b.IsDeleted && b.IsActive),
            TotalRooms = await _context.Rooms.AsNoTracking().CountAsync(r => !r.IsDeleted),
            AvailableRooms = await _context.Rooms.AsNoTracking().CountAsync(r => !r.IsDeleted && r.Status == RoomStatuses.Available),
            OccupiedRooms = await _context.Rooms.AsNoTracking().CountAsync(r => !r.IsDeleted && r.Status == RoomStatuses.Occupied),
            MaintenanceRooms = await _context.Rooms.AsNoTracking().CountAsync(r => !r.IsDeleted && r.Status == RoomStatuses.Maintenance),
            ActiveContracts = await _context.Contracts.AsNoTracking().CountAsync(c => !c.IsDeleted && c.Status == ContractStatuses.Active),
            UnpaidInvoices = await _context.Invoices.AsNoTracking().CountAsync(i => !i.IsDeleted && (
                i.Status == InvoiceStatuses.Issued ||
                i.Status == InvoiceStatuses.PartiallyPaid ||
                i.Status == InvoiceStatuses.Overdue)),
            OpenTickets = await _context.MaintenanceTickets.AsNoTracking().CountAsync(t => !t.IsDeleted && (
                t.Status == TicketStatuses.Open || t.Status == TicketStatuses.InProgress)),
            WaitlistCount = await _context.RoomWaitlists.AsNoTracking().CountAsync(w => !w.IsDeleted && w.Status == "WAITING")
        };

        return ApiResponse<DashboardSummaryDto>.Ok(summary);
    }
}

