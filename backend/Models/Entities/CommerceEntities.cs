using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using RentalManagement.Backend.Common;

namespace RentalManagement.Backend.Models.Entities;

public class UtilityProduct : BaseEntity
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    public string Category { get; set; } = "UTILITY";

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(30)]
    public string Unit { get; set; } = "Lần";

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPrice { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CostPrice { get; set; }

    public int StockQuantity { get; set; }
    public bool IsAvailable { get; set; } = true;
}

public class ServiceOrder : BaseEntity
{
    [Required, MaxLength(40)]
    public string OrderCode { get; set; } = string.Empty;

    public long TenantUserId { get; set; }
    public long? RoomId { get; set; }

    [Required, MaxLength(120)]
    public string CustomerName { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalAmount { get; set; }

    [Required, MaxLength(30)]
    public string Status { get; set; } = "PENDING";

    [MaxLength(500)]
    public string? Notes { get; set; }

    public User? TenantUser { get; set; }
    public Room? Room { get; set; }
    public ICollection<ServiceOrderItem> Items { get; set; } = new List<ServiceOrderItem>();
}

public class ServiceOrderItem : BaseEntity
{
    public long ServiceOrderId { get; set; }
    public long UtilityProductId { get; set; }

    [Required, MaxLength(150)]
    public string ProductName { get; set; } = string.Empty;

    public int Quantity { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPrice { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CostPrice { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalPrice { get; set; }

    public ServiceOrder? ServiceOrder { get; set; }
    public UtilityProduct? UtilityProduct { get; set; }
}

public class SupplierExpense : BaseEntity
{
    public long? BranchId { get; set; }

    [Required, MaxLength(50)]
    public string ExpenseType { get; set; } = "EVN_ELECTRICITY";

    [Required, MaxLength(150)]
    public string SupplierName { get; set; } = string.Empty;

    public int ExpenseMonth { get; set; }
    public int ExpenseYear { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;

    [MaxLength(500)]
    public string? Description { get; set; }

    public Branch? Branch { get; set; }
}

public class MaintenanceTicket : BaseEntity
{
    public long RoomId { get; set; }
    public long ReportedByUserId { get; set; }

    [Required, MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string Description { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Priority { get; set; } = "MEDIUM";

    [Required, MaxLength(30)]
    public string Status { get; set; } = "OPEN";

    [Column(TypeName = "decimal(18,2)")]
    public decimal RepairCost { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public Room? Room { get; set; }
    public User? ReportedByUser { get; set; }
}

