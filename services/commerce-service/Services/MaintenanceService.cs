using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Models.Entities;

namespace RentalManagement.Services.Commerce.Services;

public class MaintenanceService(CommerceDbContext db, ContractLookupClient contracts)
{
    public async Task<ApiResponse<MaintenanceTicketDto>> CreateAsync(
        long tenantId, CreateMaintenanceTicket request, CancellationToken cancellationToken)
    {
        var result = await contracts.GetActiveAsync(tenantId, cancellationToken);
        if (!result.Success)
            return ApiResponse<MaintenanceTicketDto>.Fail(result.Message, result.StatusCode);

        var contract = result.Data!.SingleOrDefault(item => item.Id == request.ContractId);
        if (contract is null)
            return ApiResponse<MaintenanceTicketDto>.Fail("Hợp đồng không hợp lệ.", 403);

        var ticket = new MaintenanceTicket
        {
            TenantUserId = tenantId,
            LandlordId = contract.LandlordId,
            ContractId = contract.Id,
            RoomId = contract.RoomId,
            Description = request.Description.Trim(),
            Location = request.Location.Trim()
        };
        db.MaintenanceTickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken);
        return ApiResponse<MaintenanceTicketDto>.Ok(ToDto(ticket, false));
    }

    public async Task<List<MaintenanceTicketDto>> ListAsync(long userId, bool landlord, CancellationToken cancellationToken)
    {
        var tickets = await VisibleTo(userId, landlord).AsNoTracking()
            .OrderByDescending(item => item.Id).ToListAsync(cancellationToken);
        return tickets.Select(ticket => ToDto(ticket, landlord)).ToList();
    }

    public async Task<MaintenanceTicketDto?> GetAsync(
        long id, long userId, bool landlord, CancellationToken cancellationToken)
    {
        var ticket = await VisibleTo(userId, landlord).AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return ticket is null ? null : ToDto(ticket, landlord);
    }

    public Task<ApiResponse<bool>> AcceptAsync(long id, long landlordId, CancellationToken cancellationToken) =>
        TransitionAsync(id, landlordId, true, MaintenanceTicket.Open, MaintenanceTicket.InProgress,
            null, null, cancellationToken);

    public Task<ApiResponse<bool>> CancelAsync(long id, long tenantId, CancellationToken cancellationToken) =>
        TransitionAsync(id, tenantId, false, MaintenanceTicket.Open, MaintenanceTicket.Cancelled,
            null, null, cancellationToken);

    public Task<ApiResponse<bool>> ResolveAsync(
        long id, long landlordId, ResolveMaintenanceTicket request, CancellationToken cancellationToken)
    {
        if (request.RepairCost is not >= 0 || request.TenantCharge is not >= 0 ||
            request.TenantCharge > request.RepairCost)
            return Task.FromResult(ApiResponse<bool>.Fail("Chi phí phải không âm và phần khách chịu không được vượt tổng chi phí."));

        return TransitionAsync(id, landlordId, true, MaintenanceTicket.InProgress, MaintenanceTicket.Resolved,
            request.RepairCost, request.TenantCharge, cancellationToken);
    }

    private IQueryable<MaintenanceTicket> VisibleTo(long userId, bool landlord)
    {
        var tickets = db.MaintenanceTickets.Where(item => !item.IsDeleted);
        return landlord
            ? tickets.Where(item => item.LandlordId == userId)
            : tickets.Where(item => item.TenantUserId == userId);
    }

    private async Task<ApiResponse<bool>> TransitionAsync(
        long id, long userId, bool landlord, string expected, string next,
        decimal? repairCost, decimal? tenantCharge, CancellationToken cancellationToken)
    {
        var ticket = VisibleTo(userId, landlord).Where(item => item.Id == id);
        var updated = await ticket.Where(item => item.Status == expected).ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Status, next)
            .SetProperty(item => item.UpdatedAt, DateTime.UtcNow)
            .SetProperty(item => item.RepairCost, repairCost)
            .SetProperty(item => item.TenantCharge, tenantCharge), cancellationToken);

        if (updated == 1)
            return ApiResponse<bool>.Ok(true);

        return await ticket.AnyAsync(cancellationToken)
            ? ApiResponse<bool>.Fail("Trạng thái phiếu đã thay đổi hoặc không cho phép thao tác này.", 409)
            : ApiResponse<bool>.Fail("Không tìm thấy phiếu báo hỏng.", 404);
    }

    private static MaintenanceTicketDto ToDto(MaintenanceTicket ticket, bool landlord) =>
        new(ticket.Id, ticket.RoomId, ticket.Description, ticket.Location, ticket.Status,
            ticket.CreatedAt, ticket.UpdatedAt, landlord ? ticket.RepairCost : null, ticket.TenantCharge);
}
