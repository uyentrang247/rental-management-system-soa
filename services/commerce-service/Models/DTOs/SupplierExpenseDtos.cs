using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Commerce.Models.DTOs;

public record CreateSupplierExpense(
    [Range(1, 9999)] int Year,
    [Range(1, 12)] int Month,
    [Required, RegularExpression("ELECTRICITY|WATER|OTHER")] string Category,
    [Required, StringLength(200)] string SupplierName,
    [Required] DateOnly? PaidOn,
    [Range(typeof(long), "1", "9223372036854775807")] long Amount,
    [StringLength(500)] string? Note);

public record SupplierExpenseDto(
    long Id, int Year, int Month, string Category, string SupplierName,
    DateOnly PaidOn, long Amount, string? Note);

public record SupplierExpensePeriod(
    int Year, int Month, List<SupplierExpenseDto> Items, decimal TotalAmount);
