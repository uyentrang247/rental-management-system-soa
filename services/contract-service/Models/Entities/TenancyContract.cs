using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

public class TenancyContract : BaseEntity
{
    [Required, MaxLength(30)]
    public string ContractCode { get; set; } = string.Empty; // Định dạng HD-YYYYMM-NNN

    public long LandlordId { get; set; }
    public long BranchId { get; set; }
    public long RoomId { get; set; }

    [MaxLength(50)]
    public string RoomCode { get; set; } = string.Empty;
    public int RoomMaxOccupants { get; set; } = 2; // Sức chứa tối đa của phòng

    public long TenantId { get; set; } // Người đứng tên ký đại diện
    public TenantProfile? Tenant { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }

    public decimal MonthlyRent { get; set; }     // Giá thuê thỏa thuận
    public decimal DepositAmount { get; set; }   // Tiền cọc
    public int BillingCycleDay { get; set; } = 5; // Ngày chốt tiền hàng tháng

    [MaxLength(1000)]
    public string? Notes { get; set; } // Ghi chú điều khoản khi lập hợp đồng

    // DRAFT | ACTIVE | ENDED | CANCELLED
    [Required, MaxLength(20)]
    public string Status { get; set; } = "DRAFT";

    // Thông tin quyết toán khi thanh lý (UC-04)
    public decimal? DepositRefundAmount { get; set; }
    public decimal? DeductionAmount { get; set; }
    [MaxLength(500)]
    public string? TerminationNote { get; set; }

    // Trừ cọc vì trả phòng trước hạn mà báo thiếu ngày
    public decimal? EarlyTerminationPenalty { get; set; }

    // Khách báo trả phòng: thời điểm báo và ngày dự kiến trả
    public DateTime? MoveOutNoticeAt { get; set; }
    public DateTime? PlannedMoveOutDate { get; set; }
    [MaxLength(500)]
    public string? MoveOutNote { get; set; }

    public void ClearMoveOutNotice()
    {
        MoveOutNoticeAt = null;
        PlannedMoveOutDate = null;
        MoveOutNote = null;
    }

    public ICollection<ContractMember> Members { get; set; } = new List<ContractMember>();
    public ICollection<HandoverRecord> HandoverRecords { get; set; } = new List<HandoverRecord>();
}