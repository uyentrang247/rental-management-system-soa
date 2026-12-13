using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Models.Entities;

namespace RentalManagement.Services.Room.Services;

public interface IRoomService
{
    Task<ApiResponse<RoomGridSummaryDto>> GetRoomsAsync(RoomFilterDto filter, UserContext user);
    Task<ApiResponse<RoomResponseDto>> GetRoomByIdAsync(long id, UserContext user);
    Task<ApiResponse<RoomResponseDto>> CreateRoomAsync(CreateRoomDto dto, UserContext user);
    Task<ApiResponse<RoomResponseDto>> UpdateRoomAsync(long id, UpdateRoomDto dto, UserContext user);
    Task<ApiResponse<RoomResponseDto>> UpdateRoomStatusAsync(long id, UpdateRoomStatusDto dto, UserContext user);
    Task<ApiResponse<bool>> DeleteRoomAsync(long id, UserContext user);
    Task<ApiResponse<WaitlistResponseDto>> RegisterWaitlistAsync(long roomId, CreateWaitlistDto dto);
    Task<ApiResponse<List<WaitlistResponseDto>>> GetWaitlistsAsync(UserContext user, long? branchId = null, long? roomId = null, string? status = null);
    Task<ApiResponse<WaitlistResponseDto>> UpdateWaitlistStatusAsync(long waitlistId, UpdateWaitlistStatusDto dto, UserContext user);
}

public class RoomService : IRoomService
{
    private static readonly Regex PhoneRegex = new(@"^(0|\+84)[0-9]{9}$", RegexOptions.Compiled);
    private readonly RoomDbContext _db;

    public RoomService(RoomDbContext db)
    {
        _db = db;
    }

    public async Task<ApiResponse<RoomGridSummaryDto>> GetRoomsAsync(RoomFilterDto filter, UserContext user)
    {
        var query = _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .AsNoTracking()
            .AsQueryable();

        if (user.IsLandlord)
        {
            query = query.Where(r => r.Branch.LandlordId == user.UserId);
        }
        else if (user.IsTenant)
        {
            query = query.Where(r => r.Branch.IsActive);
        }

        if (filter.BranchId.HasValue && filter.BranchId.Value > 0)
        {
            query = query.Where(r => r.BranchId == filter.BranchId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            if (!RoomStatuses.IsValid(filter.Status))
            {
                return ApiResponse<RoomGridSummaryDto>.Fail(
                    $"Trạng thái lọc '{filter.Status}' không hợp lệ. Hỗ trợ: AVAILABLE, OCCUPIED, MAINTENANCE, INACTIVE.",
                    400);
            }

            var normalizedStatus = RoomStatuses.Normalize(filter.Status);
            query = query.Where(r => r.Status == normalizedStatus);
        }

        if (filter.Floor.HasValue)
        {
            query = query.Where(r => r.Floor == filter.Floor.Value);
        }

        if (filter.MinPrice.HasValue)
        {
            query = query.Where(r => r.BasePrice >= filter.MinPrice.Value);
        }

        if (filter.MaxPrice.HasValue)
        {
            query = query.Where(r => r.BasePrice <= filter.MaxPrice.Value);
        }

        if (filter.MinOccupants.HasValue)
        {
            query = query.Where(r => r.MaxOccupants >= filter.MinOccupants.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var keyword = filter.Search.Trim().ToLower();
            query = query.Where(r =>
                r.RoomCode.ToLower().Contains(keyword) ||
                r.Name.ToLower().Contains(keyword) ||
                r.RoomType.ToLower().Contains(keyword) ||
                r.Branch.Name.ToLower().Contains(keyword) ||
                r.Branch.Address.ToLower().Contains(keyword) ||
                r.Branch.District.ToLower().Contains(keyword) ||
                (r.Branch.Landmark != null && r.Branch.Landmark.ToLower().Contains(keyword)) ||
                (r.Amenities != null && r.Amenities.ToLower().Contains(keyword)));
        }

        var rooms = await query
            .OrderBy(r => r.BranchId)
            .ThenBy(r => r.Floor)
            .ThenBy(r => r.RoomCode)
            .ToListAsync();

        var roomDtos = rooms.Select(MapRoomToDto).ToList();

        var summary = new RoomGridSummaryDto
        {
            TotalRooms = roomDtos.Count,
            AvailableCount = roomDtos.Count(r => r.Status == RoomStatuses.Available),
            OccupiedCount = roomDtos.Count(r => r.Status == RoomStatuses.Occupied),
            MaintenanceCount = roomDtos.Count(r => r.Status == RoomStatuses.Maintenance),
            InactiveCount = roomDtos.Count(r => r.Status == RoomStatuses.Inactive),
            TotalWaitingCount = roomDtos.Sum(r => r.WaitingCount),
            Rooms = roomDtos
        };

        return ApiResponse<RoomGridSummaryDto>.Ok(summary, $"Lấy danh sách {roomDtos.Count} phòng thành công.");
    }

    public async Task<ApiResponse<RoomResponseDto>> GetRoomByIdAsync(long id, UserContext user)
    {
        var room = await _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id);

        if (room == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Không tìm thấy phòng trọ yêu cầu.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<RoomResponseDto>.Fail("Bạn không có quyền xem phòng thuộc chi nhánh của chủ trọ khác.", 403);
        }

        return ApiResponse<RoomResponseDto>.Ok(MapRoomToDto(room));
    }

    public async Task<ApiResponse<RoomResponseDto>> CreateRoomAsync(CreateRoomDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<RoomResponseDto>.Fail("Khách thuê không có quyền tạo phòng mới.", 403);
        }

        var validationError = ValidateRoomValues(dto.RoomCode, dto.BasePrice, dto.DepositAmount, dto.Area, dto.MaxOccupants, dto.Floor);
        if (validationError != null)
        {
            return ApiResponse<RoomResponseDto>.Fail(validationError, 400);
        }

        var branch = await _db.Branches.FirstOrDefaultAsync(b => b.Id == dto.BranchId);
        if (branch == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Chi nhánh được chọn không tồn tại.", 404);
        }

        if (user.IsLandlord && branch.LandlordId != user.UserId)
        {
            return ApiResponse<RoomResponseDto>.Fail("Bạn chỉ được thêm phòng vào chi nhánh do mình sở hữu.", 403);
        }

        var normalizedCode = dto.RoomCode.Trim().ToUpperInvariant();
        var duplicateExists = await _db.Rooms.AnyAsync(r =>
            r.BranchId == dto.BranchId && r.RoomCode.ToUpper() == normalizedCode);

        if (duplicateExists)
        {
            return ApiResponse<RoomResponseDto>.Fail(
                $"Mã phòng '{normalizedCode}' đã tồn tại trong chi nhánh '{branch.Name}'.",
                409);
        }

        var room = new RoomEntity
        {
            BranchId = dto.BranchId,
            RoomCode = normalizedCode,
            Name = string.IsNullOrWhiteSpace(dto.Name) ? $"Phòng {normalizedCode}" : dto.Name.Trim(),
            Floor = dto.Floor,
            Area = dto.Area,
            BasePrice = dto.BasePrice,
            DepositAmount = dto.DepositAmount,
            MaxOccupants = dto.MaxOccupants,
            RoomType = string.IsNullOrWhiteSpace(dto.RoomType) ? "Tiêu chuẩn" : dto.RoomType.Trim(),
            Amenities = dto.Amenities?.Trim(),
            Description = dto.Description?.Trim(),
            Status = RoomStatuses.Available,
            CreatedAt = DateTime.UtcNow
        };

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync();

        room.Branch = branch;
        var response = ApiResponse<RoomResponseDto>.Ok(MapRoomToDto(room), $"Tạo phòng {room.RoomCode} thành công.");
        response.StatusCode = 201;
        return response;
    }

    public async Task<ApiResponse<RoomResponseDto>> UpdateRoomAsync(long id, UpdateRoomDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<RoomResponseDto>.Fail("Khách thuê không có quyền chỉnh sửa thông tin phòng.", 403);
        }

        var validationError = ValidateRoomValues(dto.RoomCode, dto.BasePrice, dto.DepositAmount, dto.Area, dto.MaxOccupants, dto.Floor);
        if (validationError != null)
        {
            return ApiResponse<RoomResponseDto>.Fail(validationError, 400);
        }

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (room == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Không tìm thấy phòng trọ cần cập nhật.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<RoomResponseDto>.Fail("Bạn chỉ được chỉnh sửa phòng thuộc chi nhánh của mình.", 403);
        }

        var normalizedCode = dto.RoomCode.Trim().ToUpperInvariant();
        var duplicateExists = await _db.Rooms.AnyAsync(r =>
            r.Id != id && r.BranchId == room.BranchId && r.RoomCode.ToUpper() == normalizedCode);

        if (duplicateExists)
        {
            return ApiResponse<RoomResponseDto>.Fail(
                $"Mã phòng '{normalizedCode}' đã tồn tại trong chi nhánh '{room.Branch.Name}'.",
                409);
        }

        room.RoomCode = normalizedCode;
        room.Name = string.IsNullOrWhiteSpace(dto.Name) ? $"Phòng {normalizedCode}" : dto.Name.Trim();
        room.Floor = dto.Floor;
        room.Area = dto.Area;
        room.BasePrice = dto.BasePrice;
        room.DepositAmount = dto.DepositAmount;
        room.MaxOccupants = dto.MaxOccupants;
        room.RoomType = string.IsNullOrWhiteSpace(dto.RoomType) ? room.RoomType : dto.RoomType.Trim();
        room.Amenities = dto.Amenities?.Trim();
        room.Description = dto.Description?.Trim();
        room.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ApiResponse<RoomResponseDto>.Ok(MapRoomToDto(room), $"Cập nhật phòng {room.RoomCode} thành công.");
    }

    public async Task<ApiResponse<RoomResponseDto>> UpdateRoomStatusAsync(long id, UpdateRoomStatusDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<RoomResponseDto>.Fail("Khách thuê không có quyền đổi trạng thái phòng.", 403);
        }

        if (!RoomStatuses.IsValid(dto.Status))
        {
            return ApiResponse<RoomResponseDto>.Fail(
                "Trạng thái phòng không hợp lệ. Chỉ chấp nhận: AVAILABLE, OCCUPIED, MAINTENANCE, INACTIVE.",
                400);
        }

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (room == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Không tìm thấy phòng trọ.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<RoomResponseDto>.Fail("Bạn chỉ được đổi trạng thái phòng thuộc chi nhánh của mình.", 403);
        }

        var targetStatus = RoomStatuses.Normalize(dto.Status);

        var query = _db.Rooms.Where(r => r.Id == id);
        int updated;
        if (targetStatus == RoomStatuses.Occupied)
        {
            if (dto.ActiveContractId is not > 0 || dto.ReleaseActiveContract)
                return ApiResponse<RoomResponseDto>.Fail("Nhận phòng cần mã hợp đồng hợp lệ.", 400);
            // Compare-and-set in SQLite: competing contracts cannot overwrite a lease.
            updated = await query.Where(r =>
                    (r.Status == RoomStatuses.Available && r.ActiveContractId == null) ||
                    (r.Status == RoomStatuses.Occupied && r.ActiveContractId == dto.ActiveContractId))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, targetStatus)
                    .SetProperty(r => r.ActiveContractId, dto.ActiveContractId)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));
        }
        else if (dto.ReleaseActiveContract)
        {
            if (targetStatus != RoomStatuses.Available || dto.ActiveContractId is not > 0)
                return ApiResponse<RoomResponseDto>.Fail("Trả phòng cần mã hợp đồng và trạng thái AVAILABLE.", 400);
            updated = await query.Where(r => r.ActiveContractId == dto.ActiveContractId ||
                    (r.ActiveContractId == null && r.Status == RoomStatuses.Available))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, targetStatus)
                    .SetProperty(r => r.ActiveContractId, (long?)null)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));
        }
        else
        {
            updated = await query.Where(r => r.ActiveContractId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, targetStatus)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));
        }
        if (updated == 0)
            return ApiResponse<RoomResponseDto>.Fail("Phòng đã đổi trạng thái hoặc đang thuộc hợp đồng khác. Vui lòng đối soát hợp đồng trước.", 409);
        await _db.Entry(room).ReloadAsync();

        return ApiResponse<RoomResponseDto>.Ok(
            MapRoomToDto(room),
            $"Đã cập nhật trạng thái phòng {room.RoomCode} sang {targetStatus}.");
    }

    public async Task<ApiResponse<bool>> DeleteRoomAsync(long id, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<bool>.Fail("Khách thuê không có quyền xóa phòng.", 403);
        }

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (room == null)
        {
            return ApiResponse<bool>.Fail("Không tìm thấy phòng trọ cần xóa.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<bool>.Fail("Bạn chỉ được xóa phòng thuộc chi nhánh của mình.", 403);
        }

        // FR-03 & BR-01: Chỉ cho phép xóa phòng khi trạng thái là AVAILABLE và không có hợp đồng hiệu lực
        if (room.ActiveContractId.HasValue || room.Status != RoomStatuses.Available)
        {
            return ApiResponse<bool>.Fail(
                $"Không thể xóa phòng {room.RoomCode} vì phòng đang ở trạng thái {room.Status} hoặc đang có hợp đồng hiệu lực. Chỉ được xóa khi phòng đang Trống (AVAILABLE).",
                409);
        }

        room.IsDeleted = true;
        room.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return ApiResponse<bool>.Ok(true, $"Đã xóa phòng {room.RoomCode} thành công.");
    }

    public async Task<ApiResponse<WaitlistResponseDto>> RegisterWaitlistAsync(long roomId, CreateWaitlistDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.FullName))
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Họ tên khách đăng ký chờ không được để trống.", 400);
        }

        var normalizedPhone = dto.PhoneNumber?.Trim() ?? string.Empty;
        if (!PhoneRegex.IsMatch(normalizedPhone))
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Số điện thoại không hợp lệ (cần 10 chữ số, bắt đầu bằng 0 hoặc +84).", 400);
        }

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .FirstOrDefaultAsync(r => r.Id == roomId);

        if (room == null)
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Không tìm thấy phòng trọ để đăng ký chờ.", 404);
        }

        if (room.Status == RoomStatuses.Inactive)
        {
            return ApiResponse<WaitlistResponseDto>.Fail($"Phòng {room.RoomCode} hiện đang ngừng khai thác, không thể đăng ký chờ.", 400);
        }

        var alreadyWaiting = await _db.RoomWaitlists.AnyAsync(w =>
            w.RoomId == roomId &&
            w.PhoneNumber == normalizedPhone &&
            w.Status == WaitlistStatuses.Waiting);

        if (alreadyWaiting)
        {
            return ApiResponse<WaitlistResponseDto>.Fail(
                $"Số điện thoại {normalizedPhone} đã có trong danh sách chờ của phòng {room.RoomCode}.",
                409);
        }

        var maxPriority = await _db.RoomWaitlists
            .Where(w => w.RoomId == roomId && w.Status == WaitlistStatuses.Waiting)
            .Select(w => (int?)w.PriorityOrder)
            .MaxAsync() ?? 0;

        var waitlist = new RoomWaitlist
        {
            RoomId = roomId,
            FullName = dto.FullName.Trim(),
            PhoneNumber = normalizedPhone,
            Email = dto.Email?.Trim(),
            DesiredMoveInDate = dto.DesiredMoveInDate,
            Note = dto.Note?.Trim(),
            Status = WaitlistStatuses.Waiting,
            PriorityOrder = maxPriority + 1,
            CreatedAt = DateTime.UtcNow
        };

        _db.RoomWaitlists.Add(waitlist);
        await _db.SaveChangesAsync();

        waitlist.Room = room;
        var response = ApiResponse<WaitlistResponseDto>.Ok(
            MapWaitlistToDto(waitlist),
            $"Đăng ký danh sách chờ cho phòng {room.RoomCode} thành công (Thứ tự ưu tiên #{waitlist.PriorityOrder}).");
        response.StatusCode = 201;
        return response;
    }

    public async Task<ApiResponse<List<WaitlistResponseDto>>> GetWaitlistsAsync(
        UserContext user,
        long? branchId = null,
        long? roomId = null,
        string? status = null)
    {
        if (user.IsTenant)
        {
            return ApiResponse<List<WaitlistResponseDto>>.Fail("Khách thuê không có quyền xem toàn bộ danh sách chờ của chủ trọ.", 403);
        }

        var query = _db.RoomWaitlists
            .Include(w => w.Room)
                .ThenInclude(r => r.Branch)
            .AsNoTracking()
            .AsQueryable();

        if (user.IsLandlord)
        {
            query = query.Where(w => w.Room.Branch.LandlordId == user.UserId);
        }

        if (branchId.HasValue && branchId.Value > 0)
        {
            query = query.Where(w => w.Room.BranchId == branchId.Value);
        }

        if (roomId.HasValue && roomId.Value > 0)
        {
            query = query.Where(w => w.RoomId == roomId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!WaitlistStatuses.IsValid(status))
            {
                return ApiResponse<List<WaitlistResponseDto>>.Fail("Trạng thái danh sách chờ không hợp lệ.", 400);
            }

            var normalized = WaitlistStatuses.Normalize(status);
            query = query.Where(w => w.Status == normalized);
        }

        var items = await query
            .OrderBy(w => w.Status == WaitlistStatuses.Waiting ? 0 : 1)
            .ThenBy(w => w.RoomId)
            .ThenBy(w => w.PriorityOrder)
            .ThenByDescending(w => w.CreatedAt)
            .ToListAsync();

        var result = items.Select(MapWaitlistToDto).ToList();
        return ApiResponse<List<WaitlistResponseDto>>.Ok(result, $"Tìm thấy {result.Count} lượt đăng ký chờ thuê.");
    }

    public async Task<ApiResponse<WaitlistResponseDto>> UpdateWaitlistStatusAsync(long waitlistId, UpdateWaitlistStatusDto dto, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Khách thuê không có quyền cập nhật trạng thái danh sách chờ.", 403);
        }

        if (!WaitlistStatuses.IsValid(dto.Status))
        {
            return ApiResponse<WaitlistResponseDto>.Fail(
                "Trạng thái không hợp lệ. Chỉ chấp nhận: WAITING, CONTACTED, CONVERTED, CANCELLED.",
                400);
        }

        var item = await _db.RoomWaitlists
            .Include(w => w.Room)
                .ThenInclude(r => r.Branch)
            .FirstOrDefaultAsync(w => w.Id == waitlistId);

        if (item == null)
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Không tìm thấy bản ghi danh sách chờ.", 404);
        }

        if (user.IsLandlord && item.Room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<WaitlistResponseDto>.Fail("Bạn không có quyền cập nhật danh sách chờ của chi nhánh khác.", 403);
        }

        item.Status = WaitlistStatuses.Normalize(dto.Status);
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return ApiResponse<WaitlistResponseDto>.Ok(
            MapWaitlistToDto(item),
            $"Đã cập nhật trạng thái khách chờ '{item.FullName}' sang {item.Status}.");
    }

    private static string? ValidateRoomValues(
        string? roomCode,
        decimal basePrice,
        decimal depositAmount,
        decimal area,
        int maxOccupants,
        int floor)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
        {
            return "Mã phòng không được để trống.";
        }
        if (basePrice <= 0)
        {
            return "Giá thuê phòng phải lớn hơn 0 VNĐ.";
        }
        if (depositAmount < 0)
        {
            return "Tiền cọc phải lớn hơn hoặc bằng 0 VNĐ.";
        }
        if (area <= 0)
        {
            return "Diện tích phòng phải lớn hơn 0 m².";
        }
        if (maxOccupants < 1)
        {
            return "Sức chứa tối đa phải ít nhất 1 người.";
        }
        if (floor < 0)
        {
            return "Số tầng không được âm.";
        }
        return null;
    }

    private static RoomResponseDto MapRoomToDto(RoomEntity room) => new()
    {
        Id = room.Id,
        BranchId = room.BranchId,
        BranchName = room.Branch?.Name ?? string.Empty,
        BranchAddress = room.Branch?.Address ?? string.Empty,
        LandlordId = room.Branch?.LandlordId ?? 0,
        RoomCode = room.RoomCode,
        Name = room.Name,
        Floor = room.Floor,
        Area = room.Area,
        BasePrice = room.BasePrice,
        DepositAmount = room.DepositAmount,
        MaxOccupants = room.MaxOccupants,
        RoomType = room.RoomType,
        Amenities = room.Amenities,
        Status = room.Status,
        ActiveContractId = room.ActiveContractId,
        WaitingCount = room.Waitlists?.Count(w => !w.IsDeleted && w.Status == WaitlistStatuses.Waiting) ?? 0,
        Description = room.Description,
        CreatedAt = room.CreatedAt,
        UpdatedAt = room.UpdatedAt
    };

    private static WaitlistResponseDto MapWaitlistToDto(RoomWaitlist w) => new()
    {
        Id = w.Id,
        RoomId = w.RoomId,
        RoomCode = w.Room?.RoomCode ?? string.Empty,
        BranchId = w.Room?.BranchId ?? 0,
        BranchName = w.Room?.Branch?.Name ?? string.Empty,
        RoomStatus = w.Room?.Status ?? string.Empty,
        FullName = w.FullName,
        PhoneNumber = w.PhoneNumber,
        Email = w.Email,
        DesiredMoveInDate = w.DesiredMoveInDate,
        Note = w.Note,
        Status = w.Status,
        PriorityOrder = w.PriorityOrder,
        CreatedAt = w.CreatedAt
    };
}
