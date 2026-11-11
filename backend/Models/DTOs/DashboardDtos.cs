using System.Collections.Generic;

namespace RentalManagement.Backend.Models.DTOs;

public class DashboardSummaryDto
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int LandlordCount { get; set; }
    public int TenantCount { get; set; }
    public List<ServiceStatusDto> ServicesStatus { get; set; } = new();
}

public class ServiceStatusDto
{
    public string ServiceName { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Status { get; set; } = "Online";
}
