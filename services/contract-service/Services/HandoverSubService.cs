using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IHandoverSubService
{
    Task<ApiResponse<List<HandoverRecordDto>>> GetHandoversAsync(long contractId);
    Task<ApiResponse<HandoverRecordDto>> CreateHandoverAsync(long contractId, UpsertHandoverRecordDto dto);
    Task<ApiResponse<HandoverRecordDto>> UpdateHandoverAsync(long contractId, long handoverId, UpsertHandoverRecordDto dto);
}

// Sprint 2 - 3.1: Biên bản bàn giao tài sản (CHECK_IN khi nhận phòng, CHECK_OUT khi trả phòng).
// Mỗi hợp đồng có tối đa 1 biên bản cho mỗi loại; biên bản bị khóa khi hợp đồng đã thanh lý.
public class HandoverSubService : IHandoverSubService
{
    private const int MaxChecklistJsonLength = 4000;

    private static readonly JsonSerializerOptions ChecklistJson = new(JsonSerializerDefaults.Web)
    {
        // Giữ nguyên tiếng Việt có dấu trong CSDL thay vì mã hóa \uXXXX
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly ContractDbContext _db;

    public HandoverSubService(ContractDbContext db) => _db = db;

    public async Task<ApiResponse<List<HandoverRecordDto>>> GetHandoversAsync(long contractId)
    {
        if (!await _db.TenancyContracts.AnyAsync(c => c.Id == contractId))
            return ApiResponse<List<HandoverRecordDto>>.Fail("Không tìm thấy hợp đồng", 404);

        var records = await _db.HandoverRecords.AsNoTracking()
            .Where(h => h.ContractId == contractId)
            .ToListAsync();

        // CHECK_IN luôn đứng trước CHECK_OUT, cùng loại thì theo ngày bàn giao
        var result = records
            .OrderBy(h => h.HandoverType == HandoverTypes.CheckIn ? 0 : 1)
            .ThenBy(h => h.HandoverDate)
            .ThenBy(h => h.Id)
            .Select(ToDto)
            .ToList();
        return ApiResponse<List<HandoverRecordDto>>.Ok(result);
    }

    public async Task<ApiResponse<HandoverRecordDto>> CreateHandoverAsync(long contractId, UpsertHandoverRecordDto dto)
    {
        var contract = await _db.TenancyContracts
            .Include(c => c.HandoverRecords)
            .FirstOrDefaultAsync(c => c.Id == contractId);
        if (contract == null) return ApiResponse<HandoverRecordDto>.Fail("Không tìm thấy hợp đồng", 404);

        var type = dto.HandoverType.Trim().ToUpperInvariant();
        if (contract.HandoverRecords.Any(h => h.HandoverType == type))
            return ApiResponse<HandoverRecordDto>.Fail(
                $"Hợp đồng đã có biên bản {DisplayType(type)}. Vui lòng cập nhật biên bản hiện có.", 409);

        var error = Validate(contract, type, dto, contract.HandoverRecords, null);
        if (error != null) return error;

        var record = new HandoverRecord { ContractId = contract.Id, HandoverType = type };
        if (!Apply(record, dto, out var applyError)) return applyError!;

        _db.HandoverRecords.Add(record);
        await _db.SaveChangesAsync();
        return ApiResponse<HandoverRecordDto>.Ok(ToDto(record), $"Đã lập biên bản {DisplayType(type)}.");
    }

    public async Task<ApiResponse<HandoverRecordDto>> UpdateHandoverAsync(long contractId, long handoverId, UpsertHandoverRecordDto dto)
    {
        var contract = await _db.TenancyContracts
            .Include(c => c.HandoverRecords)
            .FirstOrDefaultAsync(c => c.Id == contractId);
        if (contract == null) return ApiResponse<HandoverRecordDto>.Fail("Không tìm thấy hợp đồng", 404);

        var record = contract.HandoverRecords.FirstOrDefault(h => h.Id == handoverId);
        if (record == null) return ApiResponse<HandoverRecordDto>.Fail("Không tìm thấy biên bản bàn giao của hợp đồng này", 404);

        var type = dto.HandoverType.Trim().ToUpperInvariant();
        if (type != record.HandoverType)
            return ApiResponse<HandoverRecordDto>.Fail("Không được đổi loại biên bản. Hãy lập biên bản mới đúng loại.", 400);

        var error = Validate(contract, type, dto, contract.HandoverRecords, record.Id);
        if (error != null) return error;

        if (!Apply(record, dto, out var applyError)) return applyError!;
        record.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return ApiResponse<HandoverRecordDto>.Ok(ToDto(record), $"Đã cập nhật biên bản {DisplayType(type)}.");
    }

    private static ApiResponse<HandoverRecordDto>? Validate(TenancyContract contract, string type,
        UpsertHandoverRecordDto dto, IEnumerable<HandoverRecord> existing, long? editingId)
    {
        if (!HandoverTypes.All.Contains(type))
            return ApiResponse<HandoverRecordDto>.Fail("Loại biên bản chỉ được là CHECK_IN hoặc CHECK_OUT.", 400);

        // Biên bản là chứng từ quyết toán cọc: khóa sau khi hợp đồng đã thanh lý/hủy
        if (contract.Status is "ENDED" or "TERMINATED" or "CANCELLED")
            return ApiResponse<HandoverRecordDto>.Fail("Hợp đồng đã kết thúc, biên bản bàn giao đã được khóa.", 409);

        // Đang đồng bộ liên dịch vụ hoặc chờ đối soát: không cho sửa chứng từ
        if (contract.Status is "ACTIVATING" or "TERMINATING" or "RECOVERY_REQUIRED")
            return ApiResponse<HandoverRecordDto>.Fail("Hợp đồng đang chờ đồng bộ/đối soát, tạm thời không thể sửa biên bản.", 409);

        if (dto.HandoverDate.Date > LeasePolicy.LatestEventDate(contract))
            return ApiResponse<HandoverRecordDto>.Fail("Ngày bàn giao không được ở tương lai.", 400);

        if (type == HandoverTypes.CheckOut)
        {
            if (contract.Status != "ACTIVE")
                return ApiResponse<HandoverRecordDto>.Fail("Chỉ lập biên bản trả phòng cho hợp đồng đang hiệu lực (ACTIVE).", 400);
            if (dto.HandoverDate.Date < contract.StartDate.Date)
                return ApiResponse<HandoverRecordDto>.Fail("Ngày trả phòng không được trước ngày bắt đầu hợp đồng.", 400);

            var checkIn = existing.FirstOrDefault(h => h.HandoverType == HandoverTypes.CheckIn && h.Id != editingId);
            if (checkIn != null)
            {
                if (dto.HandoverDate.Date < checkIn.HandoverDate.Date)
                    return ApiResponse<HandoverRecordDto>.Fail("Ngày trả phòng không được trước ngày nhận phòng.", 400);
                if (dto.ElectricMeterReading < checkIn.ElectricMeterReading || dto.WaterMeterReading < checkIn.WaterMeterReading)
                    return ApiResponse<HandoverRecordDto>.Fail(
                        $"Chỉ số trả phòng không được nhỏ hơn chỉ số nhận phòng (điện {checkIn.ElectricMeterReading}, nước {checkIn.WaterMeterReading}).", 400);
            }

            var hasReason = !string.IsNullOrWhiteSpace(dto.Notes)
                || dto.Assets.Any(a => a.Condition.Trim().ToUpperInvariant() is AssetConditions.Damaged or AssetConditions.Missing);
            if (dto.DamageCompensation > 0 && !hasReason)
                return ApiResponse<HandoverRecordDto>.Fail("Thu phí bồi thường phải ghi lý do hoặc đánh dấu thiết bị hư hỏng/thất lạc.", 400);
        }
        else
        {
            if (dto.HandoverDate.Date < contract.StartDate.Date.AddDays(-30) || dto.HandoverDate.Date > contract.EndDate.Date)
                return ApiResponse<HandoverRecordDto>.Fail("Ngày nhận phòng phải nằm trong thời hạn hợp đồng (được nhận sớm tối đa 30 ngày).", 400);
            if (dto.DamageCompensation != 0)
                return ApiResponse<HandoverRecordDto>.Fail("Phí bồi thường chỉ ghi nhận ở biên bản trả phòng (CHECK_OUT).", 400);

            var checkOut = existing.FirstOrDefault(h => h.HandoverType == HandoverTypes.CheckOut && h.Id != editingId);
            if (checkOut != null && dto.HandoverDate.Date > checkOut.HandoverDate.Date)
                return ApiResponse<HandoverRecordDto>.Fail("Ngày nhận phòng không được sau ngày trả phòng đã ghi.", 400);
            if (checkOut != null &&
                (dto.ElectricMeterReading > checkOut.ElectricMeterReading || dto.WaterMeterReading > checkOut.WaterMeterReading))
                return ApiResponse<HandoverRecordDto>.Fail("Chỉ số nhận phòng không được lớn hơn chỉ số trả phòng đã ghi.", 400);
        }

        var names = dto.Assets.Select(a => a.Name.Trim().ToLowerInvariant()).ToList();
        if (names.Any(string.IsNullOrWhiteSpace))
            return ApiResponse<HandoverRecordDto>.Fail("Tên thiết bị không được để trống.", 400);
        if (names.Distinct().Count() != names.Count)
            return ApiResponse<HandoverRecordDto>.Fail("Danh sách thiết bị bị trùng tên.", 400);
        if (dto.Assets.Any(a => !AssetConditions.All.Contains(a.Condition.Trim().ToUpperInvariant())))
            return ApiResponse<HandoverRecordDto>.Fail("Tình trạng thiết bị không hợp lệ.", 400);

        return null;
    }

    private static bool Apply(HandoverRecord record, UpsertHandoverRecordDto dto, out ApiResponse<HandoverRecordDto>? error)
    {
        var assets = dto.Assets.Select(a => new HandoverAssetItemDto
        {
            Name = a.Name.Trim(),
            Condition = a.Condition.Trim().ToUpperInvariant(),
            Note = string.IsNullOrWhiteSpace(a.Note) ? null : a.Note.Trim()
        }).ToList();

        var json = JsonSerializer.Serialize(assets, ChecklistJson);
        if (json.Length > MaxChecklistJsonLength)
        {
            error = ApiResponse<HandoverRecordDto>.Fail("Danh sách thiết bị quá dài, vui lòng rút gọn ghi chú.", 400);
            return false;
        }

        record.HandoverDate = dto.HandoverDate;
        record.ElectricMeterReading = dto.ElectricMeterReading;
        record.WaterMeterReading = dto.WaterMeterReading;
        record.AssetChecklistJson = json;
        record.DamageCompensation = record.HandoverType == HandoverTypes.CheckOut ? dto.DamageCompensation : 0;
        record.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
        error = null;
        return true;
    }

    public static HandoverRecordDto ToDto(HandoverRecord record) => new()
    {
        Id = record.Id,
        ContractId = record.ContractId,
        HandoverType = record.HandoverType,
        HandoverDate = record.HandoverDate,
        ElectricMeterReading = record.ElectricMeterReading,
        WaterMeterReading = record.WaterMeterReading,
        Assets = ParseAssets(record.AssetChecklistJson),
        DamageCompensation = record.DamageCompensation,
        Notes = record.Notes,
        CreatedAt = record.CreatedAt,
        UpdatedAt = record.UpdatedAt
    };

    // Dữ liệu cũ có thể là "[]", rỗng hoặc định dạng khác: không làm hỏng trang chi tiết
    public static List<HandoverAssetItemDto> ParseAssets(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<HandoverAssetItemDto>>(json, ChecklistJson) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private static string DisplayType(string type) => type == HandoverTypes.CheckOut ? "trả phòng" : "nhận phòng";
}
