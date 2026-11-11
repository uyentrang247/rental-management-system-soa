using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using RentalManagement.Backend.Common;

namespace RentalManagement.Backend.Models.Entities;

public class Branch : BaseEntity
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(255)]
    public string Address { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? District { get; set; }

    [MaxLength(100)]
    public string? City { get; set; }

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    [MaxLength(255)]
    public string? NearbyLandmarks { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public long LandlordId { get; set; }
    public bool IsActive { get; set; } = true;

    public User? Landlord { get; set; }
    public ICollection<Room> Rooms { get; set; } = new List<Room>();
}

public class Room : BaseEntity
{
    public long BranchId { get; set; }

    [Required, MaxLength(30)]
    public string RoomCode { get; set; } = string.Empty;

    public int Floor { get; set; } = 1;
    public double AreaSqm { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal MonthlyRent { get; set; }

    public int MaxOccupants { get; set; } = 2;

    [Required, MaxLength(30)]
    public string Status { get; set; } = RoomStatuses.Available;

    [MaxLength(500)]
    public string? Amenities { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public Branch? Branch { get; set; }
}

public class RoomWaitlist : BaseEntity
{
    public long? PreferredBranchId { get; set; }

    [Required, MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Phone { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? Email { get; set; }

    [MaxLength(500)]
    public string? DesiredCriteria { get; set; }

    [Required, MaxLength(30)]
    public string Status { get; set; } = "WAITING";

    public Branch? PreferredBranch { get; set; }
}
