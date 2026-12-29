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
    public long LandlordId { get; set; }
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
    public decimal MaintenanceCharge { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? VietQrPayload { get; set; }
    public string? VietQrImageUrl { get; set; }
    public string? BankId { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankAccountName { get; set; }
    public string? Notes { get; set; }
}

public class LandlordBankAccountViewModel
{
    public long LandlordId { get; set; }
    public string BankId { get; set; } = "MB";
    public string BankBin { get; set; } = "970422";
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public bool IsDefaultFallback { get; set; }
}

public class LandlordBillingSettingsViewModel
{
    public long LandlordId { get; set; }
    public decimal ElectricityUnitPrice { get; set; } = 3500m;
    public decimal WaterUnitPrice { get; set; } = 15000m;
    public decimal DefaultServiceCharge { get; set; } = 100000m;
    public bool IsDefaultFallback { get; set; }
}

public class GenerateSelectedInvoiceItemRequest
{
    public long RoomId { get; set; }
    public decimal ServiceCharge { get; set; }
    public string? Notes { get; set; }
}

public class GenerateSelectedInvoicesRequest
{
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }
    public decimal DefaultElectricityUnitPrice { get; set; }
    public decimal DefaultWaterUnitPrice { get; set; }
    public decimal DefaultServiceCharge { get; set; }
    public string? Notes { get; set; }
    public bool SavePricingAsDefault { get; set; }
    public List<GenerateSelectedInvoiceItemRequest> Items { get; set; } = new();
}

public class InvoiceReminderLogViewModel
{
    public long Id { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public long LandlordId { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public decimal RemainingAmount { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string DeliveryMode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime SentAt { get; set; }
}

public class ExternalRoomOptionViewModel
{
    public long Id { get; set; }
    public long BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class ExternalContractOptionViewModel
{
    public long Id { get; set; }
    public long BranchId { get; set; }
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
    public string? Email { get; set; }
}

public class BillingPageViewModel
{
    public string ActiveTab { get; set; } = "invoices";
    public string CurrentRole { get; set; } = string.Empty;
    public int? FilterMonth { get; set; }
    public int? FilterYear { get; set; }
    public long? FilterBranchId { get; set; }
    public string? FilterStatus { get; set; }
    public long? FilterRoomId { get; set; }
    public List<MeterReadingViewModel> MeterReadings { get; set; } = new();
    public List<InvoiceViewModel> Invoices { get; set; } = new();
    public List<ExternalRoomOptionViewModel> Rooms { get; set; } = new();
    public List<ExternalContractOptionViewModel> ActiveContracts { get; set; } = new();
    public LandlordBankAccountViewModel? BankAccount { get; set; }
    public LandlordBillingSettingsViewModel? BillingSettings { get; set; }
    public HashSet<string> AllInvoicedKeys { get; set; } = new();
    public List<InvoiceReminderLogViewModel> ReminderLogs { get; set; } = new();
}