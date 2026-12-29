using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Models.DTOs;

public class CreateRenewalRequestDto
{
    [Range(1, LeasePolicy.MaxTermMonths, ErrorMessage = "Thời gian gia hạn phải từ 1 đến 60 tháng")]
    public int ExtendMonths { get; set; }
    [StringLength(500, ErrorMessage = "Lời nhắn tối đa 500 ký tự")]
    public string? Note { get; set; }
}

public class ApproveRenewalRequestDto
{
    [Range(LeasePolicy.MinMonthlyRent, LeasePolicy.MaxMoney, ErrorMessage = "Giá thuê phải từ 500.000 đ đến 1 tỷ đồng")]
    public decimal? NewMonthlyRent { get; set; } // bỏ trống = giữ giá hiện tại
}

public class RejectRenewalRequestDto
{
    [Required(ErrorMessage = "Vui lòng nhập lý do từ chối"), StringLength(500, ErrorMessage = "Lý do tối đa 500 ký tự")]
    public string Reason { get; set; } = string.Empty;
}

public class PendingRenewalRequestDto
{
    public long RequestId { get; set; }
    public long ContractId { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string TenantPhone { get; set; } = string.Empty;
    public DateTime EndDate { get; set; }
    public int ExtendMonths { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal? OfferedMonthlyRent { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Thông báo kết quả yêu cầu gia hạn cho khách thuê
public class RenewalNoticeDto
{
    public long RequestId { get; set; }
    public long ContractId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty; // OFFERED | APPROVED | REJECTED
    public int ExtendMonths { get; set; }
    public string? ResponseNote { get; set; }
    public DateTime EndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal? OfferedMonthlyRent { get; set; }
    public DateTime? RespondedAt { get; set; }
}
