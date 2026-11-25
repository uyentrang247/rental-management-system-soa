using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace RentalManagement.Services.Commerce.Models.DTOs;

public record CreateMaintenanceTicket(
    [Range(typeof(long), "1", "9223372036854775807")] long ContractId,
    [Required, StringLength(1000)] string Description,
    [Required, StringLength(200)] string Location);

public record ResolveMaintenanceTicket(
    [Required] decimal? RepairCost,
    [Required] decimal? TenantCharge);

public record MaintenanceTicketDto(
    long Id, long RoomId, string Description, string Location, string Status,
    DateTime CreatedAt, DateTime? UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? RepairCost,
    decimal? TenantCharge);
