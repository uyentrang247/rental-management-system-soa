using System.Collections.Generic;

namespace RentalManagement.Services.Room.Common;

public static class RoomStatuses
{
    public const string Available = "AVAILABLE";
    public const string Occupied = "OCCUPIED";
    public const string Maintenance = "MAINTENANCE";
    public const string Inactive = "INACTIVE";

    public static readonly HashSet<string> All = new(System.StringComparer.OrdinalIgnoreCase)
    {
        Available,
        Occupied,
        Maintenance,
        Inactive
    };

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim());

    public static string Normalize(string status) => status.Trim().ToUpperInvariant();
}

public static class WaitlistStatuses
{
    public const string Waiting = "WAITING";
    public const string Contacted = "CONTACTED";
    public const string Converted = "CONVERTED";
    public const string Cancelled = "CANCELLED";

    public static readonly HashSet<string> All = new(System.StringComparer.OrdinalIgnoreCase)
    {
        Waiting,
        Contacted,
        Converted,
        Cancelled
    };

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim());

    public static string Normalize(string status) => status.Trim().ToUpperInvariant();
}

public static class UserRoles
{
    public const string Admin = "ADMIN";
    public const string Landlord = "LANDLORD";
    public const string Tenant = "TENANT";
}
