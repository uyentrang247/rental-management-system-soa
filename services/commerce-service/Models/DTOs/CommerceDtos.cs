using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Commerce.Models.DTOs;

public record ProductRequest(
    [Required, StringLength(120)] string Name,
    [Range(typeof(decimal), "0", "1000000000")] decimal UnitPrice,
    [Range(typeof(decimal), "0", "1000000000")] decimal CostPrice,
    [Range(0, int.MaxValue)] int StockQuantity);

public record CatalogProduct(long Id, string Name, decimal UnitPrice, int StockQuantity);

public record OrderRequest(
    [Range(1, long.MaxValue)] long ContractId,
    [Range(1, long.MaxValue)] long ProductId,
    [Range(1, int.MaxValue)] int Quantity);

public record OrderReceipt(long Id, long RoomId, int Quantity, decimal UnitPrice, decimal TotalAmount);
