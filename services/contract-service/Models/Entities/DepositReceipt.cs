using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

// Phiếu thu tiền cọc: ghi rõ từng người trong phòng đã đóng bao nhiêu, lúc nào
public class DepositReceipt : BaseEntity
{
    public long ContractId { get; set; }
    public long? MemberId { get; set; } // null = người đại diện ký hợp đồng

    [Required, MaxLength(150)]
    public string PayerName { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    // CASH | TRANSFER
    [Required, MaxLength(20)]
    public string Method { get; set; } = "CASH";

    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
    [MaxLength(300)]
    public string? Note { get; set; }
    public long RecordedByUserId { get; set; }
}
