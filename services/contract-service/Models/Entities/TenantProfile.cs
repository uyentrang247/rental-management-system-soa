using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

public class TenantProfile : BaseEntity
{
    public long LandlordId { get; set; } // Phân tách dữ liệu theo chủ trọ
    public long? UserId { get; set; }    // Liên kết ID tài khoản bên auth-service khi kích hoạt hợp đồng

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, StringLength(12, MinimumLength = 12)]
    public string IdentityCard { get; set; } = string.Empty; // CCCD 12 số

    [Required, StringLength(10, MinimumLength = 10)]
    public string PhoneNumber { get; set; } = string.Empty; // SĐT 10 số

    [MaxLength(150)]
    public string? Email { get; set; }

    public DateTime? DateOfBirth { get; set; }

    [MaxLength(250)]
    public string? Hometown { get; set; } // Quê quán

    [MaxLength(500)]
    public string? TemporaryResidenceUrl { get; set; } // Ảnh giấy tạm trú

    public ICollection<TenancyContract> Contracts { get; set; } = new List<TenancyContract>();
}