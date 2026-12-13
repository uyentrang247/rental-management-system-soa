using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Models.Entities;

public class MaintenanceTicket : BaseEntity
{
    public const string Open = "OPEN";
    public const string InProgress = "IN_PROGRESS";
    public const string Resolved = "RESOLVED";
    public const string Cancelled = "CANCELLED";

    public long TenantUserId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public long LandlordId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Status { get; set; } = Open;
    public decimal? RepairCost { get; set; }
    public decimal? TenantCharge { get; set; }
    public long? BilledInvoiceId { get; set; }
    public DateTime? BilledAt { get; set; }
}
