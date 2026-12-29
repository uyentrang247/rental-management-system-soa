using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Services;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController]
[Authorize(Roles = "TENANT,LANDLORD,ADMIN")]
[Route("api/commerce/maintenance-tickets")]
public class MaintenanceTicketsController(MaintenanceService service, RentalManagement.Services.Commerce.Data.CommerceDbContext db) : ControllerBase
{
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool IsLandlord => User.IsInRole("LANDLORD");

    [HttpGet("unbilled-charges")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<IActionResult> UnbilledCharges([Range(1, long.MaxValue)] long contractId, CancellationToken cancellationToken)
    {
        var query = db.MaintenanceTickets.AsNoTracking().Where(t => !t.IsDeleted && t.ContractId == contractId && t.Status == "RESOLVED" && t.BilledInvoiceId == null);
        if (!User.IsInRole("ADMIN")) query = query.Where(t => t.LandlordId == UserId);
        var tickets = await query.OrderBy(t => t.Id).Select(t => new { TicketId = t.Id, t.ContractId, t.RoomId, t.TenantCharge, ResolvedAt = t.UpdatedAt }).ToListAsync(cancellationToken);
        return Ok(ApiResponse<object>.Ok(tickets.Where(t => t.TenantCharge > 0)));
    }

    [HttpPatch("{id:long}/mark-billed")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<IActionResult> MarkBilled(long id, MarkMaintenanceBilled request, CancellationToken cancellationToken)
    {
        var query = db.MaintenanceTickets.Where(t => t.Id == id && !t.IsDeleted);
        if (!User.IsInRole("ADMIN")) query = query.Where(t => t.LandlordId == UserId);
        var ticket = await query.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (ticket is null) return NotFound();
        if (ticket.Status != "RESOLVED" || ticket.TenantCharge is not > 0)
            return Conflict(ApiResponse<bool>.Fail("Phiếu chưa hoàn tất hoặc không có phí khách chịu.", 409));
        var count = await query.Where(t => t.BilledInvoiceId == null && t.Status == "RESOLVED")
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.BilledInvoiceId, request.InvoiceId)
                .SetProperty(t => t.BilledAt, DateTime.UtcNow), cancellationToken);
        if (count == 1 || await query.AnyAsync(t => t.BilledInvoiceId == request.InvoiceId, cancellationToken))
            return Ok(ApiResponse<bool>.Ok(true));
        return Conflict(ApiResponse<bool>.Fail("Phiếu đã được gắn với một hóa đơn khác.", 409));
    }

    [HttpGet]
    public async Task<ApiResponse<List<MaintenanceTicketDto>>> List(CancellationToken cancellationToken)
    {
        if (!User.IsInRole("ADMIN"))
            return ApiResponse<List<MaintenanceTicketDto>>.Ok(await service.ListAsync(UserId, IsLandlord, cancellationToken));
        var tickets = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.MaintenanceTickets.Where(t => !t.IsDeleted).OrderByDescending(t => t.Id)
                .Select(t => new MaintenanceTicketDto(t.Id, t.RoomId, t.Description, t.Location, t.Status,
                    t.CreatedAt, t.UpdatedAt, t.RepairCost, t.TenantCharge)), cancellationToken);
        return ApiResponse<List<MaintenanceTicketDto>>.Ok(tickets);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        if (User.IsInRole("ADMIN"))
        {
            var item = await db.MaintenanceTickets.FindAsync([id], cancellationToken);
            return item is null || item.IsDeleted ? NotFound() : Ok(ApiResponse<MaintenanceTicketDto>.Ok(
                new(item.Id, item.RoomId, item.Description, item.Location, item.Status, item.CreatedAt, item.UpdatedAt, item.RepairCost, item.TenantCharge)));
        }
        var ticket = await service.GetAsync(id, UserId, IsLandlord, cancellationToken);
        return ticket is null
            ? NotFound(ApiResponse<MaintenanceTicketDto>.Fail("Không tìm thấy phiếu báo hỏng.", 404))
            : Ok(ApiResponse<MaintenanceTicketDto>.Ok(ticket));
    }

    [HttpPost]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> Create(CreateMaintenanceTicket request, CancellationToken cancellationToken) =>
        Respond(await service.CreateAsync(UserId, request, cancellationToken));

    [HttpPost("{id:long}/cancel")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> Cancel(long id, CancellationToken cancellationToken) =>
        Respond(await service.CancelAsync(id, UserId, cancellationToken));

    [HttpPost("{id:long}/accept")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> Accept(long id, CancellationToken cancellationToken) =>
        Respond(await service.AcceptAsync(id, UserId, cancellationToken));

    [HttpPost("{id:long}/resolve")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> Resolve(long id, ResolveMaintenanceTicket request, CancellationToken cancellationToken) =>
        Respond(await service.ResolveAsync(id, UserId, request, cancellationToken));

    private IActionResult Respond<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}

public record MarkMaintenanceBilled([Range(1, long.MaxValue)] long InvoiceId);
