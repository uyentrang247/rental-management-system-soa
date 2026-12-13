using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Contract.Models.DTOs;

public class CreateTenantDto
{
    public long LandlordId { get; set; } = 1;

    [Required(ErrorMessage = "Họ tên không được để trống"), MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, RegularExpression(@"^\d{12}$", ErrorMessage = "CCCD phải gồm đúng 12 chữ số")]
    public string IdentityCard { get; set; } = string.Empty;

    [Required, RegularExpression(@"^0\d{9}$", ErrorMessage = "Số điện thoại phải gồm đúng 10 chữ số bắt đầu bằng 0")]
    public string PhoneNumber { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Email không đúng định dạng")]
    public string? Email { get; set; }

    public DateTime? DateOfBirth { get; set; }
    public string? Hometown { get; set; }
    public string? TemporaryResidenceUrl { get; set; }
}

public class CreateContractDto
{
    public long LandlordId { get; set; } = 1;
    public long BranchId { get; set; }

    [Required]
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int RoomMaxOccupants { get; set; } = 2;

    [Required]
    public long TenantId { get; set; }

    [Required]
    public DateTime StartDate { get; set; }

    [Required]
    public DateTime EndDate { get; set; }

    [Range(1, double.MaxValue, ErrorMessage = "Giá thuê phải lớn hơn 0")]
    public decimal MonthlyRent { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Tiền cọc không được âm")]
    public decimal DepositAmount { get; set; }

    [Range(1, 28)]
    public int BillingCycleDay { get; set; } = 5;

    // Biên bản nhận phòng kèm theo (tùy chọn lúc lập)
    public int InitialElectricReading { get; set; }
    public int InitialWaterReading { get; set; }
    public string? AssetChecklistJson { get; set; }
}

public class AddContractMemberDto
{
    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, RegularExpression(@"^\d{12}$", ErrorMessage = "CCCD người ở ghép phải đúng 12 chữ số")]
    public string IdentityCard { get; set; } = string.Empty;

    [Required, RegularExpression(@"^0\d{9}$", ErrorMessage = "SĐT người ở ghép phải đúng 10 chữ số")]
    public string PhoneNumber { get; set; } = string.Empty;

    public string Relationship { get; set; } = "Bạn ở ghép";
}

public class RenewContractDto
{
    [Required]
    public DateTime NewEndDate { get; set; }
    public decimal? NewMonthlyRent { get; set; }
    public string? Note { get; set; }
}

public class TerminateContractDto
{
    public DateTime ActualEndDate { get; set; } = DateTime.UtcNow;
    [Range(0, int.MaxValue)]
    public int FinalElectricReading { get; set; }
    [Range(0, int.MaxValue)]
    public int FinalWaterReading { get; set; }
    [Range(0, double.MaxValue)]
    public decimal DamageCompensation { get; set; } = 0; // Bồi thường hư hỏng thiết bị
    [Range(0, double.MaxValue)]
    public decimal UnpaidInvoiceAmount { get; set; } = 0; // Sprint 2: bỏ qua giá trị gửi lên, hệ thống tự lấy công nợ từ Billing
    [StringLength(500)]
    public string? TerminationNote { get; set; }
}

// Biên bản bàn giao tài sản (Sprint 2 - 3.1)
public static class HandoverTypes
{
    public const string CheckIn = "CHECK_IN";
    public const string CheckOut = "CHECK_OUT";
    public static readonly string[] All = { CheckIn, CheckOut };
}

public static class AssetConditions
{
    public const string Good = "GOOD";        // Hoạt động tốt
    public const string Damaged = "DAMAGED";  // Hư hỏng
    public const string Missing = "MISSING";  // Thất lạc / thiếu
    public const string None = "NONE";        // Phòng không trang bị
    public static readonly string[] All = { Good, Damaged, Missing, None };
}

public class HandoverAssetItemDto
{
    [Required(ErrorMessage = "Tên thiết bị không được để trống"), StringLength(60)]
    public string Name { get; set; } = string.Empty;

    [Required, RegularExpression("^(GOOD|DAMAGED|MISSING|NONE)$", ErrorMessage = "Tình trạng thiết bị không hợp lệ")]
    public string Condition { get; set; } = AssetConditions.Good;

    [StringLength(150)]
    public string? Note { get; set; }
}

public class UpsertHandoverRecordDto
{
    [Required, RegularExpression("^(CHECK_IN|CHECK_OUT)$", ErrorMessage = "Loại biên bản chỉ được là CHECK_IN hoặc CHECK_OUT")]
    public string HandoverType { get; set; } = HandoverTypes.CheckIn;

    [Required]
    public DateTime HandoverDate { get; set; } = DateTime.UtcNow;

    [Range(0, int.MaxValue, ErrorMessage = "Chỉ số điện không được âm")]
    public int ElectricMeterReading { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Chỉ số nước không được âm")]
    public int WaterMeterReading { get; set; }

    [MaxLength(20, ErrorMessage = "Biên bản tối đa 20 thiết bị")]
    public List<HandoverAssetItemDto> Assets { get; set; } = new();

    [Range(0, double.MaxValue, ErrorMessage = "Phí bồi thường không được âm")]
    public decimal DamageCompensation { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }
}

public class HandoverRecordDto
{
    public long Id { get; set; }
    public long ContractId { get; set; }
    public string HandoverType { get; set; } = string.Empty;
    public DateTime HandoverDate { get; set; }
    public int ElectricMeterReading { get; set; }
    public int WaterMeterReading { get; set; }
    public List<HandoverAssetItemDto> Assets { get; set; } = new();
    public decimal DamageCompensation { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

// Thanh lý & cấn trừ tiền cọc (Sprint 2 - 3.2, BR-03)
public class SettlementInvoiceDto
{
    public long Id { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public int BillingMonth { get; set; }
    public int BillingYear { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public string Status { get; set; } = string.Empty;
}

// Công nợ chưa thanh toán của 1 hợp đồng, lấy từ billing-service
public class BillingDebtSnapshot
{
    public decimal TotalOutstanding { get; set; }
    public List<SettlementInvoiceDto> Invoices { get; set; } = new();
}

public class SettlementPreviewDto
{
    public long ContractId { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool IsFinal { get; set; }                  // true: HĐ đã thanh lý, số liệu đã chốt
    public bool DebtAvailable { get; set; } = true;    // false: chưa lấy được công nợ từ Billing
    public decimal DepositAmount { get; set; }
    public decimal UnpaidDebt { get; set; }
    public decimal DamageCompensation { get; set; }
    public decimal TotalDeduction { get; set; }
    public decimal RefundAmount { get; set; }          // Dương: hoàn lại khách; Âm: khách đóng thêm
    public List<SettlementInvoiceDto> UnpaidInvoices { get; set; } = new();
    public DateTime? ActualEndDate { get; set; }
    public int? FinalElectricReading { get; set; }
    public int? FinalWaterReading { get; set; }
}

// DTOs giao tiếp liên dịch vụ (Cross-service SOA)
public class ProvisionTenantRequest
{
    public long TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
}

public class ProvisionTenantResponse
{
    public long UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string TemporaryPassword { get; set; } = string.Empty;
}
