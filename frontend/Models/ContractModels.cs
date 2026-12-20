using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Frontend.Models;


public class TenantViewModel
{
    public int Id { get; set; }
    public int LandlordId { get; set; } = 1;

    [Required(ErrorMessage = "Vui lòng nhập họ tên khách thuê")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số CCCD/CMND")]
    [RegularExpression(@"^\d{12}$", ErrorMessage = "CCCD phải gồm đúng 12 chữ số.")]
    public string IdentityCard { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số điện thoại")]
    [RegularExpression(@"^0\d{9}$", ErrorMessage = "Số điện thoại phải gồm đúng 10 chữ số và bắt đầu bằng 0.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    public string? Email { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Hometown { get; set; }
    public string? TemporaryResidenceUrl { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ContractMemberViewModel
{
    public int Id { get; set; }
    public int ContractId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string IdentityCard { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Relationship { get; set; }
    public DateTime JoinedDate { get; set; }
    public bool IsActive { get; set; }
}

public class ContractViewModel
{
    public int Id { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public int LandlordId { get; set; }
    public int BranchId { get; set; }
    public int RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int RoomMaxOccupants { get; set; }
    public int TenantId { get; set; }
    public TenantViewModel? Tenant { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal DepositAmount { get; set; }
    public int BillingCycleDay { get; set; }
    public string Status { get; set; } = "DRAFT";
    public string? Notes { get; set; }
    public List<ContractMemberViewModel> Members { get; set; } = new();
    public List<HandoverRecordViewModel> Handovers { get; set; } = new();
}

// Sprint 2 - 3.1: Biên bản bàn giao tài sản
public class HandoverAssetItem
{
    [Required, StringLength(60)]
    public string Name { get; set; } = string.Empty;
    [Required]
    public string Condition { get; set; } = "GOOD";
    [StringLength(150)]
    public string? Note { get; set; }
}

public class HandoverRecordViewModel
{
    public long Id { get; set; }
    public long ContractId { get; set; }
    public string HandoverType { get; set; } = "CHECK_IN";
    public DateTime HandoverDate { get; set; }
    public int ElectricMeterReading { get; set; }
    public int WaterMeterReading { get; set; }
    public List<HandoverAssetItem> Assets { get; set; } = new();
    public decimal DamageCompensation { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class UpsertHandoverRequest
{
    [Required]
    public string HandoverType { get; set; } = "CHECK_IN";
    [Required]
    public DateTime HandoverDate { get; set; } = DateTime.Today;
    [Range(0, int.MaxValue, ErrorMessage = "Chỉ số điện không được âm")]
    public int ElectricMeterReading { get; set; }
    [Range(0, int.MaxValue, ErrorMessage = "Chỉ số nước không được âm")]
    public int WaterMeterReading { get; set; }
    public List<HandoverAssetItem> Assets { get; set; } = new();
    [Range(0, double.MaxValue, ErrorMessage = "Phí bồi thường không được âm")]
    public decimal DamageCompensation { get; set; }
    [StringLength(500)]
    public string? Notes { get; set; }
}

// Sprint 2 - 3.2: Bảng quyết toán / hoàn cọc
public class SettlementInvoiceViewModel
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

public class SettlementPreviewViewModel
{
    public long ContractId { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool IsFinal { get; set; }
    public bool DebtAvailable { get; set; } = true;
    public decimal DepositAmount { get; set; }
    public decimal UnpaidDebt { get; set; }
    public decimal DamageCompensation { get; set; }
    public decimal TotalDeduction { get; set; }
    public decimal RefundAmount { get; set; }
    public List<SettlementInvoiceViewModel> UnpaidInvoices { get; set; } = new();
    public DateTime? ActualEndDate { get; set; }
    public int? FinalElectricReading { get; set; }
    public int? FinalWaterReading { get; set; }
}

public class TerminateContractPageViewModel
{
    public ContractViewModel Contract { get; set; } = new();
    public SettlementPreviewViewModel Settlement { get; set; } = new();
    public TerminateContractRequest Request { get; set; } = new();
}

// Sprint 2 - 3.3: Các tab lọc trạng thái trên danh sách hợp đồng
public record ContractStatusTab(string? Value, string Label, string ApiStatuses, string Css);

public static class ContractStatusTabs
{
    public static readonly ContractStatusTab[] All =
    {
        new(null, "Tất cả", "", "primary"),
        new("DRAFT", "Nháp (DRAFT)", "DRAFT", "secondary"),
        new("ACTIVE", "Đang hiệu lực (ACTIVE)", "ACTIVE", "success"),
        new("TERMINATED", "Đã thanh lý (TERMINATED)", "TERMINATED", "danger"),
        // Gồm cả các HĐ đang dở dang đồng bộ liên dịch vụ, cũng cần quản trị viên kiểm tra
        new("RECOVERY_REQUIRED", "Cần đối soát (RECOVERY_REQUIRED)", "RECOVERY_REQUIRED,ACTIVATING,TERMINATING", "warning")
    };

    public static ContractStatusTab? Find(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        if (status.Equals("ENDED", StringComparison.OrdinalIgnoreCase)) status = "TERMINATED"; // liên kết cũ
        return All.FirstOrDefault(t => t.Value != null && t.Value.Equals(status, StringComparison.OrdinalIgnoreCase));
    }

    public static (string Label, string Css) Badge(string status) => status switch
    {
        "DRAFT" => ("Bản nháp", "bg-secondary"),
        "ACTIVE" => ("Đang hiệu lực", "bg-success"),
        "ENDED" or "TERMINATED" => ("Đã thanh lý", "bg-dark"),
        "RECOVERY_REQUIRED" => ("Cần đối soát", "bg-warning text-dark"),
        "ACTIVATING" => ("Đang kích hoạt", "bg-info text-dark"),
        "TERMINATING" => ("Đang thanh lý", "bg-info text-dark"),
        "CANCELLED" => ("Đã hủy", "bg-secondary"),
        _ => (status, "bg-danger")
    };
}

public static class HandoverDisplay
{
    // Danh mục thiết bị mặc định gợi ý khi lập biên bản
    public static readonly string[] DefaultAssets =
    {
        "Giường", "Tủ quần áo", "Máy lạnh", "Quạt", "Vòi sen", "Bình nóng lạnh",
        "Bàn học", "Khóa từ / chìa khóa", "Đèn chiếu sáng"
    };

    public static readonly (string Value, string Label)[] Conditions =
    {
        ("GOOD", "Tốt"), ("DAMAGED", "Hư hỏng"), ("MISSING", "Thiếu / mất"), ("NONE", "Không trang bị")
    };

    public static string TypeLabel(string type) => type == "CHECK_OUT" ? "Trả phòng" : "Nhận phòng";

    public static string ConditionLabel(string condition) =>
        Conditions.FirstOrDefault(c => c.Value == condition).Label ?? condition;

    public static string ConditionBadge(string condition) => condition switch
    {
        "GOOD" => "bg-success",
        "DAMAGED" => "bg-danger",
        "MISSING" => "bg-warning text-dark",
        _ => "bg-secondary"
    };
}

public class CreateContractRequest
{
    [Required(ErrorMessage = "Vui lòng chọn khách thuê")]
    public int TenantId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã ID phòng")]
    public int RoomId { get; set; } = 1;

    [Required]
    public DateTime StartDate { get; set; } = DateTime.Today;

    [Required]
    public DateTime EndDate { get; set; } = DateTime.Today.AddMonths(6);

    [Required]
    public decimal MonthlyRent { get; set; } = 2500000;

    public decimal DepositAmount { get; set; } = 2500000;
    public int PaymentCycleDays { get; set; } = 30;
    public string? Notes { get; set; }
}

public class TerminateContractRequest
{
    [Required]
    public DateTime ActualEndDate { get; set; }
    [Range(0, int.MaxValue)]
    public int FinalElectricReading { get; set; }
    [Range(0, int.MaxValue)]
    public int FinalWaterReading { get; set; }
    [Range(0, double.MaxValue)]
    public decimal DamageCompensation { get; set; }
    [StringLength(500)]
    public string? TerminationNote { get; set; }
}

public class AddMemberRequest
{
    [Required(ErrorMessage = "Vui lòng nhập họ tên người ở ghép")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập CCCD")]
    public string IdentityCard { get; set; } = string.Empty;

    public string? PhoneNumber { get; set; }
    public string? Relationship { get; set; } = "Bạn cùng phòng";
}
