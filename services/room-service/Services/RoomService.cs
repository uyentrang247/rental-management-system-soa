using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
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
    Task<ApiResponse<RoomResponseDto>> ReserveRoomAsync(long roomId, ReserveRoomDto dto, UserContext user);
    Task<ApiResponse<RoomResponseDto>> ReleaseReservationAsync(long roomId, UserContext user);
    Task<int> ReleaseExpiredReservationsAsync();
    Task<ApiResponse<WaitlistResponseDto>> RegisterWaitlistAsync(long roomId, CreateWaitlistDto dto);
    Task<ApiResponse<List<WaitlistResponseDto>>> GetWaitlistsAsync(UserContext user, long? branchId = null, long? roomId = null, string? status = null);
    Task<ApiResponse<WaitlistResponseDto>> UpdateWaitlistStatusAsync(long waitlistId, UpdateWaitlistStatusDto dto, UserContext user);
}

public class RoomService : IRoomService
{
    private static readonly Regex PhoneRegex = new(@"^(0|\+84)[0-9]{9}$", RegexOptions.Compiled);
    private readonly RoomDbContext _db;
    private readonly WaitlistService _waitlistService;

    public RoomService(RoomDbContext db)
    {
        _db = db;
        _waitlistService = new WaitlistService(db);
    }

    public async Task<ApiResponse<RoomGridSummaryDto>> GetRoomsAsync(RoomFilterDto filter, UserContext user)
    {
        await _waitlistService.ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();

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

        var roomDtos = rooms.Select(r => MapRoomToDto(r, user)).ToList();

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
        await _waitlistService.ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();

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

        return ApiResponse<RoomResponseDto>.Ok(MapRoomToDto(room, user));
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
                    .SetProperty(r => r.ReservedUntil, (DateTime?)null)
                    .SetProperty(r => r.ReservedByUserId, (long?)null)
                    .SetProperty(r => r.ReservedByName, (string?)null)
                    .SetProperty(r => r.ReservedByPhone, (string?)null)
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

    private static string CanonicalizePhone(string phone)
    {
        var trimmed = phone.Trim();
        return trimmed.StartsWith("+84", StringComparison.Ordinal) ? "0" + trimmed[3..] : trimmed;
    }

    public async Task<ApiResponse<RoomResponseDto>> ReserveRoomAsync(long roomId, ReserveRoomDto dto, UserContext user)
    {
        if (user.IsAuthenticated && !user.IsAdmin && !user.IsLandlord && !user.IsTenant)
            return ApiResponse<RoomResponseDto>.Fail("Không có quyền giữ chỗ.", 403);
        if (string.IsNullOrWhiteSpace(dto.FullName))
        {
            return ApiResponse<RoomResponseDto>.Fail("Họ tên người giữ chỗ không được để trống.", 400);
        }

        var rawPhone = dto.PhoneNumber?.Trim() ?? string.Empty;
        if (!PhoneRegex.IsMatch(rawPhone))
        {
            return ApiResponse<RoomResponseDto>.Fail("Số điện thoại không hợp lệ (cần 10 chữ số, bắt đầu bằng 0 hoặc +84).", 400);
        }
        var normalizedPhone = CanonicalizePhone(rawPhone);

        await _waitlistService.ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .FirstOrDefaultAsync(r => r.Id == roomId);

        if (room == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Không tìm thấy phòng trọ để giữ chỗ.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
            return ApiResponse<RoomResponseDto>.Fail("Bạn chỉ được giữ chỗ phòng thuộc chi nhánh của mình.", 403);

        var now = DateTime.UtcNow;
        long? reservedByUserId = user.IsAuthenticated && user.UserId > 0 ? user.UserId : null;
        if (reservedByUserId.HasValue && await _db.Rooms.AnyAsync(r => r.ReservedByUserId == reservedByUserId.Value && r.ReservedUntil > now))
            return ApiResponse<RoomResponseDto>.Fail("Tài khoản đã có một phòng đang giữ chỗ. Vui lòng hoàn tất hoặc chờ hết hạn.", 409);
        if (await _db.Rooms.AnyAsync(r => r.ReservedByPhone == normalizedPhone && r.ReservedUntil > now))
            return ApiResponse<RoomResponseDto>.Fail("Số điện thoại này hiện đã giữ chỗ một phòng khác. Mỗi SĐT chỉ được giữ tối đa 1 phòng cùng lúc.", 409);

        if (!room.Branch.IsActive)
        {
            return ApiResponse<RoomResponseDto>.Fail("Chi nhánh hiện đang ngừng hoạt động.", 400);
        }

        var reservedUntil = now.AddHours(24);
        var trimmedName = dto.FullName.Trim();

        // Khóa đồng thời ở tầng CSDL (Compare-and-set): 2 request cùng lúc chỉ 1 người giữ chỗ thành công
        int updated;
        try
        {
            updated = await _db.Rooms
                .Where(r => r.Id == roomId
                    && r.Status == RoomStatuses.Available
                    && r.ActiveContractId == null
                    && (r.ReservedUntil == null || r.ReservedUntil <= now))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.ReservedUntil, reservedUntil)
                    .SetProperty(r => r.ReservedByUserId, reservedByUserId)
                    .SetProperty(r => r.ReservedByName, trimmedName)
                    .SetProperty(r => r.ReservedByPhone, normalizedPhone)
                    .SetProperty(r => r.UpdatedAt, now));
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19 && exception.Message.Contains("ReservedByUserId"))
        {
            return ApiResponse<RoomResponseDto>.Fail("Tài khoản đã có một phòng đang giữ chỗ.", 409);
        }

        if (updated == 0)
        {
            return ApiResponse<RoomResponseDto>.Fail(
                $"Phòng {room.RoomCode} hiện đã có người giữ chỗ hoặc không còn trống. Bạn có thể đăng ký vào danh sách chờ (Waitlist).",
                409);
        }

        await _db.Entry(room).ReloadAsync();
        var response = ApiResponse<RoomResponseDto>.Ok(
            MapRoomToDto(room),
            $"Giữ chỗ phòng {room.RoomCode} thành công trong 24 giờ (đến {reservedUntil.ToLocalTime():HH:mm dd/MM/yyyy}).");
        response.StatusCode = 200;
        return response;
    }

    public async Task<ApiResponse<RoomResponseDto>> ReleaseReservationAsync(long roomId, UserContext user)
    {
        if (user.IsTenant)
        {
            return ApiResponse<RoomResponseDto>.Fail("Khách thuê không có quyền hủy giữ chỗ phòng.", 403);
        }

        var room = await _db.Rooms
            .Include(r => r.Branch)
            .Include(r => r.Waitlists)
            .FirstOrDefaultAsync(r => r.Id == roomId);

        if (room == null)
        {
            return ApiResponse<RoomResponseDto>.Fail("Không tìm thấy phòng trọ.", 404);
        }

        if (user.IsLandlord && room.Branch.LandlordId != user.UserId)
        {
            return ApiResponse<RoomResponseDto>.Fail("Bạn chỉ được giải phóng giữ chỗ phòng thuộc chi nhánh của mình.", 403);
        }

        var now = DateTime.UtcNow;
        await _db.Rooms
            .Where(r => r.Id == roomId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.ReservedUntil, (DateTime?)null)
                    .SetProperty(r => r.ReservedByUserId, (long?)null)
                .SetProperty(r => r.ReservedByName, (string?)null)
                .SetProperty(r => r.ReservedByPhone, (string?)null)
                .SetProperty(r => r.UpdatedAt, now));

        await _db.Entry(room).ReloadAsync();
        return ApiResponse<RoomResponseDto>.Ok(
            MapRoomToDto(room, user),
            $"Đã giải phóng giữ chỗ cho phòng {room.RoomCode}.");
    }

    public Task<int> ReleaseExpiredReservationsAsync() =>
        _waitlistService.ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();

    public Task<ApiResponse<WaitlistResponseDto>> RegisterWaitlistAsync(long roomId, CreateWaitlistDto dto) =>
        _waitlistService.RegisterWaitlistAsync(roomId, dto);

    public Task<ApiResponse<List<WaitlistResponseDto>>> GetWaitlistsAsync(
        UserContext user,
        long? branchId = null,
        long? roomId = null,
        string? status = null) =>
        _waitlistService.GetWaitlistsAsync(user, branchId, roomId, status);

    public Task<ApiResponse<WaitlistResponseDto>> UpdateWaitlistStatusAsync(long waitlistId, UpdateWaitlistStatusDto dto, UserContext user) =>
        _waitlistService.UpdateWaitlistStatusAsync(waitlistId, dto, user);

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

    private static RoomResponseDto MapRoomToDto(RoomEntity room, UserContext? user = null) => new()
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
        ReservedUntil = room.ReservedUntil,
        ReservedByName = (user != null && (user.IsAdmin || user.IsLandlord)) ? room.ReservedByName : null,
        ReservedByPhone = (user != null && (user.IsAdmin || user.IsLandlord)) ? room.ReservedByPhone : null,
        CreatedAt = room.CreatedAt,
        UpdatedAt = room.UpdatedAt
    };
}
