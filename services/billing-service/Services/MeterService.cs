using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Services;

public interface IMeterService
{
    Task<ApiResponse<MeterReadingDto>> RecordMeterReadingAsync(CreateMeterReadingRequest request, long? recordedByUserId);
    Task<ApiResponse<MeterReadingDto>> UpdateMeterReadingAsync(long id, UpdateMeterReadingRequest request);
    Task<ApiResponse<bool>> DeleteMeterReadingAsync(long id);
    Task<ApiResponse<List<MeterReadingDto>>> GetByRoomAsync(long roomId);
    Task<ApiResponse<MeterReadingDto?>> GetPreviousReadingAsync(long roomId, int month, int year);
    Task<ApiResponse<List<MeterReadingDto>>> GetAllAsync(int? month = null, int? year = null);
}

public class MeterService : IMeterService
{
    private readonly BillingDbContext _db;
    private readonly BillingRoomAccess? _access;

    public MeterService(BillingDbContext db, BillingRoomAccess? access = null)
    {
        _db = db;
        _access = access;
    }

    public async Task<ApiResponse<MeterReadingDto>> RecordMeterReadingAsync(CreateMeterReadingRequest request, long? recordedByUserId)
    {
        if (!await CanAccessAsync(request.RoomId))
            return ApiResponse<MeterReadingDto>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);
        var exists = await _db.MeterReadings.AnyAsync(m =>
            !m.IsDeleted &&
            m.RoomId == request.RoomId &&
            m.BillingMonth == request.BillingMonth &&
            m.BillingYear == request.BillingYear);

        if (exists)
            return ApiResponse<MeterReadingDto>.Fail($"Phòng {request.RoomCode} đã ghi chỉ số kỳ {request.BillingMonth}/{request.BillingYear}. Vui lòng sửa bản ghi hiện có.", 409);

        if (request.ElectricityNew < request.ElectricityOld)
            return ApiResponse<MeterReadingDto>.Fail("Chỉ số điện cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.", 400);

        if (request.WaterNew < request.WaterOld)
            return ApiResponse<MeterReadingDto>.Fail("Chỉ số nước cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.", 400);

        var entity = new MeterReading
        {
            RoomId = request.RoomId,
            RoomCode = request.RoomCode.Trim(),
            BillingMonth = request.BillingMonth,
            BillingYear = request.BillingYear,
            ElectricityOld = request.ElectricityOld,
            ElectricityNew = request.ElectricityNew,
            WaterOld = request.WaterOld,
            WaterNew = request.WaterNew,
            RecordedByUserId = recordedByUserId,
            CreatedAt = DateTime.UtcNow
        };

        _db.MeterReadings.Add(entity);
        await _db.SaveChangesAsync();

        return ApiResponse<MeterReadingDto>.Ok(MapToDto(entity), "Ghi nhận chỉ số điện nước thành công.");
    }

    public async Task<ApiResponse<MeterReadingDto>> UpdateMeterReadingAsync(long id, UpdateMeterReadingRequest request)
    {
        var entity = await _db.MeterReadings.FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted);
        if (entity == null)
            return ApiResponse<MeterReadingDto>.Fail("Không tìm thấy bản ghi chỉ số điện nước.", 404);
        if (!await CanAccessAsync(entity.RoomId))
            return ApiResponse<MeterReadingDto>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);

        var hasInvoice = await _db.Invoices.AnyAsync(i =>
            !i.IsDeleted &&
            i.RoomId == entity.RoomId &&
            i.BillingMonth == entity.BillingMonth &&
            i.BillingYear == entity.BillingYear);

        if (hasInvoice)
            return ApiResponse<MeterReadingDto>.Fail("Kỳ này đã phát hành hóa đơn, chỉ số đã bị khóa không thể sửa.", 400);

        if (request.ElectricityNew < request.ElectricityOld)
            return ApiResponse<MeterReadingDto>.Fail("Chỉ số điện cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.", 400);

        if (request.WaterNew < request.WaterOld)
            return ApiResponse<MeterReadingDto>.Fail("Chỉ số nước cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.", 400);

        entity.ElectricityOld = request.ElectricityOld;
        entity.ElectricityNew = request.ElectricityNew;
        entity.WaterOld = request.WaterOld;
        entity.WaterNew = request.WaterNew;
        entity.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return ApiResponse<MeterReadingDto>.Ok(MapToDto(entity), "Cập nhật chỉ số điện nước thành công.");
    }

    public async Task<ApiResponse<bool>> DeleteMeterReadingAsync(long id)
    {
        var entity = await _db.MeterReadings.FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted);
        if (entity == null)
            return ApiResponse<bool>.Fail("Không tìm thấy bản ghi chỉ số điện nước.", 404);
        if (!await CanAccessAsync(entity.RoomId))
            return ApiResponse<bool>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);

        var hasInvoice = await _db.Invoices.AnyAsync(i =>
            !i.IsDeleted &&
            i.RoomId == entity.RoomId &&
            i.BillingMonth == entity.BillingMonth &&
            i.BillingYear == entity.BillingYear);

        if (hasInvoice)
            return ApiResponse<bool>.Fail("Không thể xóa vì kỳ này đã phát hành hóa đơn.", 400);

        _db.MeterReadings.Remove(entity);
        await _db.SaveChangesAsync();

        return ApiResponse<bool>.Ok(true, "Đã xóa bản ghi chỉ số điện nước.");
    }

    public async Task<ApiResponse<List<MeterReadingDto>>> GetByRoomAsync(long roomId)
    {
        if (!await CanAccessAsync(roomId))
            return ApiResponse<List<MeterReadingDto>>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);
        var list = await _db.MeterReadings
            .Where(m => !m.IsDeleted && m.RoomId == roomId)
            .OrderByDescending(m => m.BillingYear)
            .ThenByDescending(m => m.BillingMonth)
            .ToListAsync();

        return ApiResponse<List<MeterReadingDto>>.Ok(list.Select(MapToDto).ToList());
    }

    public async Task<ApiResponse<MeterReadingDto?>> GetPreviousReadingAsync(long roomId, int month, int year)
    {
        if (!await CanAccessAsync(roomId))
            return ApiResponse<MeterReadingDto?>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);
        var prev = await _db.MeterReadings
            .Where(m => !m.IsDeleted && m.RoomId == roomId &&
                (m.BillingYear < year || (m.BillingYear == year && m.BillingMonth < month)))
            .OrderByDescending(m => m.BillingYear)
            .ThenByDescending(m => m.BillingMonth)
            .FirstOrDefaultAsync();

        if (prev == null)
            return ApiResponse<MeterReadingDto?>.Ok(null, "Chưa có chỉ số kỳ trước.");

        return ApiResponse<MeterReadingDto?>.Ok(MapToDto(prev), $"Lấy chỉ số từ kỳ {prev.BillingMonth}/{prev.BillingYear}.");
    }

    public async Task<ApiResponse<List<MeterReadingDto>>> GetAllAsync(int? month = null, int? year = null)
    {
        var query = _db.MeterReadings.Where(m => !m.IsDeleted);
        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null) query = query.Where(m => allowed.Contains(m.RoomId));

        if (month.HasValue) query = query.Where(m => m.BillingMonth == month.Value);
        if (year.HasValue) query = query.Where(m => m.BillingYear == year.Value);

        var list = await query
            .OrderByDescending(m => m.BillingYear)
            .ThenByDescending(m => m.BillingMonth)
            .ThenBy(m => m.RoomCode)
            .ToListAsync();

        return ApiResponse<List<MeterReadingDto>>.Ok(list.Select(MapToDto).ToList());
    }

    private async Task<bool> CanAccessAsync(long roomId)
    {
        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        return allowed is null || allowed.Contains(roomId);
    }

    private static MeterReadingDto MapToDto(MeterReading m) => new()
    {
        Id = m.Id,
        RoomId = m.RoomId,
        RoomCode = m.RoomCode,
        BillingMonth = m.BillingMonth,
        BillingYear = m.BillingYear,
        ElectricityOld = m.ElectricityOld,
        ElectricityNew = m.ElectricityNew,
        WaterOld = m.WaterOld,
        WaterNew = m.WaterNew,
        CreatedAt = m.CreatedAt
    };
}
