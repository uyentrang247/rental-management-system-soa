using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Room.Models.DTOs;

#region Branch DTOs

public class CreateBranchDto
{
    [Required(ErrorMessage = "Tên cơ sở / chi nhánh không được để trống.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Tên cơ sở phải từ 2 đến 150 ký tự.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Địa chỉ chi nhánh không được để trống.")]
    [StringLength(300, MinimumLength = 5, ErrorMessage = "Địa chỉ phải từ 5 đến 300 ký tự.")]
    public string Address { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Quận/Huyện tối đa 100 ký tự.")]
    public string District { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Tỉnh/Thành phố tối đa 100 ký tự.")]
    public string City { get; set; } = "Gia Lai";

    [Range(-90, 90, ErrorMessage = "Vĩ độ (Latitude) phải nằm trong khoảng -90 đến 90.")]
    public double? Latitude { get; set; }

    [Range(-180, 180, ErrorMessage = "Kinh độ (Longitude) phải nằm trong khoảng -180 đến 180.")]
    public double? Longitude { get; set; }

    [StringLength(250, ErrorMessage = "Địa danh xung quanh tối đa 250 ký tự.")]
    public string? Landmark { get; set; }

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }

    /// <summary>
    /// Cho phép ADMIN chỉ định chủ trọ sở hữu; với LANDLORD sẽ tự lấy theo tài khoản đăng nhập.
    /// </summary>
    public long? LandlordId { get; set; }
}

public class UpdateBranchDto
{
    [Required(ErrorMessage = "Tên cơ sở / chi nhánh không được để trống.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Tên cơ sở phải từ 2 đến 150 ký tự.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Địa chỉ chi nhánh không được để trống.")]
    [StringLength(300, MinimumLength = 5, ErrorMessage = "Địa chỉ phải từ 5 đến 300 ký tự.")]
    public string Address { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Quận/Huyện tối đa 100 ký tự.")]
    public string District { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Tỉnh/Thành phố tối đa 100 ký tự.")]
    public string City { get; set; } = "Gia Lai";

    [Range(-90, 90, ErrorMessage = "Vĩ độ (Latitude) phải nằm trong khoảng -90 đến 90.")]
    public double? Latitude { get; set; }

    [Range(-180, 180, ErrorMessage = "Kinh độ (Longitude) phải nằm trong khoảng -180 đến 180.")]
    public double? Longitude { get; set; }

    [StringLength(250, ErrorMessage = "Địa danh xung quanh tối đa 250 ký tự.")]
    public string? Landmark { get; set; }

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
}

public class BranchResponseDto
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
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class PublicAvailableRoomDto
{
    public long Id { get; set; }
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
    public bool IsReserved { get; set; }
    public DateTime? ReservedUntil { get; set; }
    public int WaitingCount { get; set; }
    public string? Description { get; set; }
}

public class BranchMapDto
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
    public int TotalRooms { get; set; }
    public int AvailableRoomsCount { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public double? DistanceKm { get; set; }
    public List<PublicAvailableRoomDto> AvailableRooms { get; set; } = new();
}

#endregion

#region Room DTOs

public class CreateRoomDto
{
    [Range(1, long.MaxValue, ErrorMessage = "Vui lòng chọn chi nhánh hợp lệ.")]
    public long BranchId { get; set; }

    [Required(ErrorMessage = "Mã phòng không được để trống.")]
    [StringLength(30, MinimumLength = 1, ErrorMessage = "Mã phòng phải từ 1 đến 30 ký tự.")]
    public string RoomCode { get; set; } = string.Empty;

    [StringLength(120, ErrorMessage = "Tên phòng tối đa 120 ký tự.")]
    public string? Name { get; set; }

    [Range(0, 100, ErrorMessage = "Số tầng phải từ 0 đến 100.")]
    public int Floor { get; set; } = 1;

    [Range(0.01, 10000, ErrorMessage = "Diện tích phòng phải lớn hơn 0 m².")]
    public decimal Area { get; set; }

    [Range(1, 1000000000, ErrorMessage = "Giá thuê phòng phải lớn hơn 0 VNĐ.")]
    public decimal BasePrice { get; set; }

    [Range(0, 1000000000, ErrorMessage = "Tiền cọc phải lớn hơn hoặc bằng 0 VNĐ.")]
    public decimal DepositAmount { get; set; }

    [Range(1, 50, ErrorMessage = "Sức chứa tối đa phải ít nhất 1 người.")]
    public int MaxOccupants { get; set; } = 2;

    [StringLength(80, ErrorMessage = "Loại phòng tối đa 80 ký tự.")]
    public string RoomType { get; set; } = "Tiêu chuẩn";

    [StringLength(300, ErrorMessage = "Danh sách tiện nghi tối đa 300 ký tự.")]
    public string? Amenities { get; set; }

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }
}

public class UpdateRoomDto
{
    [Required(ErrorMessage = "Mã phòng không được để trống.")]
    [StringLength(30, MinimumLength = 1, ErrorMessage = "Mã phòng phải từ 1 đến 30 ký tự.")]
    public string RoomCode { get; set; } = string.Empty;

    [StringLength(120, ErrorMessage = "Tên phòng tối đa 120 ký tự.")]
    public string? Name { get; set; }

    [Range(0, 100, ErrorMessage = "Số tầng phải từ 0 đến 100.")]
    public int Floor { get; set; } = 1;

    [Range(0.01, 10000, ErrorMessage = "Diện tích phòng phải lớn hơn 0 m².")]
    public decimal Area { get; set; }

    [Range(1, 1000000000, ErrorMessage = "Giá thuê phòng phải lớn hơn 0 VNĐ.")]
    public decimal BasePrice { get; set; }

    [Range(0, 1000000000, ErrorMessage = "Tiền cọc phải lớn hơn hoặc bằng 0 VNĐ.")]
    public decimal DepositAmount { get; set; }

    [Range(1, 50, ErrorMessage = "Sức chứa tối đa phải ít nhất 1 người.")]
    public int MaxOccupants { get; set; } = 2;

    [StringLength(80, ErrorMessage = "Loại phòng tối đa 80 ký tự.")]
    public string RoomType { get; set; } = "Tiêu chuẩn";

    [StringLength(300, ErrorMessage = "Danh sách tiện nghi tối đa 300 ký tự.")]
    public string? Amenities { get; set; }

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }
}

public class UpdateRoomStatusDto
{
    [Required(ErrorMessage = "Trạng thái phòng không được để trống.")]
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Mã hợp đồng khi Contract Service kích hoạt hợp đồng sang OCCUPIED.
    /// </summary>
    public long? ActiveContractId { get; set; }

    /// <summary>
    /// Đặt true khi Contract Service đã thanh lý xong hợp đồng và giải phóng phòng về AVAILABLE.
    /// </summary>
    public bool ReleaseActiveContract { get; set; } = false;
}

public class RoomFilterDto
{
    public long? BranchId { get; set; }
    public string? Status { get; set; }
    public int? Floor { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinOccupants { get; set; }
    public string? Search { get; set; }
}

public class RoomResponseDto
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
    public bool HasActiveContract => ActiveContractId.HasValue;
    public int WaitingCount { get; set; }
    public string? Description { get; set; }
    public DateTime? ReservedUntil { get; set; }
    public bool IsReserved => string.Equals(Status, "AVAILABLE", StringComparison.OrdinalIgnoreCase)
        && ReservedUntil.HasValue
        && ReservedUntil.Value > DateTime.UtcNow;
    public string? ReservedByName { get; set; }
    public string? ReservedByPhone { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class ReserveRoomDto
{
    [Required(ErrorMessage = "Họ tên người giữ chỗ không được để trống.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Họ tên phải từ 2 đến 120 ký tự.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Số điện thoại không được để trống.")]
    [RegularExpression(@"^(0|\+84)[0-9]{9}$", ErrorMessage = "Số điện thoại không hợp lệ (cần 10 chữ số, bắt đầu bằng 0 hoặc +84).")]
    public string PhoneNumber { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Định dạng email không hợp lệ.")]
    [StringLength(150)]
    public string? Email { get; set; }

    [StringLength(500, ErrorMessage = "Ghi chú tối đa 500 ký tự.")]
    public string? Note { get; set; }
}

public class RoomGridSummaryDto
{
    public int TotalRooms { get; set; }
    public int AvailableCount { get; set; }
    public int OccupiedCount { get; set; }
    public int MaintenanceCount { get; set; }
    public int InactiveCount { get; set; }
    public int TotalWaitingCount { get; set; }
    public List<RoomResponseDto> Rooms { get; set; } = new();
}

#endregion

#region Waitlist DTOs

public class CreateWaitlistDto
{
    [Required(ErrorMessage = "Họ tên khách đăng ký chờ không được để trống.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Họ tên phải từ 2 đến 120 ký tự.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Số điện thoại không được để trống.")]
    [RegularExpression(@"^(0|\+84)[0-9]{9}$", ErrorMessage = "Số điện thoại không hợp lệ (cần 10 chữ số, bắt đầu bằng 0 hoặc +84).")]
    public string PhoneNumber { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Định dạng email không hợp lệ.")]
    [StringLength(150)]
    public string? Email { get; set; }

    public DateTime? DesiredMoveInDate { get; set; }

    [StringLength(500, ErrorMessage = "Ghi chú tối đa 500 ký tự.")]
    public string? Note { get; set; }
}

public class UpdateWaitlistStatusDto
{
    [Required(ErrorMessage = "Trạng thái danh sách chờ không được để trống.")]
    public string Status { get; set; } = string.Empty;
}

public class WaitlistResponseDto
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

#endregion
