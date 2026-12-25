using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Frontend.Models;

// Các kỳ hạn thuê cho chọn sẵn, hệ thống tự tính ngày kết thúc
public static class LeaseTerms
{
    public static readonly int[] Months = { 3, 6, 9, 12, 24 };          // lập hợp đồng mới
    public static readonly int[] RenewMonths = { 1, 3, 6, 9, 12, 24 };  // gia hạn thêm
    public const int RenewalRequestWindowDays = 90;                     // khớp LeasePolicy của contract-service
    public static string Label(int months) => months % 12 == 0 ? $"{months / 12} năm" : $"{months} tháng";
    public static string DaysLeftLabel(int days) => days < 0 ? $"quá hạn {-days} ngày" : days == 0 ? "hôm nay" : $"còn {days} ngày";
}

public class ExpiringContractViewModel
{
    public long ContractId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string TenantPhone { get; set; } = string.Empty;
    public DateTime EndDate { get; set; }
    public DateTime ExpectedVacantDate { get; set; }
    public int DaysLeft { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;

    public string DaysLabel => LeaseTerms.DaysLeftLabel(DaysLeft);
    public string LevelCss => Level switch { "URGENT" => "bg-danger", "WARNING" => "bg-warning text-dark", _ => "bg-secondary" };
    public string ReasonLabel => Reason switch
    {
        "MOVE_OUT_NOTICE" => "Khách đã báo trả phòng",
        "OVERDUE" => "Đã quá ngày trả phòng, chưa thanh lý",
        _ => "Sắp hết hạn hợp đồng"
    };
}

public class DepositSummaryViewModel
{
    public decimal RequiredAmount { get; set; }
    public decimal CollectedAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public bool IsFullyCollected { get; set; }
    public List<DepositShareViewModel> Shares { get; set; } = new();
    public List<DepositReceiptViewModel> Receipts { get; set; } = new();
}

public class DepositShareViewModel
{
    public long? MemberId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public decimal SuggestedAmount { get; set; }
    public decimal PaidAmount { get; set; }
}

public class DepositReceiptViewModel
{
    public long Id { get; set; }
    public string PayerName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public DateTime PaidAt { get; set; }
    public string? Note { get; set; }
}

public class ContractRenewalViewModel
{
    public DateTime OldEndDate { get; set; }
    public DateTime NewEndDate { get; set; }
    public decimal OldMonthlyRent { get; set; }
    public decimal NewMonthlyRent { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class RenewalRequestViewModel
{
    public long Id { get; set; }
    public int ExtendMonths { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ResponseNote { get; set; }
    public decimal? OfferedMonthlyRent { get; set; }
    public DateTime CreatedAt { get; set; }

    public string StatusLabel => Status switch
    {
        "APPROVED" => "Đã duyệt", "REJECTED" => "Bị từ chối", "CANCELLED" => "Khách đã hủy", _ => "Hết hiệu lực"
    };
}

public class PendingRenewalRequestViewModel
{
    public long ContractId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string TenantPhone { get; set; } = string.Empty;
    public DateTime EndDate { get; set; }
    public int ExtendMonths { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal? OfferedMonthlyRent { get; set; }
}

public class RenewalNoticeViewModel
{
    public long RequestId { get; set; }
    public long ContractId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int ExtendMonths { get; set; }
    public string? ResponseNote { get; set; }
    public DateTime EndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal? OfferedMonthlyRent { get; set; }
    public DateTime? RespondedAt { get; set; }
}

public class RequestRenewalForm
{
    [Range(1, 60)]
    public int ExtendMonths { get; set; }
    [StringLength(500)]
    public string? Note { get; set; }
}

public class ApproveRenewalForm
{
    [Range(500_000, 1_000_000_000)]
    public decimal NewMonthlyRent { get; set; }
}

public class RejectRenewalForm
{
    [Required, StringLength(500)]
    public string Reason { get; set; } = string.Empty;
}

// Dữ liệu bản in hợp đồng
public class ContractPrintViewModel
{
    public ContractViewModel Contract { get; set; } = new();
    public string? LandlordName { get; set; }
    public string? BranchName { get; set; }
    public string? Address { get; set; }
}

public class AddDepositRequest
{
    public long? MemberId { get; set; }
    [Range(1, 1_000_000_000)]
    public decimal Amount { get; set; }
    [Required]
    public string Method { get; set; } = "CASH";
}

public class RenewContractRequest
{
    [Range(1, 60)]
    public int ExtendMonths { get; set; }
    [Range(500_000, 1_000_000_000)]
    public decimal NewMonthlyRent { get; set; }
}

public class MoveOutNoticeRequest
{
    [Required]
    public DateTime? PlannedMoveOutDate { get; set; }
    [StringLength(500)]
    public string? Note { get; set; }
}
