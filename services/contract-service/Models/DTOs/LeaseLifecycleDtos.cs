using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Contract.Models.DTOs;

public class CreateDepositReceiptDto
{
    public long? MemberId { get; set; } // null = người đại diện

    [Range(1, 1_000_000_000, ErrorMessage = "Số tiền cọc phải lớn hơn 0")]
    public decimal Amount { get; set; }

    [Required, RegularExpression("^(CASH|TRANSFER)$", ErrorMessage = "Hình thức chỉ được là CASH hoặc TRANSFER")]
    public string Method { get; set; } = "CASH";

    [StringLength(300)]
    public string? Note { get; set; }
}

public class DepositReceiptDto
{
    public long Id { get; set; }
    public long? MemberId { get; set; }
    public string PayerName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public DateTime PaidAt { get; set; }
    public string? Note { get; set; }
}

public class DepositShareDto
{
    public long? MemberId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public decimal SuggestedAmount { get; set; } // Phần cọc gợi ý khi chia đều
    public decimal PaidAmount { get; set; }
}

public class DepositSummaryDto
{
    public decimal RequiredAmount { get; set; }
    public decimal CollectedAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    public bool IsFullyCollected { get; set; }
    public List<DepositShareDto> Shares { get; set; } = new();
    public List<DepositReceiptDto> Receipts { get; set; } = new();
}

public class MoveOutNoticeDto
{
    [Required]
    public DateTime PlannedMoveOutDate { get; set; }
    [StringLength(500)]
    public string? Note { get; set; }
}

public class ExpiringContractDto
{
    public long ContractId { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string TenantPhone { get; set; } = string.Empty;
    public DateTime EndDate { get; set; }
    public DateTime? PlannedMoveOutDate { get; set; }
    public DateTime ExpectedVacantDate { get; set; }
    public int DaysLeft { get; set; }
    public string Reason { get; set; } = string.Empty; // MOVE_OUT_NOTICE | EXPIRING | OVERDUE
    public string Level { get; set; } = string.Empty;  // URGENT | WARNING | NOTICE
}
