namespace RentalManagement.Frontend.Models;

public class CommerceMonitorPage
{
    public int ProductCount { get; set; }
    public int OrderCount { get; set; }
    public int OwnerCount { get; set; }
    public int PendingTicketCount { get; set; }
    public int ProductPage { get; set; } = 1;
    public int OrderPage { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public List<MonitoredProduct> Products { get; set; } = [];
    public List<MonitoredOrder> Orders { get; set; } = [];
    public string? Error { get; set; }
}
public record MonitoredProduct(long Id, long LandlordId, string Name, decimal UnitPrice, int StockQuantity);
public record MonitoredOrder(long Id, long LandlordId, long RoomId, string ProductName, int Quantity, string PaymentStatus, DateTime CreatedAt);
