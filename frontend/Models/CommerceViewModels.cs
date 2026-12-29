namespace RentalManagement.Frontend.Models;

public record CommerceProduct(long Id, string Name, decimal UnitPrice, decimal CostPrice, int StockQuantity);
public record CommerceContract(long Id, long RoomId, string? RoomCode = null);
public record CommerceReceipt(long Id, long RoomId, int Quantity, decimal UnitPrice, decimal TotalAmount);
public record CommerceOrder(long Id, long RoomId, long ContractId, int Quantity, decimal TotalAmount, string PaymentStatus, DateTime? PaidAt, bool HasCostSnapshot);

public class CommercePage
{
    public bool IsLandlord { get; init; }
    public long? ContractId { get; set; }
    public List<CommerceContract> Contracts { get; set; } = [];
    public List<CommerceProduct> Products { get; set; } = [];
    public List<CommerceOrder> Orders { get; set; } = [];
    public int OrderPage { get; set; } = 1;
    public int OrderTotal { get; set; }
    public string? Status { get; set; }
    public string? Error { get; set; }
}

public class CommerceOrderPage
{
    public List<CommerceOrder> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
