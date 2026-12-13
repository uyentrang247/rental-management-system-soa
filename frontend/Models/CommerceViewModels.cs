namespace RentalManagement.Frontend.Models;

public record CommerceProduct(long Id, string Name, decimal UnitPrice, decimal CostPrice, int StockQuantity);
public record CommerceContract(long Id, long RoomId);
public record CommerceReceipt(long Id, long RoomId, int Quantity, decimal UnitPrice, decimal TotalAmount);
public record CommerceOrder(long Id, long RoomId, long ContractId, int Quantity, decimal TotalAmount, string PaymentStatus, DateTime? PaidAt, bool HasCostSnapshot);

public class CommercePage
{
    public bool IsLandlord { get; init; }
    public long? ContractId { get; set; }
    public List<CommerceContract> Contracts { get; set; } = [];
    public List<CommerceProduct> Products { get; set; } = [];
    public List<CommerceOrder> Orders { get; set; } = [];
    public string? Error { get; set; }
}
