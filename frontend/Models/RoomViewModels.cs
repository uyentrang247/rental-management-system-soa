using System;
using System.Collections.Generic;

namespace RentalManagement.Frontend.Models;

public class ApiResponseDto<T>
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public T? Data { get; set; }
    public int StatusCode { get; set; }
}

public class BranchViewModel
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Landmark { get; set; }
    public string? Description { get; set; }
    public long LandlordId { get; set; }
    public bool IsActive { get; set; }
    public int TotalRooms { get; set; }
    public int AvailableRooms { get; set; }
    public int OccupiedRooms { get; set; }
    public int MaintenanceRooms { get; set; }
}

public class RoomItemViewModel
{
    public long Id { get; set; }
    public long BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string BranchAddress { get; set; } = string.Empty;
    public long LandlordId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Floor { get; set; }
    public decimal Area { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DepositAmount { get; set; }
    public int MaxOccupants { get; set; }
    public string RoomType { get; set; } = string.Empty;
    public string? Amenities { get; set; }
    public string Status { get; set; } = string.Empty;
    public long? ActiveContractId { get; set; }
    public bool HasActiveContract { get; set; }
    public int WaitingCount { get; set; }
    public string? Description { get; set; }
    public DateTime? ReservedUntil { get; set; }
    public bool IsReserved { get; set; }
    public string? ReservedByName { get; set; }
    public string? ReservedByPhone { get; set; }
}

public class RoomGridSummaryViewModel
{
    public int TotalRooms { get; set; }
    public int AvailableCount { get; set; }
    public int OccupiedCount { get; set; }
    public int MaintenanceCount { get; set; }
    public int InactiveCount { get; set; }
    public int TotalWaitingCount { get; set; }
    public List<RoomItemViewModel> Rooms { get; set; } = new();
}

public class WaitlistItemViewModel
{
    public long Id { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public long BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string RoomStatus { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public DateTime? DesiredMoveInDate { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = string.Empty;
    public int PriorityOrder { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class RoomDashboardViewModel
{
    public List<BranchViewModel> Branches { get; set; } = new();
    public RoomGridSummaryViewModel Grid { get; set; } = new();
    public List<WaitlistItemViewModel> Waitlists { get; set; } = new();
    public long? SelectedBranchId { get; set; }
    public string? SelectedStatus { get; set; }
    public int? SelectedFloor { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public string? Search { get; set; }
    public string? ErrorMessage { get; set; }
}
