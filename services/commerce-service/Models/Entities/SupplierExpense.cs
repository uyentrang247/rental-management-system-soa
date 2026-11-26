using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Models.Entities;

public class SupplierExpense : BaseEntity
{
    public long LandlordId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string Category { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public DateOnly PaidOn { get; set; }
    public long Amount { get; set; }
    public string? Note { get; set; }
}
