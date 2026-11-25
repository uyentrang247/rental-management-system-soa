using System;
using System.Collections.Generic;

namespace RentalManagement.Frontend.Models;

public class MeterReadingViewModel
{
    public long Id { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }
    public int ElectricityOld { get; set; }
    public int ElectricityNew { get; set; }
    public int ElectricityUsed { get; set; }
    public int WaterOld { get; set; }
    public int WaterNew { get; set; }
    public int WaterUsed { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class InvoiceViewModel
{
    public long Id { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }
    public decimal RoomCharge { get; set; }
    public decimal ElectricityCharge { get; set; }
    public decimal WaterCharge { get; set; }
    public decimal ServiceCharge { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? VietQrPayload { get; set; }
    public string? VietQrImageUrl { get; set; }
    public string? Notes { get; set; }
}

public class ExternalRoomOptionViewModel
{
    public long Id { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class ExternalContractOptionViewModel
{
    public long Id { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public decimal MonthlyRent { get; set; }
    public string Status { get; set; } = string.Empty;
    public ExternalTenantInfoViewModel? Tenant { get; set; }
}

public class ExternalTenantInfoViewModel
{
    public string FullName { get; set; } = string.Empty;
    public long? UserId { get; set; }
}

public class BillingPageViewModel
{
    public string ActiveTab { get; set; } = "invoices";
    public string CurrentRole { get; set; } = string.Empty;
    public int? FilterMonth { get; set; }
    public int? FilterYear { get; set; }
    public string? FilterStatus { get; set; }
    public List<MeterReadingViewModel> MeterReadings { get; set; } = new();
    public List<InvoiceViewModel> Invoices { get; set; } = new();
    public List<ExternalRoomOptionViewModel> Rooms { get; set; } = new();
    public List<ExternalContractOptionViewModel> ActiveContracts { get; set; } = new();
}