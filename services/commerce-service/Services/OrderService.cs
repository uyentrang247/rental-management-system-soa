using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Models.Entities;

namespace RentalManagement.Services.Commerce.Services;

public class OrderService(CommerceDbContext db)
{
    public async Task<ApiResponse<OrderReceipt>> PlaceAsync(
        long userId, TenantContract contract, OrderRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0)
            return ApiResponse<OrderReceipt>.Fail("Số lượng phải lớn hơn 0.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var products = db.UtilityProducts.Where(product =>
            product.Id == request.ProductId && product.LandlordId == contract.LandlordId && !product.IsDeleted);
        var updated = await products.Where(product => product.StockQuantity >= request.Quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(product => product.StockQuantity, product => product.StockQuantity - request.Quantity),
                cancellationToken);

        if (updated == 0)
            return await products.AnyAsync(cancellationToken)
                ? ApiResponse<OrderReceipt>.Fail("Không đủ hàng trong kho.", 409)
                : ApiResponse<OrderReceipt>.Fail("Không tìm thấy mặt hàng.", 404);

        var snapshot = await products.Select(product => new { product.UnitPrice, product.CostPrice }).SingleAsync(cancellationToken);
        var price = snapshot.UnitPrice;
        var order = new ServiceOrder
        {
            TenantUserId = userId,
            ContractId = contract.Id,
            LandlordId = contract.LandlordId,
            RoomId = contract.RoomId,
            UtilityProductId = request.ProductId,
            Quantity = request.Quantity,
            UnitPrice = price,
            UnitCost = snapshot.CostPrice,
            TotalAmount = price * request.Quantity
        };
        db.ServiceOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApiResponse<OrderReceipt>.Ok(new(order.Id, order.RoomId, order.Quantity, price, order.TotalAmount));
    }
}
