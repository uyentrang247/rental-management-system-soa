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
}
