using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

// Yêu cầu gia hạn do khách thuê gửi, chờ chủ trọ duyệt
public class ContractRenewalRequest : BaseEntity
{
    public long ContractId { get; set; }
    public int ExtendMonths { get; set; }
    [MaxLength(500)]
    public string? Note { get; set; }

    // PENDING (chờ chủ trọ) | OFFERED (chủ trọ báo giá mới, chờ khách đồng ý) | APPROVED | REJECTED | CANCELLED
    [Required, MaxLength(20)]
    public string Status { get; set; } = "PENDING";
    [MaxLength(500)]
    public string? ResponseNote { get; set; }
    public DateTime? RespondedAt { get; set; }
    public decimal? OfferedMonthlyRent { get; set; }
    public DateTime? TenantSeenAt { get; set; } // khách đã đọc thông báo kết quả

    public static readonly string[] OpenStatuses = { "PENDING", "OFFERED" };

    public void Close(string status, string? note = null)
    {
        Status = status;
        ResponseNote = note;
        RespondedAt = UpdatedAt = DateTime.UtcNow;
    }
}
