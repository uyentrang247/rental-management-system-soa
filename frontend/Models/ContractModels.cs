using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Frontend.Models;


public class TenantViewModel
{
    public int Id { get; set; }
    public int LandlordId { get; set; } = 1;

    [Required(ErrorMessage = "Vui lòng nhập họ tên khách thuê")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số CCCD/CMND")]
    [RegularExpression(@"^\d{12}$", ErrorMessage = "CCCD phải gồm đúng 12 chữ số.")]
    public string IdentityCard { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số điện thoại")]
    [RegularExpression(@"^0\d{9}$", ErrorMessage = "Số điện thoại phải gồm đúng 10 chữ số và bắt đầu bằng 0.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    public string? Email { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Hometown { get; set; }
    public string? TemporaryResidenceUrl { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ContractMemberViewModel
{
    public int Id { get; set; }
    public int ContractId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string IdentityCard { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Relationship { get; set; }
    public DateTime JoinedDate { get; set; }
    public bool IsActive { get; set; }
}

public class ContractViewModel
{
    public int Id { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public int LandlordId { get; set; }
    public int BranchId { get; set; }
    public int RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public int RoomMaxOccupants { get; set; }
    public int TenantId { get; set; }
    public TenantViewModel? Tenant { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal DepositAmount { get; set; }
    public int BillingCycleDay { get; set; }
    public string Status { get; set; } = "DRAFT";
    public string? Notes { get; set; }
    public List<ContractMemberViewModel> Members { get; set; } = new();
}

public class CreateContractRequest
{
    [Required(ErrorMessage = "Vui lòng chọn khách thuê")]
    public int TenantId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã ID phòng")]
    public int RoomId { get; set; } = 1;

    [Required]
    public DateTime StartDate { get; set; } = DateTime.Today;

    [Required]
    public DateTime EndDate { get; set; } = DateTime.Today.AddMonths(6);

    [Required]
    public decimal MonthlyRent { get; set; } = 2500000;

    public decimal DepositAmount { get; set; } = 2500000;
    public int PaymentCycleDays { get; set; } = 30;
    public string? Notes { get; set; }
}

public class TerminateContractRequest
{
    [Required]
    public DateTime ActualEndDate { get; set; }
    [Range(0, int.MaxValue)]
    public int FinalElectricReading { get; set; }
    [Range(0, int.MaxValue)]
    public int FinalWaterReading { get; set; }
    [Range(0, double.MaxValue)]
    public decimal DamageCompensation { get; set; }
    [StringLength(500)]
    public string? TerminationNote { get; set; }
}

public class AddMemberRequest
{
    [Required(ErrorMessage = "Vui lòng nhập họ tên người ở ghép")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập CCCD")]
    public string IdentityCard { get; set; } = string.Empty;

    public string? PhoneNumber { get; set; }
    public string? Relationship { get; set; } = "Bạn cùng phòng";
}
