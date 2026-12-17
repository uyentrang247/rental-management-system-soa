using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using System;
using System.Collections.Generic;

namespace RentalManagement.Services.Billing.Models.Entities;

public class Invoice : BaseEntity
{
    public string InvoiceCode { get; set; } = string.Empty;
    public long LandlordId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }

    // Snapshot thông tin từ Room & Contract Service
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public long? TenantUserId { get; set; }

    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }

    public decimal RoomCharge { get; set; }
    public decimal ElectricityCharge { get; set; }
    public decimal WaterCharge { get; set; }
    public decimal ServiceCharge { get; set; }
    public decimal MaintenanceCharge { get; set; } = 0m;
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; } = 0m;

    public DateTime DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public string Status { get; set; } = InvoiceStatuses.Issued;

    public string? VietQrPayload { get; set; }
    public string? Notes { get; set; }

    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}