using RentalManagement.Common;

namespace RentalManagement.Services.Commerce.Models.Entities;

public class UtilityProduct : BaseEntity
{
    public long LandlordId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public int StockQuantity { get; set; }
}
