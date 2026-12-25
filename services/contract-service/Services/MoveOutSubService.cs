using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IMoveOutSubService
{
    Task<ApiResponse<List<ExpiringContractDto>>> GetExpiringAsync(long? landlordId, int days);
    Task<ApiResponse<TenancyContract>> NotifyAsync(long contractId, MoveOutNoticeDto dto);
    Task<ApiResponse<TenancyContract>> CancelNoticeAsync(long contractId);
}

// Cảnh báo phòng sắp trống (sắp hết hạn / khách đã báo trả) và nhận báo trả phòng
public class MoveOutSubService : IMoveOutSubService
{
    private readonly ContractDbContext _db;

    public MoveOutSubService(ContractDbContext db) => _db = db;

    public async Task<ApiResponse<List<ExpiringContractDto>>> GetExpiringAsync(long? landlordId, int days)
    {
        var today = LeasePolicy.Today;
        var before = today.AddDays(days + 1);
        var query = _db.TenancyContracts.AsNoTracking().Include(c => c.Tenant).Where(c => c.Status == "ACTIVE");
        if (landlordId.HasValue) query = query.Where(c => c.LandlordId == landlordId.Value);
        var contracts = await query
            .Where(c => c.EndDate < before || (c.PlannedMoveOutDate != null && c.PlannedMoveOutDate < before))
            .ToListAsync();

        var result = contracts.Select(c =>
        {
            var vacant = c.PlannedMoveOutDate.HasValue && c.PlannedMoveOutDate.Value < c.EndDate
                ? c.PlannedMoveOutDate.Value.Date : c.EndDate.Date;
            var left = (vacant - today).Days;
            return new ExpiringContractDto
            {
                ContractId = c.Id, ContractCode = c.ContractCode, RoomId = c.RoomId, RoomCode = c.RoomCode,
                TenantName = c.Tenant?.FullName ?? string.Empty, TenantPhone = c.Tenant?.PhoneNumber ?? string.Empty,
                EndDate = c.EndDate, PlannedMoveOutDate = c.PlannedMoveOutDate, ExpectedVacantDate = vacant, DaysLeft = left,
                Reason = left < 0 ? "OVERDUE" : c.PlannedMoveOutDate.HasValue ? "MOVE_OUT_NOTICE" : "EXPIRING",
                Level = left <= 15 ? "URGENT" : left <= 30 ? "WARNING" : "NOTICE"
            };
        }).OrderBy(x => x.ExpectedVacantDate).ThenBy(x => x.ContractId).ToList();
        return ApiResponse<List<ExpiringContractDto>>.Ok(result);
    }

    public async Task<ApiResponse<TenancyContract>> NotifyAsync(long contractId, MoveOutNoticeDto dto)
    {
        var contract = await _db.TenancyContracts.FindAsync(contractId);
        if (contract == null) return ApiResponse<TenancyContract>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "ACTIVE")
            return ApiResponse<TenancyContract>.Fail("Chỉ báo trả phòng cho hợp đồng đang hiệu lực.", 400);
        var planned = dto.PlannedMoveOutDate.Date;
        if (planned < LeasePolicy.Today)
            return ApiResponse<TenancyContract>.Fail("Ngày dự kiến trả phòng không được ở quá khứ.", 400);
        if (planned < contract.StartDate.Date)
            return ApiResponse<TenancyContract>.Fail("Ngày trả phòng không được trước ngày bắt đầu hợp đồng.", 400);
        if (planned > contract.EndDate.Date)
            return ApiResponse<TenancyContract>.Fail("Ngày trả phòng sau ngày hết hạn. Vui lòng gia hạn hợp đồng trước.", 400);

        if (await _db.ContractRenewalRequests.AnyAsync(r => r.ContractId == contractId && ContractRenewalRequest.OpenStatuses.Contains(r.Status)))
            return ApiResponse<TenancyContract>.Fail("Đang có yêu cầu gia hạn chưa xử lý xong. Hãy hủy hoặc từ chối yêu cầu đó trước khi báo trả phòng.", 409);

        // Dời ngày trả sớm hơn thì tính lại thời điểm báo; dời muộn hơn thì giữ nguyên lần báo đầu
        if (contract.MoveOutNoticeAt == null || planned < contract.PlannedMoveOutDate)
            contract.MoveOutNoticeAt = DateTime.UtcNow;
        contract.PlannedMoveOutDate = planned;
        contract.MoveOutNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
        contract.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var early = LeasePolicy.Evaluate(contract, planned, await DepositSubService.HeldAsync(_db, contract));
        return ApiResponse<TenancyContract>.Ok(contract, early.Penalty > 0
            ? $"Đã ghi nhận trả phòng ngày {planned:dd/MM/yyyy}. Báo trước thiếu {early.MissingNoticeDays} ngày nên dự kiến trừ cọc {early.Penalty:N0} đ."
            : $"Đã ghi nhận trả phòng ngày {planned:dd/MM/yyyy}, không bị trừ cọc vì báo trước đủ thời gian.");
    }

    public async Task<ApiResponse<TenancyContract>> CancelNoticeAsync(long contractId)
    {
        var contract = await _db.TenancyContracts.FindAsync(contractId);
        if (contract == null) return ApiResponse<TenancyContract>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "ACTIVE" || contract.MoveOutNoticeAt == null)
            return ApiResponse<TenancyContract>.Fail("Hợp đồng chưa có thông báo trả phòng.", 400);
        contract.ClearMoveOutNotice();
        contract.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return ApiResponse<TenancyContract>.Ok(contract, "Đã hủy thông báo trả phòng.");
    }
}
