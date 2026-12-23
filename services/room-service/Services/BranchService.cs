using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Models.Entities;

namespace RentalManagement.Services.Room.Services;

public interface IBranchService
{
    Task<ApiResponse<List<BranchResponseDto>>> GetBranchesAsync(UserContext user, string? district = null, string? search = null);
    Task<ApiResponse<List<BranchMapDto>>> GetMapBranchesAsync();
    Task<ApiResponse<List<BranchMapDto>>> GetNearbyBranchesAsync(double lat, double lng, double radiusKm = 3);
    Task<ApiResponse<BranchResponseDto>> GetBranchByIdAsync(long id, UserContext user);
    Task<ApiResponse<BranchResponseDto>> CreateBranchAsync(CreateBranchDto dto, UserContext user);
    Task<ApiResponse<BranchResponseDto>> UpdateBranchAsync(long id, UpdateBranchDto dto, UserContext user);
    Task<ApiResponse<bool>> DeleteBranchAsync(long id, UserContext user);
}

public class BranchService : IBranchService
{
    private readonly RoomDbContext _db;

    public BranchService(RoomDbContext db)
    {
        _db = db;
    }

    public async Task<ApiResponse<List<BranchResponseDto>>> GetBranchesAsync(UserContext user, string? district = null, string? search = null)
    {
        var query = _db.Branches
            .Include(b => b.Rooms)
            .AsNoTracking()
            .AsQueryable();

        if (user.IsLandlord)
        {
            query = query.Where(b => b.LandlordId == user.UserId);
        }
        else if (user.IsTenant)
        {
            query = query.Where(b => b.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(district))
        {
            var d = district.Trim().ToLower();
            query = query.Where(b => b.District.ToLower().Contains(d));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(b =>
                b.Name.ToLower().Contains(s) ||
                b.Address.ToLower().Contains(s) ||
                (b.Landmark != null && b.Landmark.ToLower().Contains(s)));
        }

        var branches = await query
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();

        var result = branches.Select(MapToDto).ToList();
        return ApiResponse<List<BranchResponseDto>>.Ok(result, $"Tìm thấy {result.Count} chi nhánh.");
    }

    public async Task<ApiResponse<List<BranchMapDto>>> GetMapBranchesAsync()
    {
        await new WaitlistService(_db).ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();
        var now = DateTime.UtcNow;
        var branches = await _db.Branches
            .Include(b => b.Rooms)
                .ThenInclude(r => r.Waitlists)
            .AsNoTracking()
            .Where(b => b.IsActive && b.Latitude.HasValue && b.Longitude.HasValue)
            .OrderBy(b => b.Id)
            .ToListAsync();

        var result = branches.Select(b => MapToMapDto(b, now, null)).ToList();
        return ApiResponse<List<BranchMapDto>>.Ok(result, $"Tìm thấy {result.Count} chi nhánh trên bản đồ.");
    }

    public async Task<ApiResponse<List<BranchMapDto>>> GetNearbyBranchesAsync(double lat, double lng, double radiusKm = 3)
    {
        if (lat < -90 || lat > 90 || lng < -180 || lng > 180)
        {
            return ApiResponse<List<BranchMapDto>>.Fail("Tọa độ lat/lng không hợp lệ.", 400);
        }

        if (radiusKm <= 0 || radiusKm > 100)
        {
            return ApiResponse<List<BranchMapDto>>.Fail("Bán kính tìm kiếm phải lớn hơn 0 và tối đa 100 km.", 400);
        }

        await new WaitlistService(_db).ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();
        var now = DateTime.UtcNow;
        var branches = await _db.Branches
            .Include(b => b.Rooms)
                .ThenInclude(r => r.Waitlists)
            .AsNoTracking()
            .Where(b => b.IsActive && b.Latitude.HasValue && b.Longitude.HasValue)
            .ToListAsync();

        var nearby = branches
            .Select(b =>
            {
                var distance = CalculateHaversineKm(lat, lng, b.Latitude!.Value, b.Longitude!.Value);
                return MapToMapDto(b, now, Math.Round(distance, 2));
            })
            .Where(b => b.DistanceKm <= radiusKm)
            .OrderBy(b => b.DistanceKm)
            .ToList();

        return ApiResponse<List<BranchMapDto>>.Ok(
            nearby,
            $"Tìm thấy {nearby.Count} chi nhánh trong bán kính {radiusKm} km.");
    }

    public async Task<ApiResponse<BranchResponseDto>> GetBranchByIdAsync(long id, UserContext user)
    {
        var branch = await _db.Branches
            .Include(b => b.Rooms)
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id);

        if (branch == null)
        {
            return ApiResponse<BranchResponseDto>.Fail("Không tìm thấy chi nhánh yêu cầu.", 404);
        }

        if (user.IsLandlord && branch.LandlordId != user.UserId)
        {
            return ApiResponse<BranchResponseDto>.Fail("Bạn không có quyền truy cập chi nhánh của chủ trọ khác.", 403);
        }

        return ApiResponse<BranchResponseDto>.Ok(MapToDto(branch));
    }

    public async Task<ApiResponse<BranchResponseDto>> CreateBranchAsync(CreateBranchDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<BranchResponseDto>.Fail("Khách thuê không có quyền tạo chi nhánh mới.", 403);
        }

        if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Address))
        {
            return ApiResponse<BranchResponseDto>.Fail("Tên cơ sở và địa chỉ không được để trống.", 400);
        }

        var landlordId = user.IsAdmin && dto.LandlordId.HasValue && dto.LandlordId.Value > 0
            ? dto.LandlordId.Value
            : user.UserId;

        var branch = new Branch
        {
            Name = dto.Name.Trim(),
            Address = dto.Address.Trim(),
            District = dto.District?.Trim() ?? string.Empty,
            City = string.IsNullOrWhiteSpace(dto.City) ? "Gia Lai" : dto.City.Trim(),
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            Landmark = dto.Landmark?.Trim(),
            Description = dto.Description?.Trim(),
            LandlordId = landlordId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.Branches.Add(branch);
        await _db.SaveChangesAsync();

        var response = ApiResponse<BranchResponseDto>.Ok(MapToDto(branch), "Tạo chi nhánh thành công.");
        response.StatusCode = 201;
        return response;
    }

    public async Task<ApiResponse<BranchResponseDto>> UpdateBranchAsync(long id, UpdateBranchDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<BranchResponseDto>.Fail("Khách thuê không có quyền chỉnh sửa chi nhánh.", 403);
        }

        var branch = await _db.Branches
            .Include(b => b.Rooms)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (branch == null)
        {
            return ApiResponse<BranchResponseDto>.Fail("Không tìm thấy chi nhánh cần cập nhật.", 404);
        }

        if (user.IsLandlord && branch.LandlordId != user.UserId)
        {
            return ApiResponse<BranchResponseDto>.Fail("Bạn chỉ được chỉnh sửa chi nhánh do mình sở hữu.", 403);
        }

        if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Address))
        {
            return ApiResponse<BranchResponseDto>.Fail("Tên cơ sở và địa chỉ không được để trống.", 400);
        }

        branch.Name = dto.Name.Trim();
        branch.Address = dto.Address.Trim();
        branch.District = dto.District?.Trim() ?? string.Empty;
        branch.City = string.IsNullOrWhiteSpace(dto.City) ? branch.City : dto.City.Trim();
        branch.Latitude = dto.Latitude;
        branch.Longitude = dto.Longitude;
        branch.Landmark = dto.Landmark?.Trim();
        branch.Description = dto.Description?.Trim();
        branch.IsActive = dto.IsActive;
        branch.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ApiResponse<BranchResponseDto>.Ok(MapToDto(branch), "Cập nhật chi nhánh thành công.");
    }

    public async Task<ApiResponse<bool>> DeleteBranchAsync(long id, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<bool>.Fail("Khách thuê không có quyền xóa chi nhánh.", 403);
        }

        var branch = await _db.Branches
            .Include(b => b.Rooms)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (branch == null)
        {
            return ApiResponse<bool>.Fail("Không tìm thấy chi nhánh cần xóa.", 404);
        }

        if (user.IsLandlord && branch.LandlordId != user.UserId)
        {
            return ApiResponse<bool>.Fail("Bạn chỉ được xóa chi nhánh do mình sở hữu.", 403);
        }

        var hasOccupiedRoom = branch.Rooms.Any(r =>
            r.Status == RoomStatuses.Occupied || r.ActiveContractId.HasValue);

        if (hasOccupiedRoom)
        {
            return ApiResponse<bool>.Fail(
                "Không thể xóa chi nhánh vì vẫn còn phòng đang có khách thuê hoặc hợp đồng hiệu lực.",
                409);
        }

        branch.IsDeleted = true;
        branch.IsActive = false;
        branch.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return ApiResponse<bool>.Ok(true, "Đã xóa chi nhánh thành công.");
    }

    private static BranchResponseDto MapToDto(Branch branch)
    {
        var activeRooms = branch.Rooms?.Where(r => !r.IsDeleted).ToList() ?? new List<RoomEntity>();
        return new BranchResponseDto
        {
            Id = branch.Id,
            Name = branch.Name,
            Address = branch.Address,
            District = branch.District,
            City = branch.City,
            Latitude = branch.Latitude,
            Longitude = branch.Longitude,
            Landmark = branch.Landmark,
            Description = branch.Description,
            LandlordId = branch.LandlordId,
            IsActive = branch.IsActive,
            TotalRooms = activeRooms.Count,
            AvailableRooms = activeRooms.Count(r => r.Status == RoomStatuses.Available),
            OccupiedRooms = activeRooms.Count(r => r.Status == RoomStatuses.Occupied),
            MaintenanceRooms = activeRooms.Count(r => r.Status == RoomStatuses.Maintenance),
            CreatedAt = branch.CreatedAt,
            UpdatedAt = branch.UpdatedAt
        };
    }

    private static BranchMapDto MapToMapDto(Branch branch, DateTime now, double? distanceKm)
    {
        var activeRooms = branch.Rooms?.Where(r => !r.IsDeleted).ToList() ?? new List<RoomEntity>();
        var availableRooms = activeRooms
            .Where(r => r.Status == RoomStatuses.Available && r.ActiveContractId == null)
            .OrderBy(r => r.ReservedUntil.HasValue && r.ReservedUntil.Value > now ? 1 : 0)
            .ThenBy(r => r.Floor)
            .ThenBy(r => r.RoomCode)
            .Select(r =>
            {
                var isReserved = r.ReservedUntil.HasValue && r.ReservedUntil.Value > now;
                return new PublicAvailableRoomDto
                {
                    Id = r.Id,
                    RoomCode = r.RoomCode,
                    Name = r.Name,
                    Floor = r.Floor,
                    Area = r.Area,
                    BasePrice = r.BasePrice,
                    DepositAmount = r.DepositAmount,
                    MaxOccupants = r.MaxOccupants,
                    RoomType = r.RoomType,
                    Amenities = r.Amenities,
                    Status = r.Status,
                    IsReserved = isReserved,
                    ReservedUntil = isReserved ? r.ReservedUntil : null,
                    WaitingCount = r.Waitlists?.Count(w => !w.IsDeleted && w.Status == WaitlistStatuses.Waiting) ?? 0,
                    Description = r.Description
                };
            })
            .ToList();

        var unreservedCount = availableRooms.Count(r => !r.IsReserved);

        return new BranchMapDto
        {
            Id = branch.Id,
            Name = branch.Name,
            Address = branch.Address,
            District = branch.District,
            City = branch.City,
            Latitude = branch.Latitude,
            Longitude = branch.Longitude,
            Landmark = branch.Landmark,
            Description = branch.Description,
            TotalRooms = activeRooms.Count,
            AvailableRoomsCount = unreservedCount,
            MinPrice = availableRooms.Count > 0 ? availableRooms.Min(r => r.BasePrice) : null,
            MaxPrice = availableRooms.Count > 0 ? availableRooms.Max(r => r.BasePrice) : null,
            DistanceKm = distanceKm,
            AvailableRooms = availableRooms
        };
    }

    public static double CalculateHaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371.0;
        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(DegreesToRadians(lat1)) * Math.Cos(DegreesToRadians(lat2))
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
        return EarthRadiusKm * c;
    }

    private static double DegreesToRadians(double deg) => deg * (Math.PI / 180.0);
}
