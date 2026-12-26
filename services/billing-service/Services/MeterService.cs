using System;
using System.Collections.Generic;
using System.IO;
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
    Task<ApiResponse<MeterTemplateFileDto>> GenerateImportTemplateAsync(int month, int year, long? branchId = null);
    Task<ApiResponse<MeterImportResultDto>> ImportMeterReadingsAsync(
        Stream fileStream,
        string fileName,
        int defaultMonth,
        int defaultYear,
        bool overwriteExisting,
        bool dryRun,
        long? recordedByUserId,
        long? branchId = null);
}

public class MeterService : IMeterService
{
    private readonly BillingDbContext _db;
    private readonly BillingRoomAccess? _access;
    private readonly IExternalServiceClient? _externalClient;

    public MeterService(BillingDbContext db, BillingRoomAccess? access = null, IExternalServiceClient? externalClient = null)
    {
        _db = db;
        _access = access;
        _externalClient = externalClient;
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

    public async Task<ApiResponse<MeterTemplateFileDto>> GenerateImportTemplateAsync(int month, int year, long? branchId = null)
    {
        if (month is < 1 or > 12 || year is < 2020 or > 2100)
            return ApiResponse<MeterTemplateFileDto>.Fail("Kỳ tính tiền (tháng/năm) không hợp lệ.", 400);

        if (_externalClient == null)
            return ApiResponse<MeterTemplateFileDto>.Fail("Dịch vụ kết nối hợp đồng chưa sẵn sàng.", 503);

        var (reachable, activeRooms) = await _externalClient.GetActiveRoomContractsAsync();
        if (!reachable)
            return ApiResponse<MeterTemplateFileDto>.Fail("Chưa thể kết nối Contract Service để lấy danh sách phòng đang thuê.", 503);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null)
            activeRooms = activeRooms.Where(r => allowed.Contains(r.RoomId)).ToList();

        if (branchId.HasValue && branchId.Value > 0)
            activeRooms = activeRooms.Where(r => r.BranchId == branchId.Value).ToList();

        var roomIds = activeRooms.Select(r => r.RoomId).ToList();
        var allReadings = roomIds.Count > 0
            ? await _db.MeterReadings.AsNoTracking()
                .Where(m => !m.IsDeleted && roomIds.Contains(m.RoomId))
                .ToListAsync()
            : new List<MeterReading>();

        var invoicedRoomIds = roomIds.Count > 0
            ? (await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && roomIds.Contains(i.RoomId) && i.BillingMonth == month && i.BillingYear == year)
                .Select(i => i.RoomId)
                .ToListAsync()).ToHashSet()
            : new HashSet<long>();

        var readingsByRoom = allReadings.GroupBy(m => m.RoomId).ToDictionary(g => g.Key, g => g.ToList());
        var targetKey = year * 100 + month;
        var templateRows = new List<MeterTemplateRow>();

        foreach (var room in activeRooms)
        {
            readingsByRoom.TryGetValue(room.RoomId, out var roomMeters);
            roomMeters ??= new List<MeterReading>();

            var prev = roomMeters
                .Where(m => m.BillingYear * 100 + m.BillingMonth < targetKey)
                .OrderByDescending(m => m.BillingYear)
                .ThenByDescending(m => m.BillingMonth)
                .FirstOrDefault();

            var current = roomMeters.FirstOrDefault(m => m.BillingMonth == month && m.BillingYear == year);
            var hasInvoice = invoicedRoomIds.Contains(room.RoomId);

            string note;
            if (hasInvoice)
                note = $"Đã lập hóa đơn kỳ {month}/{year} (đã khóa)";
            else if (current != null)
                note = $"Đã ghi kỳ {month}/{year} (Điện: {current.ElectricityNew}, Nước: {current.WaterNew})";
            else if (prev != null)
                note = $"Khớp cuối kỳ T{prev.BillingMonth}/{prev.BillingYear}";
            else
                note = "Kỳ đầu tiên (có thể sửa số cũ theo công tơ bàn giao)";

            templateRows.Add(new MeterTemplateRow(
                room.RoomId,
                room.BranchName,
                room.RoomCode,
                room.TenantName,
                prev?.ElectricityNew ?? current?.ElectricityOld ?? 0,
                prev?.WaterNew ?? current?.WaterOld ?? 0,
                note));
        }

        var bytes = MeterExcelHelper.BuildTemplateXlsx(month, year, templateRows);
        var branchSuffix = branchId is > 0 ? $"_CN{branchId.Value}" : "";
        var fileName = $"Mau_ChiSo_DienNuoc{branchSuffix}_T{month:D2}_{year}.xlsx";

        return ApiResponse<MeterTemplateFileDto>.Ok(new MeterTemplateFileDto
        {
            FileName = fileName,
            Content = bytes
        });
    }

    public async Task<ApiResponse<MeterImportResultDto>> ImportMeterReadingsAsync(
        Stream fileStream,
        string fileName,
        int defaultMonth,
        int defaultYear,
        bool overwriteExisting,
        bool dryRun,
        long? recordedByUserId,
        long? branchId = null)
    {
        if (defaultMonth is < 1 or > 12 || defaultYear is < 2020 or > 2100)
            return ApiResponse<MeterImportResultDto>.Fail("Kỳ tính tiền (tháng/năm) không hợp lệ.", 400);

        var parsed = MeterExcelHelper.ParseFile(fileStream, fileName);
        if (!parsed.Success)
            return ApiResponse<MeterImportResultDto>.Fail(parsed.ErrorMessage ?? "Không đọc được file import.", 400);

        if (_externalClient == null)
            return ApiResponse<MeterImportResultDto>.Fail("Dịch vụ kết nối hợp đồng chưa sẵn sàng.", 503);

        var (reachable, activeRooms) = await _externalClient.GetActiveRoomContractsAsync();
        if (!reachable)
            return ApiResponse<MeterImportResultDto>.Fail("Chưa thể kết nối Contract Service để xác minh danh sách phòng đang thuê.", 503);

        var allowed = _access is null ? null : await _access.RoomIdsAsync();
        if (allowed is not null)
            activeRooms = activeRooms.Where(r => allowed.Contains(r.RoomId)).ToList();

        var scopedActiveRooms = branchId is > 0
            ? activeRooms.Where(r => r.BranchId == branchId.Value).ToList()
            : activeRooms;

        var allRoomById = activeRooms.ToDictionary(r => r.RoomId);
        var scopedRoomsByCode = scopedActiveRooms.ToLookup(r => r.RoomCode, StringComparer.OrdinalIgnoreCase);

        var activeRoomIds = scopedActiveRooms.Select(r => r.RoomId).ToList();
        var existingReadings = activeRoomIds.Count > 0
            ? await _db.MeterReadings
                .Where(m => !m.IsDeleted && activeRoomIds.Contains(m.RoomId))
                .ToListAsync()
            : new List<MeterReading>();

        var invoicedKeys = new HashSet<(long RoomId, int BillingMonth, int BillingYear)>();
        if (activeRoomIds.Count > 0)
        {
            var existingInvoices = await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && activeRoomIds.Contains(i.RoomId))
                .Select(i => new { i.RoomId, i.BillingMonth, i.BillingYear })
                .ToListAsync();
            foreach (var inv in existingInvoices)
                invoicedKeys.Add((inv.RoomId, inv.BillingMonth, inv.BillingYear));
        }
        var readingsByRoom = existingReadings.GroupBy(m => m.RoomId).ToDictionary(g => g.Key, g => g.ToList());

        var result = new MeterImportResultDto
        {
            DryRun = dryRun,
            BillingMonth = defaultMonth,
            BillingYear = defaultYear,
            TotalRows = parsed.Rows.Count
        };

        var seenKeys = new Dictionary<(long RoomId, int Month, int Year), int>();
        var pendingOps = new List<(MeterImportRowResultDto RowDto, MeterReading? ExistingEntity)>();

        foreach (var raw in parsed.Rows)
        {
            var rowMonth = raw.BillingMonth ?? defaultMonth;
            var rowYear = raw.BillingYear ?? defaultYear;
            var rowDto = new MeterImportRowResultDto
            {
                RowNumber = raw.RowNumber,
                RoomId = raw.RoomId,
                BranchName = raw.BranchName,
                RoomCode = raw.RoomCode,
                BillingMonth = rowMonth,
                BillingYear = rowYear
            };

            // 1. Xác định phòng theo 3 tầng: ID phòng -> (Chi nhánh + Mã phòng) -> Chặn mơ hồ khi trùng mã giữa các chi nhánh
            ActiveRoomContractOption? matchedRoom = null;
            string? roomResolveError = null;
            if (raw.RoomId.HasValue && allRoomById.TryGetValue(raw.RoomId.Value, out var byIdRoom))
            {
                if (branchId is > 0 && byIdRoom.BranchId != branchId.Value)
                {
                    rowDto.BranchId = byIdRoom.BranchId;
                    rowDto.BranchName = byIdRoom.BranchName;
                    rowDto.RoomCode = byIdRoom.RoomCode;
                    rowDto.TenantName = byIdRoom.TenantName;
                    roomResolveError = $"Phòng {byIdRoom.RoomCode} thuộc '{byIdRoom.BranchName}', không nằm trong chi nhánh đang chọn để import.";
                }
                else
                {
                    matchedRoom = byIdRoom;
                }
            }
            else if (!string.IsNullOrWhiteSpace(raw.RoomCode))
            {
                var matches = scopedRoomsByCode[raw.RoomCode.Trim()].ToList();
                if (matches.Count > 1 && !string.IsNullOrWhiteSpace(raw.BranchName))
                {
                    var key = MeterExcelHelper.NormalizeTextKey(raw.BranchName);
                    var exact = matches.Where(m => MeterExcelHelper.NormalizeTextKey(m.BranchName) == key).ToList();
                    if (exact.Count == 1)
                    {
                        matches = exact;
                    }
                    else
                    {
                        var partial = matches.Where(m =>
                        {
                            var bn = MeterExcelHelper.NormalizeTextKey(m.BranchName);
                            return !string.IsNullOrEmpty(bn) && (bn.Contains(key) || key.Contains(bn));
                        }).ToList();
                        if (partial.Count == 1) matches = partial;
                    }
                }

                if (matches.Count == 1)
                {
                    matchedRoom = matches[0];
                }
                else if (matches.Count > 1)
                {
                    var branchNames = string.Join(", ", matches.Select(m => m.BranchName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                    roomResolveError = $"Mã phòng '{raw.RoomCode}' bị trùng ở {matches.Count} chi nhánh ({branchNames}). Vui lòng chọn cụ thể 1 chi nhánh trước khi import hoặc bổ sung cột 'Chi nhánh' / giữ cột 'ID phòng' từ file mẫu.";
                }
            }

            if (matchedRoom != null)
            {
                rowDto.BranchId = matchedRoom.BranchId;
                rowDto.BranchName = matchedRoom.BranchName;
                rowDto.RoomId = matchedRoom.RoomId;
                rowDto.RoomCode = matchedRoom.RoomCode;
                rowDto.TenantName = matchedRoom.TenantName;
            }

            // 2. Nếu để trống cả Điện mới và Nước mới => bỏ qua nhẹ nhàng (cho phép nhập theo đợt)
            var elecNewBlank = string.IsNullOrWhiteSpace(raw.ElectricityNewRaw);
            var waterNewBlank = string.IsNullOrWhiteSpace(raw.WaterNewRaw);
            if (elecNewBlank && waterNewBlank)
            {
                rowDto.Status = "SKIPPED";
                rowDto.Action = "SKIP";
                rowDto.Message = "Chưa nhập chỉ số mới — tự động bỏ qua.";
                result.SkippedCount++;
                result.Rows.Add(rowDto);
                continue;
            }

            if (roomResolveError != null)
            {
                MarkError(rowDto, roomResolveError);
                continue;
            }

            if (matchedRoom == null)
            {
                MarkError(rowDto, $"Phòng '{(string.IsNullOrWhiteSpace(raw.RoomCode) ? $"#{raw.RoomId}" : raw.RoomCode)}' không tồn tại, không thuộc quyền quản lý hoặc chưa có hợp đồng ACTIVE.");
                continue;
            }

            if (rowMonth is < 1 or > 12 || rowYear is < 2020 or > 2100)
            {
                MarkError(rowDto, $"Kỳ {rowMonth}/{rowYear} không hợp lệ.");
                continue;
            }

            if (elecNewBlank || waterNewBlank)
            {
                MarkError(rowDto, "Vui lòng nhập đủ cả chỉ số Điện mới và Nước mới.");
                continue;
            }

            var dedupeKey = (matchedRoom.RoomId, rowMonth, rowYear);
            if (seenKeys.TryGetValue(dedupeKey, out var firstRowNum))
            {
                MarkError(rowDto, $"Trùng phòng {matchedRoom.RoomCode} kỳ {rowMonth}/{rowYear} với dòng {firstRowNum} trong cùng file.");
                continue;
            }
            seenKeys[dedupeKey] = raw.RowNumber;

            if (invoicedKeys.Contains(dedupeKey))
            {
                MarkError(rowDto, $"Kỳ {rowMonth}/{rowYear} đã phát hành hóa đơn, chỉ số đã bị khóa.");
                continue;
            }

            readingsByRoom.TryGetValue(matchedRoom.RoomId, out var roomMeters);
            roomMeters ??= new List<MeterReading>();
            var targetPeriodKey = rowYear * 100 + rowMonth;

            var next = roomMeters
                .Where(m => m.BillingYear * 100 + m.BillingMonth > targetPeriodKey)
                .OrderBy(m => m.BillingYear)
                .ThenBy(m => m.BillingMonth)
                .FirstOrDefault();
            if (next != null)
            {
                MarkError(rowDto, $"Phòng đã có chỉ số kỳ sau ({next.BillingMonth}/{next.BillingYear}), không thể ghi chèn kỳ cũ hơn.");
                continue;
            }

            var existing = roomMeters.FirstOrDefault(m => m.BillingMonth == rowMonth && m.BillingYear == rowYear);
            if (existing != null && !overwriteExisting)
            {
                rowDto.Status = "SKIPPED";
                rowDto.Action = "SKIP";
                rowDto.ElectricityOld = existing.ElectricityOld;
                rowDto.ElectricityNew = existing.ElectricityNew;
                rowDto.WaterOld = existing.WaterOld;
                rowDto.WaterNew = existing.WaterNew;
                rowDto.Message = $"Đã ghi chỉ số kỳ {rowMonth}/{rowYear} (bật 'Ghi đè chỉ số chưa lập HĐ' nếu muốn cập nhật).";
                result.SkippedCount++;
                result.Rows.Add(rowDto);
                continue;
            }

            var prev = roomMeters
                .Where(m => m.BillingYear * 100 + m.BillingMonth < targetPeriodKey)
                .OrderByDescending(m => m.BillingYear)
                .ThenByDescending(m => m.BillingMonth)
                .FirstOrDefault();

            if (!TryParseNonNegativeInt(raw.ElectricityNewRaw, out var eNew))
            {
                MarkError(rowDto, $"Chỉ số điện mới '{raw.ElectricityNewRaw}' phải là số nguyên không âm.");
                continue;
            }

            if (!TryParseNonNegativeInt(raw.WaterNewRaw, out var wNew))
            {
                MarkError(rowDto, $"Chỉ số nước mới '{raw.WaterNewRaw}' phải là số nguyên không âm.");
                continue;
            }

            int eOld;
            if (string.IsNullOrWhiteSpace(raw.ElectricityOldRaw))
            {
                eOld = prev?.ElectricityNew ?? 0;
            }
            else if (!TryParseNonNegativeInt(raw.ElectricityOldRaw, out eOld))
            {
                MarkError(rowDto, $"Chỉ số điện cũ '{raw.ElectricityOldRaw}' phải là số nguyên không âm.");
                continue;
            }

            int wOld;
            if (string.IsNullOrWhiteSpace(raw.WaterOldRaw))
            {
                wOld = prev?.WaterNew ?? 0;
            }
            else if (!TryParseNonNegativeInt(raw.WaterOldRaw, out wOld))
            {
                MarkError(rowDto, $"Chỉ số nước cũ '{raw.WaterOldRaw}' phải là số nguyên không âm.");
                continue;
            }

            rowDto.ElectricityOld = eOld;
            rowDto.ElectricityNew = eNew;
            rowDto.WaterOld = wOld;
            rowDto.WaterNew = wNew;

            if (ValidateValues(eOld, eNew, wOld, wNew) is { } valErr)
            {
                MarkError(rowDto, valErr);
                continue;
            }

            if (ValidateAgainstPrevious(prev, eOld, wOld) is { } prevErr)
            {
                MarkError(rowDto, prevErr);
                continue;
            }

            var eUsed = eNew - eOld;
            var wUsed = wNew - wOld;
            if (eUsed > 500 || wUsed > 50)
            {
                rowDto.HasWarning = true;
                rowDto.WarningMessage = $"Tiêu thụ cao bất thường ({eUsed} kWh điện, {wUsed} m³ nước) — hãy kiểm tra để tránh dư số 0.";
                result.WarningCount++;
            }

            rowDto.Status = "VALID";
            rowDto.Action = existing != null ? "UPDATE" : "CREATE";
            rowDto.Message = existing != null
                ? "Hợp lệ — sẽ cập nhật bản ghi hiện có."
                : "Hợp lệ — sẵn sàng ghi mới.";
            result.ValidCount++;
            result.Rows.Add(rowDto);
            pendingOps.Add((rowDto, existing));
        }

        if (dryRun)
        {
            var previewMsg = result.ValidCount > 0
                ? $"Kiểm tra xong {result.TotalRows} dòng: {result.ValidCount} hợp lệ, {result.SkippedCount} bỏ qua, {result.ErrorCount} lỗi."
                : $"Không có dòng nào hợp lệ để lưu ({result.SkippedCount} bỏ qua, {result.ErrorCount} lỗi).";
            return ApiResponse<MeterImportResultDto>.Ok(result, previewMsg);
        }

        if (pendingOps.Count == 0)
        {
            return new ApiResponse<MeterImportResultDto>
            {
                Success = false,
                StatusCode = 400,
                Data = result,
                Message = $"Không có dòng hợp lệ nào để lưu ({result.SkippedCount} bỏ qua, {result.ErrorCount} lỗi)."
            };
        }

        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            var nowUtc = DateTime.UtcNow;
            foreach (var (rowDto, existingEntity) in pendingOps)
            {
                if (existingEntity != null)
                {
                    existingEntity.ElectricityOld = rowDto.ElectricityOld!.Value;
                    existingEntity.ElectricityNew = rowDto.ElectricityNew!.Value;
                    existingEntity.WaterOld = rowDto.WaterOld!.Value;
                    existingEntity.WaterNew = rowDto.WaterNew!.Value;
                    existingEntity.UpdatedAt = nowUtc;
                    result.UpdatedCount++;
                    rowDto.Message = "Đã cập nhật thành công.";
                }
                else
                {
                    _db.MeterReadings.Add(new MeterReading
                    {
                        RoomId = rowDto.RoomId!.Value,
                        RoomCode = rowDto.RoomCode,
                        BillingMonth = rowDto.BillingMonth,
                        BillingYear = rowDto.BillingYear,
                        ElectricityOld = rowDto.ElectricityOld!.Value,
                        ElectricityNew = rowDto.ElectricityNew!.Value,
                        WaterOld = rowDto.WaterOld!.Value,
                        WaterNew = rowDto.WaterNew!.Value,
                        RecordedByUserId = recordedByUserId,
                        CreatedAt = nowUtc
                    });
                    result.CreatedCount++;
                    rowDto.Message = "Đã lưu mới thành công.";
                }
            }

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            var parts = new List<string>();
            if (result.CreatedCount > 0) parts.Add($"thêm mới {result.CreatedCount} phòng");
            if (result.UpdatedCount > 0) parts.Add($"cập nhật {result.UpdatedCount} phòng");
            if (result.SkippedCount > 0) parts.Add($"bỏ qua {result.SkippedCount}");
            if (result.ErrorCount > 0) parts.Add($"{result.ErrorCount} dòng lỗi");

            return ApiResponse<MeterImportResultDto>.Ok(result, $"Import Excel hoàn tất: {string.Join(", ", parts)}.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            await tx.RollbackAsync();
            return ApiResponse<MeterImportResultDto>.Fail("Xung đột dữ liệu trùng kỳ khi lưu. Vui lòng kiểm tra lại và thử lại.", 409);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        void MarkError(MeterImportRowResultDto dto, string error)
        {
            dto.Status = "ERROR";
            dto.Action = "ERROR";
            dto.Message = error;
            result.ErrorCount++;
            result.Rows.Add(dto);
        }
    }

    private static bool TryParseNonNegativeInt(string? raw, out int value)
    {
        value = 0;
        if (!MeterExcelHelper.TryParseWholeNumber(raw, out var parsed)) return false;
        if (parsed < 0 || parsed > int.MaxValue) return false;
        value = (int)parsed;
        return true;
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