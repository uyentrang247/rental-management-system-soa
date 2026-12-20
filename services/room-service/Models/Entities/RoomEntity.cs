using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using RentalManagement.Common;
using RentalManagement.Services.Room.Common;

namespace RentalManagement.Services.Room.Models.Entities;

[Table("Rooms")]
public class RoomEntity : BaseEntity
{
    public long BranchId { get; set; }

    [Required]
    [MaxLength(30)]
    public string RoomCode { get; set; } = string.Empty;

    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    public int Floor { get; set; } = 1;

    [Column(TypeName = "decimal(10,2)")]
    public decimal Area { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BasePrice { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal DepositAmount { get; set; }

    public int MaxOccupants { get; set; } = 2;

    [MaxLength(80)]
    public string RoomType { get; set; } = "Tiêu chuẩn";

    [MaxLength(300)]
    public string? Amenities { get; set; }

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = RoomStatuses.Available;

    /// <summary>
    /// Mã hợp đồng đang có hiệu lực (liên kết logic với Contract Service).
    /// Khi khác null, không được tự ý xóa hoặc chuyển phòng về AVAILABLE (BR-01).
    /// </summary>
    public long? ActiveContractId { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>
    /// Thời điểm hết hạn giữ chỗ 24h (Soft-lock). Null hoặc <= UtcNow nghĩa là không bị giữ chỗ.
    /// </summary>
    public DateTime? ReservedUntil { get; set; }

    public long? ReservedByUserId { get; set; }

    [MaxLength(120)]
    public string? ReservedByName { get; set; }

    [MaxLength(20)]
    public string? ReservedByPhone { get; set; }

    public Branch Branch { get; set; } = null!;

    public ICollection<RoomWaitlist> Waitlists { get; set; } = new List<RoomWaitlist>();
}
