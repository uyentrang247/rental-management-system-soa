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
[Route("api/commerce/products")]
public class UtilityProductsController(CommerceDbContext db) : ControllerBase
{
    private long LandlordId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ApiResponse<List<UtilityProduct>>> List(CancellationToken cancellationToken)
    {
        var products = await db.UtilityProducts.AsNoTracking()
            .Where(product => product.LandlordId == LandlordId && !product.IsDeleted)
            .OrderBy(product => product.Name).ToListAsync(cancellationToken);
        return ApiResponse<List<UtilityProduct>>.Ok(products);
    }

    [HttpPost]
    public async Task<ApiResponse<UtilityProduct>> Create(ProductRequest request, CancellationToken cancellationToken)
    {
        var product = new UtilityProduct
        {
            LandlordId = LandlordId,
            Name = request.Name.Trim(),
            UnitPrice = request.UnitPrice,
            CostPrice = request.CostPrice,
            StockQuantity = request.StockQuantity
        };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        return ApiResponse<UtilityProduct>.Ok(product);
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<UtilityProduct>>> Update(
        long id, ProductRequest request, CancellationToken cancellationToken)
    {
        var product = await db.UtilityProducts.FirstOrDefaultAsync(
            item => item.Id == id && item.LandlordId == LandlordId && !item.IsDeleted, cancellationToken);
        if (product is null)
            return NotFound(ApiResponse<UtilityProduct>.Fail("Không tìm thấy mặt hàng.", 404));

        product.Name = request.Name.Trim();
        product.UnitPrice = request.UnitPrice;
        product.CostPrice = request.CostPrice;
        product.StockQuantity = request.StockQuantity;
        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return ApiResponse<UtilityProduct>.Ok(product);
    }
}
