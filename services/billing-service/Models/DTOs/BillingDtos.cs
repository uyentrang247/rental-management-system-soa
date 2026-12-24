using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Billing.Models.DTOs;

// ==================== 1. METER READING DTOs ====================
public class CreateMeterReadingRequest
{
    [Required]
    public long RoomId { get; set; }

    [Required, MaxLength(50)]
    public string RoomCode { get; set; } = string.Empty;

    [Range(1, 12, ErrorMessage = "Tháng tính tiền phải từ 1 đến 12.")]
    public int BillingMonth { get; set; }

    [Range(2020, 2100, ErrorMessage = "Năm tính tiền không hợp lệ.")]
    public int BillingYear { get; set; }

    [Range(0, int.MaxValue)]
    public int ElectricityOld { get; set; }

    [Range(0, int.MaxValue)]
    public int ElectricityNew { get; set; }

    [Range(0, int.MaxValue)]
    public int WaterOld { get; set; }

    [Range(0, int.MaxValue)]
    public int WaterNew { get; set; }
}

public class UpdateMeterReadingRequest
{
    [Range(0, int.MaxValue)]
    public int ElectricityOld { get; set; }

    [Range(0, int.MaxValue)]
    public int ElectricityNew { get; set; }

    [Range(0, int.MaxValue)]
    public int WaterOld { get; set; }

    [Range(0, int.MaxValue)]
    public int WaterNew { get; set; }
}

public class MeterReadingDto
{
    public long Id { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }
    public int ElectricityOld { get; set; }
    public int ElectricityNew { get; set; }
    public int ElectricityUsed => ElectricityNew - ElectricityOld;
    public int WaterOld { get; set; }
    public int WaterNew { get; set; }
    public int WaterUsed => WaterNew - WaterOld;
    public DateTime CreatedAt { get; set; }
}

// ==================== 2. INVOICE DTOs ====================
public class GenerateInvoiceRequest
{
    [Required]
    public long RoomId { get; set; }

    public long? ContractId { get; set; }
    public string? RoomCode { get; set; }
    public string? TenantName { get; set; }
    public long? TenantUserId { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? MonthlyRent { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? ElectricityUnitPrice { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? WaterUnitPrice { get; set; }

    [Range(1, 12)]
    public int BillingMonth { get; set; }

    [Range(2020, 2100)]
    public int BillingYear { get; set; }

    [Range(0, double.MaxValue)]
    public decimal ServiceCharge { get; set; } = 0m;

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public class BatchGenerateInvoiceRequest
{
    [Range(1, 12)]
    public int BillingMonth { get; set; }

    [Range(2020, 2100)]
    public int BillingYear { get; set; }

    [Range(0, double.MaxValue)]
    public decimal DefaultMonthlyRent { get; set; } = 2500000m;

    [Range(0, double.MaxValue)]
    public decimal DefaultElectricityUnitPrice { get; set; } = 3500m;

    [Range(0, double.MaxValue)]
    public decimal DefaultWaterUnitPrice { get; set; } = 15000m;

    [Range(0, double.MaxValue)]
    public decimal DefaultServiceCharge { get; set; } = 100000m;

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public class BatchGenerateInvoiceResultDto
{
    public int CreatedCount { get; set; }
    public int SkippedCount { get; set; }
    public List<string> CreatedCodes { get; set; } = new();
}

public class UpdateInvoiceRequest
{
    [Range(0, double.MaxValue, ErrorMessage = "Phí dịch vụ không được âm.")]
    public decimal ServiceCharge { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public class InvoiceDto
{
    public long Id { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public long LandlordId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public long? TenantUserId { get; set; }
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }

    public decimal RoomCharge { get; set; }
    public decimal ElectricityCharge { get; set; }
    public decimal WaterCharge { get; set; }
    public decimal ServiceCharge { get; set; }
    public decimal MaintenanceCharge { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount => TotalAmount - PaidAmount;

    public DateTime DueDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? VietQrPayload { get; set; }
    public string? VietQrImageUrl { get; set; }
    public string? BankId { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankAccountName { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ==================== 3. VIETQR & PAYMENT DTOs ====================
public class VietQrResultDto
{
    public string BankId { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public string QrImageUrl { get; set; } = string.Empty;
}

public class CreatePaymentRequest
{
    [Required]
    public long InvoiceId { get; set; }

    [Range(1, double.MaxValue, ErrorMessage = "Số tiền thanh toán phải lớn hơn 0.")]
    public decimal Amount { get; set; }

    [Required, MaxLength(30)]
    public string PaymentMethod { get; set; } = "VIETQR";

    [MaxLength(300)]
    public string? Notes { get; set; }

    [MaxLength(150)]
    public string? BankTransactionReference { get; set; }

    public DateTime? BankTransferredAt { get; set; }
}

public class PaymentDto
{
    public long Id { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string PaymentMethod { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTime PaidAt { get; set; }
    public string? Notes { get; set; }
    public string? BankTransactionReference { get; set; }
    public DateTime? BankTransferredAt { get; set; }
    public long? RecordedByUserId { get; set; }
    public string InvoiceStatus { get; set; } = string.Empty;
    public decimal RemainingBalance { get; set; }
}

// ==================== 4. COMMERCE MAINTENANCE CHARGE DTO ====================
public class UnbilledMaintenanceChargeDto
{
    public long TicketId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public decimal TenantCharge { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
// ==================== 5. WEBHOOK & BANK ACCOUNT DTOs ====================
public class VietQrWebhookRequest
{
    [Required(ErrorMessage = "Thiếu mã giao dịch ngân hàng (TransactionId).")]
    [MaxLength(150)]
    public string TransactionId { get; set; } = string.Empty;

    [Range(1, double.MaxValue, ErrorMessage = "Số tiền giao dịch phải lớn hơn 0.")]
    public decimal Amount { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(50)]
    public string? InvoiceCode { get; set; }
}

public class SimulateWebhookRequest
{
    [Required]
    public long InvoiceId { get; set; }

    [Range(1, double.MaxValue, ErrorMessage = "Số tiền mô phỏng phải lớn hơn 0.")]
    public decimal? Amount { get; set; }

    [MaxLength(150)]
    public string? TransactionId { get; set; }
}

public class UpsertBankAccountRequest
{
    [Required(ErrorMessage = "Vui lòng chọn ngân hàng.")]
    [MaxLength(20)]
    public string BankId { get; set; } = "MB";

    [MaxLength(10)]
    public string? BankBin { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập số tài khoản.")]
    [RegularExpression(@"^[0-9A-Za-z]{6,25}$", ErrorMessage = "Số tài khoản gồm 6–25 ký tự chữ/số, không chứa khoảng trắng.")]
    public string AccountNo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên chủ tài khoản.")]
    [MaxLength(120)]
    public string AccountName { get; set; } = string.Empty;
}

public class LandlordBankAccountDto
{
    public long LandlordId { get; set; }
    public string BankId { get; set; } = string.Empty;
    public string BankBin { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public bool IsDefaultFallback { get; set; }
}
// ==================== 6. INVOICE REMINDER DTOs ====================
public class SendInvoiceReminderRequest
{
    public string RecipientMode { get; set; } = "CONTRACT";
    [EmailAddress(ErrorMessage = "Email người nhận không đúng định dạng.")]
    public string? RecipientEmail { get; set; }

    [MaxLength(300)]
    public string? CustomNote { get; set; }
}

public class InvoiceReminderLogDto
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
