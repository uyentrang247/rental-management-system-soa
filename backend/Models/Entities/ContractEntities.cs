using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using RentalManagement.Backend.Common;

namespace RentalManagement.Backend.Models.Entities;

public class TenantProfile : BaseEntity
{
    public long? UserId { get; set; }

    [Required, MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Phone { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? Email { get; set; }

    [Required, MaxLength(20)]
    public string IdentityCardNumber { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Hometown { get; set; }

    public DateTime? DateOfBirth { get; set; }

    public User? User { get; set; }
}

public class Contract : BaseEntity
{
    [Required, MaxLength(40)]
    public string ContractCode { get; set; } = string.Empty;

    public long RoomId { get; set; }
    public long PrimaryTenantId { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal MonthlyRent { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal DepositAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ElectricityUnitPrice { get; set; } = 3500m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal WaterUnitPrice { get; set; } = 18000m;

    [Required, MaxLength(30)]
    public string Status { get; set; } = ContractStatuses.Draft;

    [MaxLength(500)]
    public string? Notes { get; set; }

    public Room? Room { get; set; }
    public TenantProfile? PrimaryTenant { get; set; }
    public ICollection<ContractMember> Members { get; set; } = new List<ContractMember>();
}

public class ContractMember : BaseEntity
{
    public long ContractId { get; set; }
    public long TenantProfileId { get; set; }
    public bool IsRepresentative { get; set; }
    public DateTime JoinedDate { get; set; } = DateTime.UtcNow;

    public Contract? Contract { get; set; }
    public TenantProfile? TenantProfile { get; set; }
}
