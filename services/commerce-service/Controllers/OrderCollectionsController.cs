using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController, Authorize(Roles = "LANDLORD")]
[Route("api/commerce/orders")]
public class OrderCollectionsController(CommerceDbContext db) : ControllerBase
{
    private long Owner => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var orders = await db.ServiceOrders.AsNoTracking().Where(o => o.LandlordId == Owner && !o.IsDeleted)
            .OrderByDescending(o => o.Id).Take(200).Select(o => new { o.Id, o.RoomId, o.ContractId, o.Quantity, o.TotalAmount, o.PaymentStatus, o.PaidAt, HasCostSnapshot = o.UnitCost != null }).ToListAsync(cancellationToken);
        return Ok(ApiResponse<object>.Ok(orders));
    }

    [HttpGet("paged")]
    public async Task<IActionResult> Paged(CancellationToken cancellationToken, int page = 1, int pageSize = 20, string? status = null)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 50 || status is not (null or "" or "PAID" or "UNPAID"))
            return BadRequest();
        var query = db.ServiceOrders.AsNoTracking().Where(o => o.LandlordId == Owner && !o.IsDeleted);
        if (!string.IsNullOrEmpty(status)) query = query.Where(o => o.PaymentStatus == status);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(o => o.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(o => new { o.Id, o.RoomId, o.ContractId, o.Quantity, o.TotalAmount, o.PaymentStatus, o.PaidAt, HasCostSnapshot = o.UnitCost != null })
            .ToListAsync(cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { items, totalCount, page, pageSize }));
    }

    [HttpPost("{id:long}/collect")]
    public async Task<IActionResult> Collect(long id, CancellationToken cancellationToken)
    {
        var query = db.ServiceOrders.Where(o => o.Id == id && o.LandlordId == Owner && !o.IsDeleted);
        var updated = await query.Where(o => o.PaymentStatus == "UNPAID" && o.UnitCost != null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, "PAID").SetProperty(o => o.PaidAt, DateTime.UtcNow)
                .SetProperty(o => o.UpdatedAt, DateTime.UtcNow), cancellationToken);
        if (updated == 1 || await query.AnyAsync(o => o.PaymentStatus == "PAID", cancellationToken))
            return Ok(ApiResponse<bool>.Ok(true));
        return await query.AnyAsync(cancellationToken)
            ? Conflict(ApiResponse<bool>.Fail("Đơn cũ thiếu giá vốn tại thời điểm đặt, chưa thể ghi nhận thu tiền.", 409))
            : NotFound();
    }
}
