namespace RentalManagement.Frontend.Models;

public record MaintenanceTicketView(
    long Id, long RoomId, string Description, string Location, string Status,
    DateTime CreatedAt, DateTime? UpdatedAt, decimal? RepairCost, decimal? TenantCharge)
{
    public string StatusText => Status switch
    {
        "OPEN" => "Chờ tiếp nhận",
        "IN_PROGRESS" => "Đang xử lý",
        "RESOLVED" => "Đã sửa xong",
        "CANCELLED" => "Đã hủy",
        _ => Status
    };
}

public class MaintenancePage
{
    public bool IsTenant { get; init; }
    public List<MaintenanceTicketView> Tickets { get; set; } = [];
    public List<CommerceContract> Contracts { get; set; } = [];
}
