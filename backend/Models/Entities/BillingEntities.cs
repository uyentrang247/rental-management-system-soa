using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using RentalManagement.Backend.Common;

namespace RentalManagement.Backend.Models.Entities;

public class MeterReading : BaseEntity
{
    public long RoomId { get; set; }
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }

    public int ElectricityOld { get; set; }
    public int ElectricityNew { get; set; }
    public int WaterOld { get; set; }
    public int WaterNew { get; set; }

    public long? RecordedByUserId { get; set; }

    public Room? Room { get; set; }
}

public class Invoice : BaseEntity
{
    [Required, MaxLength(40)]
    public string InvoiceCode { get; set; } = string.Empty;

    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal RoomCharge { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ElectricityCharge { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal WaterCharge { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ServiceCharge { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal PaidAmount { get; set; }

    public DateTime DueDate { get; set; }
    public DateTime? PaidAt { get; set; }

    [Required, MaxLength(30)]
    public string Status { get; set; } = InvoiceStatuses.Draft;

    [MaxLength(500)]
    public string? VietQrPayload { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    public Contract? Contract { get; set; }
    public Room? Room { get; set; }
}

public class Payment : BaseEntity
{
    public long InvoiceId { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(30)]
    public string PaymentMethod { get; set; } = "VIETQR";

    [Required, MaxLength(80)]
    public string IdempotencyKey { get; set; } = string.Empty;

    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
    public long? RecordedByUserId { get; set; }

    [MaxLength(300)]
    public string? Notes { get; set; }

    public Invoice? Invoice { get; set; }
}

public class Notification : BaseEntity
{
    public long UserId { get; set; }

    [Required, MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string Message { get; set; } = string.Empty;

    [Required, MaxLength(30)]
    public string NotificationType { get; set; } = "SYSTEM";

    public long? ReferenceId { get; set; }
    public bool IsRead { get; set; } = false;

    public User? User { get; set; }
}

