using RentalManagement.Common;

namespace RentalManagement.Services.Billing.Models.Entities;

public class MeterReading : BaseEntity
{
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }

    public int ElectricityOld { get; set; }
    public int ElectricityNew { get; set; }
    public int WaterOld { get; set; }
    public int WaterNew { get; set; }

    public long? RecordedByUserId { get; set; }
}