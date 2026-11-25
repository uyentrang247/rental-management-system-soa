using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Room.Models.Entities;

public class Branch : BaseEntity
{
    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(300)]
    public string Address { get; set; } = string.Empty;

    [MaxLength(100)]
    public string District { get; set; } = string.Empty;

    [MaxLength(100)]
    public string City { get; set; } = "Gia Lai";

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    [MaxLength(250)]
    public string? Landmark { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>
    /// Mã tài khoản chủ trọ sở hữu chi nhánh (liên kết logic với Auth Service).
    /// </summary>
    public long LandlordId { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<RoomEntity> Rooms { get; set; } = new List<RoomEntity>();
}
