using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Models.Entities;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController]
[Authorize(Roles = "LANDLORD")]
[Route("api/commerce/supplier-expenses")]
public class SupplierExpensesController(CommerceDbContext db) : ControllerBase
{
    private long LandlordId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        var item = await db.SupplierExpenses.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id && e.LandlordId == LandlordId && !e.IsDeleted, cancellationToken);
        return item is null ? NotFound() : Ok(ApiResponse<SupplierExpenseDto>.Ok(new(item.Id, item.Year, item.Month, item.Category, item.SupplierName, item.PaidOn, item.Amount, item.Note)));
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, CreateSupplierExpense request, CancellationToken cancellationToken)
    {
        if (request.PaidOn is not DateOnly paidOn || paidOn == DateOnly.MinValue)
            return BadRequest(ApiResponse<SupplierExpenseDto>.Fail("Ngày chi không hợp lệ."));
        var name = request.SupplierName.Trim();
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var count = await db.SupplierExpenses.Where(e => e.Id == id && e.LandlordId == LandlordId && !e.IsDeleted)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Year, request.Year).SetProperty(e => e.Month, request.Month)
                .SetProperty(e => e.Category, request.Category).SetProperty(e => e.SupplierName, name)
                .SetProperty(e => e.PaidOn, paidOn).SetProperty(e => e.Amount, request.Amount)
                .SetProperty(e => e.Note, note).SetProperty(e => e.UpdatedAt, DateTime.UtcNow), cancellationToken);
        return count == 0 ? NotFound() : Ok(ApiResponse<SupplierExpenseDto>.Ok(new(id, request.Year, request.Month, request.Category, name, paidOn, request.Amount, note)));
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var count = await db.SupplierExpenses.Where(e => e.Id == id && e.LandlordId == LandlordId && !e.IsDeleted)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.IsDeleted, true).SetProperty(e => e.UpdatedAt, DateTime.UtcNow), cancellationToken);
        return count == 0 ? NotFound() : Ok(ApiResponse<bool>.Ok(true));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<SupplierExpenseDto>>> Create(
        CreateSupplierExpense request, CancellationToken cancellationToken)
    {
        if (request.PaidOn is not DateOnly paidOn || paidOn == DateOnly.MinValue)
            return BadRequest(ApiResponse<SupplierExpenseDto>.Fail("Ngày chi không hợp lệ."));

        var expense = new SupplierExpense
        {
            LandlordId = LandlordId,
            Year = request.Year,
            Month = request.Month,
            Category = request.Category,
            SupplierName = request.SupplierName.Trim(),
            PaidOn = paidOn,
            Amount = request.Amount,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()
        };

        db.SupplierExpenses.Add(expense);
        await db.SaveChangesAsync(cancellationToken);
        return ApiResponse<SupplierExpenseDto>.Ok(new(expense.Id, expense.Year, expense.Month,
            expense.Category, expense.SupplierName, expense.PaidOn, expense.Amount, expense.Note));
    }

    [HttpGet]
    public async Task<ApiResponse<SupplierExpensePeriod>> List(
        [FromQuery, Range(1, 9999)] int year, [FromQuery, Range(1, 12)] int month,
        CancellationToken cancellationToken)
    {
        var items = await db.SupplierExpenses.AsNoTracking()
            .Where(item => item.LandlordId == LandlordId && item.Year == year && item.Month == month && !item.IsDeleted)
            .OrderByDescending(item => item.PaidOn).ThenByDescending(item => item.Id)
            .Select(item => new SupplierExpenseDto(item.Id, item.Year, item.Month, item.Category,
                item.SupplierName, item.PaidOn, item.Amount, item.Note))
            .ToListAsync(cancellationToken);

        return ApiResponse<SupplierExpensePeriod>.Ok(new(year, month, items, items.Sum(item => (decimal)item.Amount)));
    }
}
