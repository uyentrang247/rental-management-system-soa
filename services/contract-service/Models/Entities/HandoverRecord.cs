using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

public class HandoverRecord : BaseEntity
{
    public long ContractId { get; set; }
    public TenancyContract? Contract { get; set; }

    // CHECK_IN (Nhận phòng) | CHECK_OUT (Trả phòng thanh lý)
    [Required, MaxLength(20)]
    public string HandoverType { get; set; } = "CHECK_IN";

    public DateTime HandoverDate { get; set; } = DateTime.UtcNow;

    public int ElectricMeterReading { get; set; } // Chỉ số điện bàn giao
    public int WaterMeterReading { get; set; }    // Chỉ số nước bàn giao

    [MaxLength(4000)]
    public string AssetChecklistJson { get; set; } = "[]"; // Danh sách thiết bị: Giường, tủ, máy lạnh, chìa khóa...

    public decimal DamageCompensation { get; set; } = 0; // Phí bồi thường hư hỏng khi trả phòng
    [MaxLength(500)]
    public string? Notes { get; set; }
}