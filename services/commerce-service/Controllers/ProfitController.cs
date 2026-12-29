using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Services;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController, Authorize(Roles = "LANDLORD")]
[Route("api/commerce/profit")]
public class ProfitController(CommerceDbContext db, BillingIncomeClient billing) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<ProfitSummary>>> Get(
        [FromQuery, Range(2020, 2100)] int year, [FromQuery, Range(1, 12)] int month,
        CancellationToken cancellationToken)
    {
        var income = await billing.GetAsync(cancellationToken, year);
        if (!income.Success) return StatusCode(income.StatusCode, ApiResponse<ProfitSummary>.Fail(income.Message, income.StatusCode));
        var owner = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var start = new DateTime(year, 1, 1).AddHours(-7);
        var end = new DateTime(year + 1, 1, 1).AddHours(-7);
        var orders = await db.ServiceOrders.AsNoTracking()
            .Where(o => o.LandlordId == owner && !o.IsDeleted && o.PaymentStatus == "PAID" && o.PaidAt >= start && o.PaidAt < end)
            .Select(o => new { o.PaidAt, o.TotalAmount, o.UnitCost, o.Quantity }).ToListAsync(cancellationToken);
        if (orders.Any(o => o.UnitCost is null))
            return Conflict(ApiResponse<ProfitSummary>.Fail("Có đơn đã thu thiếu giá vốn lịch sử. Cần đối soát trước khi tính lãi/lỗ.", 409));
        var firstDay = new DateOnly(year, 1, 1);
        var lastDay = new DateOnly(year + 1, 1, 1);
        var expenses = await db.SupplierExpenses.AsNoTracking()
            .Where(e => e.LandlordId == owner && !e.IsDeleted && e.PaidOn >= firstDay && e.PaidOn < lastDay)
            .Select(e => new { e.PaidOn, e.Amount }).ToListAsync(cancellationToken);
        var repairs = await db.MaintenanceTickets.AsNoTracking()
            .Where(t => t.LandlordId == owner && !t.IsDeleted && t.Status == "RESOLVED" && t.UpdatedAt >= start && t.UpdatedAt < end)
            .Select(t => new { t.UpdatedAt, t.RepairCost, t.TenantCharge }).ToListAsync(cancellationToken);
        var invoices = income.Data!.Where(i => i.PaidAt >= start && i.PaidAt < end).ToList();
        var series = Enumerable.Range(1, 12).Select(m => new ProfitMonth(
            m,
            invoices.Where(i => i.PaidAt!.Value.AddHours(7).Month == m).Sum(i => i.Revenue),
            orders.Count(o => o.PaidAt!.Value.AddHours(7).Month == m),
            orders.Where(o => o.PaidAt!.Value.AddHours(7).Month == m).Sum(o => o.TotalAmount),
            orders.Where(o => o.PaidAt!.Value.AddHours(7).Month == m).Sum(o => o.UnitCost!.Value * o.Quantity),
            expenses.Where(e => e.PaidOn.Month == m).Sum(e => (decimal)e.Amount),
            repairs.Where(t => t.UpdatedAt!.Value.AddHours(7).Month == m).Sum(t => Math.Max(0, (t.RepairCost ?? 0) - (t.TenantCharge ?? 0)))
        )).ToList();
        return ApiResponse<ProfitSummary>.Ok(new(year, month, series[month - 1], series));
    }
}

public record ProfitMonth(int Month, decimal BillingRevenue, int OrderCount, decimal OrderValue,
    decimal CostOfGoods, decimal SupplierExpenses, decimal MaintenanceExpenses)
{
    public decimal TotalRevenue => BillingRevenue + OrderValue;
    public decimal TotalExpenses => CostOfGoods + SupplierExpenses + MaintenanceExpenses;
    public decimal NetProfit => TotalRevenue - TotalExpenses;
}

public record ProfitSummary(int Year, int Month, ProfitMonth Selected, List<ProfitMonth> Months);
