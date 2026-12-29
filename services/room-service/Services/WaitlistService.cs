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

public interface IWaitlistService
{
    Task<ApiResponse<WaitlistResponseDto>> RegisterWaitlistAsync(long roomId, CreateWaitlistDto dto);
    Task<ApiResponse<List<WaitlistResponseDto>>> GetWaitlistsAsync(UserContext user, long? branchId = null, long? roomId = null, string? status = null);
    Task<ApiResponse<WaitlistResponseDto>> UpdateWaitlistStatusAsync(long waitlistId, UpdateWaitlistStatusDto dto, UserContext user);
    Task<int> ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();
}

public class WaitlistService : IWaitlistService
{
    private static readonly Regex PhoneRegex = new(@"^(0|\+84)[0-9]{9}$", RegexOptions.Compiled);
    private readonly RoomDbContext _db;

    public WaitlistService(RoomDbContext db)
    {
        _db = db;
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

        await ReleaseExpiredReservationsAndPrioritizeWaitlistAsync();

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
            .ThenBy(w => w.CreatedAt)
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

    /// <summary>
    /// Tự động giải phóng các phòng đã hết hạn giữ chỗ 24h về AVAILABLE và ưu tiên người #1 trong Waitlist (FIFO).
    /// </summary>
    public async Task<int> ReleaseExpiredReservationsAndPrioritizeWaitlistAsync()
    {
        var now = DateTime.UtcNow;
        var expiredRooms = await _db.Rooms
            .Where(r => r.ReservedUntil != null && r.ReservedUntil <= now)
            .ToListAsync();

        if (expiredRooms.Count == 0)
        {
            return 0;
        }

        var releasedCount = 0;
        foreach (var room in expiredRooms)
        {
            var updated = await _db.Rooms
                .Where(r => r.Id == room.Id && r.ReservedUntil != null && r.ReservedUntil <= now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.ReservedUntil, (DateTime?)null)
                    .SetProperty(r => r.ReservedByUserId, (long?)null)
                    .SetProperty(r => r.ReservedByName, (string?)null)
                    .SetProperty(r => r.ReservedByPhone, (string?)null)
                    .SetProperty(r => r.Status, r => r.ActiveContractId == null && r.Status == RoomStatuses.Available ? RoomStatuses.Available : r.Status)
                    .SetProperty(r => r.UpdatedAt, now));

            if (updated == 0)
            {
                continue;
            }

            releasedCount++;
            await _db.Entry(room).ReloadAsync();

            // Ưu tiên người #1 trong Waitlist (FIFO: PriorityOrder tăng dần, CreatedAt tăng dần)
            var firstWaiting = await _db.RoomWaitlists
                .Where(w => w.RoomId == room.Id && w.Status == WaitlistStatuses.Waiting)
                .OrderBy(w => w.PriorityOrder)
                .ThenBy(w => w.CreatedAt)
                .FirstOrDefaultAsync();

            if (firstWaiting != null)
            {
                firstWaiting.Status = WaitlistStatuses.Contacted;
                firstWaiting.Note = string.IsNullOrWhiteSpace(firstWaiting.Note)
                    ? "[Ưu tiên #1 - Phòng vừa hết giữ chỗ 24h]"
                    : $"[Ưu tiên #1 - Phòng vừa hết giữ chỗ 24h] {firstWaiting.Note}";
                firstWaiting.UpdatedAt = now;
                await _db.SaveChangesAsync();
            }
        }

        return releasedCount;
    }

    internal static WaitlistResponseDto MapWaitlistToDto(RoomWaitlist w) => new()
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
