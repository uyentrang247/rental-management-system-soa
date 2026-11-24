namespace RentalManagement.Services.Auth.Models.DTOs;

public class DashboardSummaryDto
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int LandlordCount { get; set; }
    public int TenantCount { get; set; }

    public int TotalBranches { get; set; }
    public int TotalRooms { get; set; }
    public int AvailableRooms { get; set; }
    public int OccupiedRooms { get; set; }
    public int MaintenanceRooms { get; set; }
    public int ActiveContracts { get; set; }
    public int UnpaidInvoices { get; set; }
    public int OpenTickets { get; set; }
    public int WaitlistCount { get; set; }
}

