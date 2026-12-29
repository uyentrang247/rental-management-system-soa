using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Services;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController]
[Authorize(Roles = "TENANT")]
[Route("api/commerce")]
public class ServiceOrdersController(ContractLookupClient clients, OrderService orders, CommerceDbContext db) : ControllerBase
{
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("contracts")]
    public async Task<IActionResult> Contracts(CancellationToken cancellationToken)
    {
        var result = await clients.GetActiveAsync(UserId, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("catalog")]
    public async Task<IActionResult> Catalog(long contractId, CancellationToken cancellationToken)
    {
        var result = await clients.GetActiveAsync(UserId, cancellationToken);
        if (!result.Success)
            return StatusCode(result.StatusCode, ApiResponse<List<CatalogProduct>>.Fail(result.Message, result.StatusCode));

        var contract = result.Data!.SingleOrDefault(item => item.Id == contractId);
        if (contract is null)
            return StatusCode(403, ApiResponse<List<CatalogProduct>>.Fail("Hợp đồng không hợp lệ.", 403));

        var products = await db.UtilityProducts.AsNoTracking()
            .Where(product => product.LandlordId == contract.LandlordId && !product.IsDeleted)
            .OrderBy(product => product.Name)
            .Select(product => new CatalogProduct(product.Id, product.Name, product.UnitPrice, product.StockQuantity))
            .ToListAsync(cancellationToken);
        return Ok(ApiResponse<List<CatalogProduct>>.Ok(products));
    }

    [HttpPost("orders")]
    public async Task<IActionResult> Place(OrderRequest request, CancellationToken cancellationToken)
    {
        var result = await clients.GetActiveAsync(UserId, cancellationToken);
        if (!result.Success)
            return StatusCode(result.StatusCode, ApiResponse<OrderReceipt>.Fail(result.Message, result.StatusCode));

        var contract = result.Data!.SingleOrDefault(item => item.Id == request.ContractId);
        if (contract is null)
            return StatusCode(403, ApiResponse<OrderReceipt>.Fail("Hợp đồng không hợp lệ.", 403));

        var order = await orders.PlaceAsync(UserId, contract, request, cancellationToken);
        return StatusCode(order.StatusCode, order);
    }
}
