using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController, Authorize(Roles = "LANDLORD")]
[Route("api/commerce/profit")]
public class ProfitController(CommerceDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<ProfitSummary>>> Get(
        [FromQuery, Range(2020, 2100)] int year, [FromQuery, Range(1, 12)] int month,
        CancellationToken cancellationToken)
    {
        var owner = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var localStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var start = localStart.AddHours(-7);
        var end = localStart.AddMonths(1).AddHours(-7);
        var orders = await db.ServiceOrders.AsNoTracking()
            .Where(o => o.LandlordId == owner && !o.IsDeleted && o.CreatedAt >= start && o.CreatedAt < end)
            .Select(o => o.TotalAmount).ToListAsync(cancellationToken);
        var expenses = await db.SupplierExpenses.AsNoTracking()
            .Where(e => e.LandlordId == owner && !e.IsDeleted && e.Year == year && e.Month == month)
            .Select(e => e.Amount).ToListAsync(cancellationToken);
        return ApiResponse<ProfitSummary>.Ok(new(year, month, orders.Count, orders.Sum(), expenses.Sum(x => (decimal)x)));
    }
}

public record ProfitSummary(int Year, int Month, int OrderCount, decimal OrderValue, decimal SupplierExpenses)
{
    public decimal Difference => OrderValue - SupplierExpenses;
}
