using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;
using RentalManagement.Services.Room.Common;

namespace RentalManagement.Services.Room.Models.Entities;

public class RoomWaitlist : BaseEntity
{
    public long RoomId { get; set; }

    [Required]
    [MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    [MaxLength(20)]
    public string PhoneNumber { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? Email { get; set; }

    public DateTime? DesiredMoveInDate { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = WaitlistStatuses.Waiting;

    public int PriorityOrder { get; set; } = 1;

    public RoomEntity Room { get; set; } = null!;
}
