namespace RentalManagement.Services.Auth.Models.DTOs;

public class DashboardSummaryDto
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int LandlordCount { get; set; }
    public int TenantCount { get; set; }

}

