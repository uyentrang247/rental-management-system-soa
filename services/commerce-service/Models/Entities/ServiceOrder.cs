using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Models.Entities;

public class ServiceOrder : BaseEntity
{
    public long UtilityProductId { get; set; }
    public long TenantUserId { get; set; }
    public long LandlordId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal? UnitCost { get; set; }
    public string PaymentStatus { get; set; } = "UNPAID";
    public DateTime? PaidAt { get; set; }
}
