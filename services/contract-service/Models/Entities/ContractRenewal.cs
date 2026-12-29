using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

// FR-07: Lịch sử gia hạn, giữ lại thời hạn và giá thuê trước mỗi lần gia hạn
public class ContractRenewal : BaseEntity
{
    public long ContractId { get; set; }
    public DateTime OldEndDate { get; set; }
    public DateTime NewEndDate { get; set; }
    public decimal OldMonthlyRent { get; set; }
    public decimal NewMonthlyRent { get; set; }
    [MaxLength(500)]
    public string? Note { get; set; }
}
