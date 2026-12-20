using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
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

        if (request.RoomId <= 0 || string.IsNullOrWhiteSpace(request.RoomCode))
            return ApiResponse<MeterReadingDto>.Fail("Thông tin phòng không hợp lệ.", 400);

        if (request.BillingMonth is < 1 or > 12 || request.BillingYear is < 2020 or > 2100)
            return ApiResponse<MeterReadingDto>.Fail("Kỳ tính tiền (tháng/năm) không hợp lệ.", 400);

        if (ValidateValues(request.ElectricityOld, request.ElectricityNew, request.WaterOld, request.WaterNew) is { } valErr)
            return ApiResponse<MeterReadingDto>.Fail(valErr, 400);

        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            var exists = await _db.MeterReadings.AnyAsync(m =>
                !m.IsDeleted && m.RoomId == request.RoomId &&
                m.BillingMonth == request.BillingMonth && m.BillingYear == request.BillingYear);
            if (exists)
                return ApiResponse<MeterReadingDto>.Fail(
                    $"Phòng {request.RoomCode} đã ghi chỉ số kỳ {request.BillingMonth}/{request.BillingYear}. Vui lòng sửa bản ghi hiện có.", 409);

            // Chặn ghi chèn kỳ cũ hơn khi phòng đã có kỳ sau
            var next = await FindNextAsync(request.RoomId, request.BillingMonth, request.BillingYear);
            if (next != null)
                return ApiResponse<MeterReadingDto>.Fail(
                    $"Phòng đã có chỉ số kỳ sau ({next.BillingMonth}/{next.BillingYear}), không thể ghi chèn kỳ cũ hơn làm lệch chuỗi công tơ.", 400);

            // BR-04 chặt: Số đầu kỳ phải khớp tuyệt đối với số cuối kỳ trước (không lùi, không nhảy cóc)
            var prev = await FindPreviousAsync(request.RoomId, request.BillingMonth, request.BillingYear);
            if (ValidateAgainstPrevious(prev, request.ElectricityOld, request.WaterOld) is { } prevErr)
                return ApiResponse<MeterReadingDto>.Fail(prevErr, 400);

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
            await tx.CommitAsync();

            return ApiResponse<MeterReadingDto>.Ok(MapToDto(entity), "Ghi nhận chỉ số điện nước thành công.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            await tx.RollbackAsync();
            return ApiResponse<MeterReadingDto>.Fail(
                $"Phòng {request.RoomCode} đã có chỉ số kỳ {request.BillingMonth}/{request.BillingYear}.", 409);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<ApiResponse<MeterReadingDto>> UpdateMeterReadingAsync(long id, UpdateMeterReadingRequest request)
    {
        var entity = await _db.MeterReadings.FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted);
        if (entity == null)
            return ApiResponse<MeterReadingDto>.Fail("Không tìm thấy bản ghi chỉ số điện nước.", 404);
        if (!await CanAccessAsync(entity.RoomId))
            return ApiResponse<MeterReadingDto>.Fail("Không có quyền truy cập phòng hoặc chưa xác minh được quyền.", 403);

        if (await HasInvoiceAsync(entity.RoomId, entity.BillingMonth, entity.BillingYear))
            return ApiResponse<MeterReadingDto>.Fail("Kỳ này đã phát hành hóa đơn, chỉ số đã bị khóa không thể sửa.", 400);

        if (ValidateValues(request.ElectricityOld, request.ElectricityNew, request.WaterOld, request.WaterNew) is { } valErr)
            return ApiResponse<MeterReadingDto>.Fail(valErr, 400);

        // Chặn sửa kỳ cũ nếu đã tồn tại kỳ sau
        var next = await FindNextAsync(entity.RoomId, entity.BillingMonth, entity.BillingYear);
        if (next != null)
            return ApiResponse<MeterReadingDto>.Fail(
                $"Đã tồn tại chỉ số kỳ sau ({next.BillingMonth}/{next.BillingYear}), kỳ này đã khóa để giữ liên tục công tơ.", 400);

        // Kiểm tra lại số đầu kỳ khớp tuyệt đối với kỳ trước
        var prev = await FindPreviousAsync(entity.RoomId, entity.BillingMonth, entity.BillingYear);
        if (ValidateAgainstPrevious(prev, request.ElectricityOld, request.WaterOld) is { } prevErr)
            return ApiResponse<MeterReadingDto>.Fail(prevErr, 400);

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

        if (await HasInvoiceAsync(entity.RoomId, entity.BillingMonth, entity.BillingYear))
            return ApiResponse<bool>.Fail("Không thể xóa vì kỳ này đã phát hành hóa đơn.", 400);

        var next = await FindNextAsync(entity.RoomId, entity.BillingMonth, entity.BillingYear);
        if (next != null)
            return ApiResponse<bool>.Fail(
                $"Chỉ được xóa kỳ mới nhất; kỳ này đang có kỳ sau ({next.BillingMonth}/{next.BillingYear}) phụ thuộc.", 400);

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

        var prev = await FindPreviousAsync(roomId, month, year);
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

    private Task<bool> HasInvoiceAsync(long roomId, int month, int year) =>
        _db.Invoices.AnyAsync(i => !i.IsDeleted && i.RoomId == roomId && i.BillingMonth == month && i.BillingYear == year);

    private Task<MeterReading?> FindPreviousAsync(long roomId, int month, int year) =>
        _db.MeterReadings
            .Where(m => !m.IsDeleted && m.RoomId == roomId &&
                (m.BillingYear < year || (m.BillingYear == year && m.BillingMonth < month)))
            .OrderByDescending(m => m.BillingYear)
            .ThenByDescending(m => m.BillingMonth)
            .FirstOrDefaultAsync();

    private Task<MeterReading?> FindNextAsync(long roomId, int month, int year) =>
        _db.MeterReadings
            .Where(m => !m.IsDeleted && m.RoomId == roomId &&
                (m.BillingYear > year || (m.BillingYear == year && m.BillingMonth > month)))
            .OrderBy(m => m.BillingYear)
            .ThenBy(m => m.BillingMonth)
            .FirstOrDefaultAsync();

    private static string? ValidateValues(int eOld, int eNew, int wOld, int wNew)
    {
        if (eOld < 0 || eNew < 0 || wOld < 0 || wNew < 0)
            return "Chỉ số điện nước không được nhỏ hơn 0.";
        if (eNew < eOld)
            return "Chỉ số điện cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.";
        if (wNew < wOld)
            return "Chỉ số nước cuối kỳ không được nhỏ hơn chỉ số đầu kỳ.";
        return null;
    }

    private static string? ValidateAgainstPrevious(MeterReading? prev, int eOld, int wOld)
    {
        if (prev == null) return null;
        if (eOld != prev.ElectricityNew)
            return $"Chỉ số điện đầu kỳ ({eOld}) phải khớp với chỉ số cuối kỳ trước {prev.BillingMonth}/{prev.BillingYear} ({prev.ElectricityNew}).";
        if (wOld != prev.WaterNew)
            return $"Chỉ số nước đầu kỳ ({wOld}) phải khớp với chỉ số cuối kỳ trước {prev.BillingMonth}/{prev.BillingYear} ({prev.WaterNew}).";
        return null;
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