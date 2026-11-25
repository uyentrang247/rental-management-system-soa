using System;
using System.ComponentModel.DataAnnotations;
using RentalManagement.Common;

namespace RentalManagement.Services.Contract.Models.Entities;

public class ContractMember : BaseEntity
{
    public long ContractId { get; set; }
    public TenancyContract? Contract { get; set; }

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, StringLength(12, MinimumLength = 12)]
    public string IdentityCard { get; set; } = string.Empty;

    [Required, StringLength(10, MinimumLength = 10)]
    public string PhoneNumber { get; set; } = string.Empty;

    [MaxLength(50)]
    public string Relationship { get; set; } = "Bạn ở ghép"; // Bạn cùng phòng, Người thân...

    public DateTime MoveInDate { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
}