using RentalManagement.Common;

namespace RentalManagement.Services.Billing.Models.Entities;

public class LandlordBillingSettings : BaseEntity
{
    public long LandlordId { get; set; }
    public decimal ElectricityUnitPrice { get; set; } = 3500m;
    public decimal WaterUnitPrice { get; set; } = 15000m;
    public decimal DefaultServiceCharge { get; set; } = 100000m;
}
