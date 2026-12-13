using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController, Authorize(Roles = "ADMIN")]
[Route("api/commerce/monitor")]
public class CommerceMonitorController(CommerceDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([Range(1, 100000)] int productPage = 1,
        [Range(1, 100000)] int orderPage = 1, [Range(1, 50)] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var products = db.UtilityProducts.AsNoTracking().Where(p => !p.IsDeleted);
        var orders = db.ServiceOrders.AsNoTracking().Where(o => !o.IsDeleted);
        var tickets = db.MaintenanceTickets.AsNoTracking().Where(t => !t.IsDeleted);
        var productCount = await products.CountAsync(cancellationToken);
        var orderCount = await orders.CountAsync(cancellationToken);
        var ownerCount = await products.Select(p => p.LandlordId).Union(orders.Select(o => o.LandlordId))
            .Union(tickets.Select(t => t.LandlordId)).Distinct().CountAsync(cancellationToken);
        var pendingTicketCount = await tickets.CountAsync(t => t.Status == "OPEN" || t.Status == "IN_PROGRESS", cancellationToken);
        // Explicit projections: Admin gets operational data, never private cost/P&L fields.
        var productRows = await products.OrderBy(p => p.LandlordId).ThenBy(p => p.Id)
            .Skip((productPage - 1) * pageSize).Take(pageSize)
            .Select(p => new { p.Id, p.LandlordId, p.Name, p.UnitPrice, p.StockQuantity }).ToListAsync(cancellationToken);
        var orderRows = await orders.Join(db.UtilityProducts, o => o.UtilityProductId, p => p.Id,
                (o, p) => new { o.Id, o.LandlordId, o.RoomId, ProductName = p.Name, o.Quantity, o.PaymentStatus, o.CreatedAt })
            .OrderByDescending(o => o.Id).Skip((orderPage - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { productCount, orderCount, ownerCount, pendingTicketCount,
            productPage, orderPage, pageSize, products = productRows, orders = orderRows }));
    }
}
