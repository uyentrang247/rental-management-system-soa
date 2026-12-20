using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IContractOrchestrationService
{
    Task<ApiResponse<List<TenancyContract>>> GetContractsAsync(long? landlordId, long? tenantUserId, string? status, int? skip = null, int? take = null, string? search = null);
    Task<ApiResponse<TenancyContract>> GetByIdAsync(long id);
    Task<ApiResponse<TenancyContract>> CreateDraftAsync(CreateContractDto dto);
    Task<ApiResponse<object>> ActivateContractAsync(long id);
    Task<ApiResponse<TenancyContract>> RenewContractAsync(long id, RenewContractDto dto);
    Task<ApiResponse<object>> TerminateContractAsync(long id, TerminateContractDto dto);
    Task<ApiResponse<SettlementPreviewDto>> GetSettlementPreviewAsync(long id);
}

public class ContractOrchestrationService : IContractOrchestrationService
{
    private readonly ContractDbContext _db;
    private readonly IExternalServiceClient _externalClient;

    public ContractOrchestrationService(ContractDbContext db, IExternalServiceClient externalClient)
    {
        _db = db;
        _externalClient = externalClient;
    }

    public async Task<ApiResponse<List<TenancyContract>>> GetContractsAsync(long? landlordId, long? tenantUserId, string? status, int? skip = null, int? take = null, string? search = null)
    {
        var query = _db.TenancyContracts
            .Include(c => c.Tenant)
            .Include(c => c.Members.Where(m => m.IsActive))
            .AsNoTracking().AsQueryable();

        if (landlordId.HasValue)
            query = query.Where(c => c.LandlordId == landlordId.Value);

        if (tenantUserId.HasValue)
            query = query.Where(c => c.Tenant != null && c.Tenant.UserId == tenantUserId.Value);

        // Sprint 2 - 3.3: hỗ trợ lọc nhiều trạng thái "A,B,C"; TERMINATED là tên nghiệp vụ của ENDED
        var statuses = ContractStatusFilter.Parse(status);
        if (statuses.Count > 0)
            query = query.Where(c => statuses.Contains(c.Status));

        query = query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id);

        List<TenancyContract> list;
        var keyword = ContractSearch.Normalize(search);
        if (keyword.Length == 0)
        {
            if (skip.HasValue) query = query.Skip(skip.Value);
            if (take.HasValue) query = query.Take(take.Value);
            list = await query.ToListAsync();
        }
        else
        {
            // Tìm không dấu/không phân biệt hoa thường (SQLite không hỗ trợ bỏ dấu tiếng Việt):
            // lọc trong phạm vi đã giới hạn theo chủ trọ/khách thuê rồi mới phân trang.
            IEnumerable<TenancyContract> matched = (await query.ToListAsync()).Where(c => ContractSearch.Matches(c, keyword));
            if (skip.HasValue) matched = matched.Skip(skip.Value);
            if (take.HasValue) matched = matched.Take(take.Value);
            list = matched.ToList();
        }
        return ApiResponse<List<TenancyContract>>.Ok(list);
    }

    public async Task<ApiResponse<TenancyContract>> GetByIdAsync(long id)
    {
        var contract = await _db.TenancyContracts
            .Include(c => c.Tenant)
            .Include(c => c.Members.Where(m => m.IsActive))
            .Include(c => c.HandoverRecords)
            .FirstOrDefaultAsync(c => c.Id == id);

        return contract == null
            ? ApiResponse<TenancyContract>.Fail("Không tìm thấy hợp đồng", 404)
            : ApiResponse<TenancyContract>.Ok(contract);
    }

    public async Task<ApiResponse<TenancyContract>> CreateDraftAsync(CreateContractDto dto)
    {
        // Luồng ngoại lệ 2a (UC-01): Thời hạn tối thiểu 30 ngày
        if ((dto.EndDate - dto.StartDate).TotalDays < 30)
            return ApiResponse<TenancyContract>.Fail("Ngày kết thúc phải sau ngày bắt đầu ít nhất 30 ngày.", 400);

        var tenant = await _db.TenantProfiles.FindAsync(dto.TenantId);
        if (tenant == null)
            return ApiResponse<TenancyContract>.Fail("Không tìm thấy hồ sơ khách thuê đại diện.", 404);

        // Kiểm tra trùng hợp đồng ACTIVE trên cùng 1 phòng (BR-01)
        var hasActive = await _db.TenancyContracts
            .AnyAsync(c => c.RoomId == dto.RoomId && c.Status == "ACTIVE");
        if (hasActive)
            return ApiResponse<TenancyContract>.Fail("Phòng đang có hợp đồng khác còn hiệu lực.", 409);

        // Kiểm tra trạng thái phòng từ Room Service
        var roomInfo = await _externalClient.CheckRoomAvailabilityAsync(dto.RoomId);
        if (!roomInfo.IsAvailable)
            return ApiResponse<TenancyContract>.Fail("Phòng hiện không ở trạng thái AVAILABLE (trống).", 400);

        // Sinh mã hợp đồng tự động HD-YYYYMM-NNN
        var prefix = $"HD-{DateTime.UtcNow:yyyyMM}-";
        var countInMonth = await _db.TenancyContracts.CountAsync(c => c.ContractCode.StartsWith(prefix));
        var contractCode = $"{prefix}{(countInMonth + 1):D3}";

        var contract = new TenancyContract
        {
            ContractCode = contractCode,
            LandlordId = dto.LandlordId,
            BranchId = dto.BranchId,
            RoomId = dto.RoomId,
            RoomCode = string.IsNullOrWhiteSpace(dto.RoomCode) ? roomInfo.RoomCode : dto.RoomCode,
            RoomMaxOccupants = dto.RoomMaxOccupants > 0 ? dto.RoomMaxOccupants : roomInfo.MaxOccupants,
            TenantId = dto.TenantId,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            MonthlyRent = dto.MonthlyRent,
            DepositAmount = dto.DepositAmount,
            BillingCycleDay = dto.BillingCycleDay,
            Status = "DRAFT"
        };

        // Kèm biên bản bàn giao nhận phòng ban đầu
        contract.HandoverRecords.Add(new HandoverRecord
        {
            HandoverType = "CHECK_IN",
            HandoverDate = dto.StartDate,
            ElectricMeterReading = dto.InitialElectricReading,
            WaterMeterReading = dto.InitialWaterReading,
            AssetChecklistJson = string.IsNullOrWhiteSpace(dto.AssetChecklistJson) ? "[]" : dto.AssetChecklistJson,
            Notes = "Biên bản bàn giao khi lập hợp đồng"
        });

        _db.TenancyContracts.Add(contract);
        await _db.SaveChangesAsync();
        return ApiResponse<TenancyContract>.Ok(contract, $"Đã lập hợp đồng nháp {contractCode}");
    }

    // UC-01 & AC-01: Kích hoạt hợp đồng -> Đổi phòng OCCUPIED -> Tự động cấp tài khoản TENANT
    public async Task<ApiResponse<object>> ActivateContractAsync(long id)
    {
        var contract = await _db.TenancyContracts
            .Include(c => c.Tenant)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (contract == null)
            return ApiResponse<object>.Fail("Không tìm thấy hợp đồng", 404);

        if (contract.Status != "DRAFT")
            return ApiResponse<object>.Fail($"Chỉ có thể kích hoạt hợp đồng ở trạng thái DRAFT (Hiện tại: {contract.Status}).", 400);

        // AC-02: Chặn trùng hợp đồng ACTIVE
        var conflict = await _db.TenancyContracts
            .AnyAsync(c => c.Id != id && c.RoomId == contract.RoomId && ContractRoomReservation.States.Contains(c.Status));
        if (conflict)
            return ApiResponse<object>.Fail("Phòng đang có hợp đồng khác còn hiệu lực.", 409);

        contract.Status = "ACTIVATING";
        contract.TerminationNote = "Đang đồng bộ kích hoạt với Auth/Room.";
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 } sql && sql.Message.Contains("TenancyContracts.RoomId"))
        {
            _db.ChangeTracker.Clear();
            return ApiResponse<object>.Fail("Phòng đang được một hợp đồng khác sử dụng hoặc đối soát.", 409);
        }
        ProvisionTenantResponse? provisioned = null;
        var roomChanged = false;
        try
        {
            // 1. Gọi Auth Service cấp tài khoản tự động cho người đại diện
            var account = await _externalClient.ProvisionTenantAccountAsync(new ProvisionTenantRequest
            {
                TenantId = contract.TenantId,
                FullName = contract.Tenant!.FullName,
                PhoneNumber = contract.Tenant.PhoneNumber,
                Email = contract.Tenant.Email
            });

            if (account == null)
                throw new InvalidOperationException("Không thể cấp tài khoản khách thuê.");
            provisioned = account;
            contract.Tenant!.UserId = account.UserId;
            await _db.SaveChangesAsync();

            // 2. Gọi Room Service chuyển trạng thái phòng sang OCCUPIED
            var roomUpdated = await _externalClient.UpdateRoomStatusAsync(contract.RoomId, "OCCUPIED", contract.Id);
            if (!roomUpdated)
            {
                // Compensating action: khóa lại user vừa tạo nếu cập nhật phòng thất bại
                throw new InvalidOperationException("Không thể cập nhật trạng thái phòng.");
            }
            roomChanged = true;

            // 3. Lưu trạng thái ACTIVE vào contract.db
            contract.Status = "ACTIVE";
            contract.UpdatedAt = DateTime.UtcNow;
            contract.Tenant.UserId = account.UserId;

            await _db.SaveChangesAsync();

            return ApiResponse<object>.Ok(new
            {
                Contract = contract,
                ProvisionedAccount = account
            }, "Kích hoạt hợp đồng thành công và đã tự động cấp tài khoản đăng nhập cho khách thuê.");
        }
        catch (Exception error)
        {
            var uncertain = IsUnknown(error);
            _db.ChangeTracker.Clear();
            var persisted = await _db.TenancyContracts.FindAsync(id);
            var restoredRoom = !uncertain && (!roomChanged || await Compensate(() => _externalClient.UpdateRoomStatusAsync(contract.RoomId, "AVAILABLE", contract.Id)));
            var restoredAccount = !uncertain && (provisioned is null || await Compensate(() => _externalClient.DeactivateTenantAccountAsync(provisioned.UserId)));
            if (persisted is not null)
            {
                persisted.Status = restoredRoom && restoredAccount ? "DRAFT" : "RECOVERY_REQUIRED";
                persisted.TerminationNote = restoredRoom && restoredAccount
                    ? "Kích hoạt thất bại, đã phục hồi trạng thái trước thao tác."
                    : "Cần quản trị viên đối soát Room/Auth sau lỗi kích hoạt.";
                await _db.SaveChangesAsync();
            }
            return ApiResponse<object>.Fail(restoredRoom && restoredAccount
                ? "Kích hoạt chưa hoàn tất. Đã phục hồi trạng thái, vui lòng thử lại."
                : "Kích hoạt chưa hoàn tất. Cần quản trị viên đối soát Room/Auth trước khi tiếp tục.", 503);
        }
    }

    // FR-07: Gia hạn hợp đồng & bảo lưu lịch sử
    public async Task<ApiResponse<TenancyContract>> RenewContractAsync(long id, RenewContractDto dto)
    {
        var contract = await _db.TenancyContracts.FindAsync(id);
        if (contract == null) return ApiResponse<TenancyContract>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "ACTIVE")
            return ApiResponse<TenancyContract>.Fail("Chỉ gia hạn được hợp đồng đang ACTIVE.", 400);
        if (dto.NewEndDate <= contract.EndDate)
            return ApiResponse<TenancyContract>.Fail("Ngày kết thúc mới phải lớn hơn ngày kết thúc hiện tại.", 400);

        contract.EndDate = dto.NewEndDate;
        if (dto.NewMonthlyRent.HasValue && dto.NewMonthlyRent.Value > 0)
            contract.MonthlyRent = dto.NewMonthlyRent.Value;
        contract.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return ApiResponse<TenancyContract>.Ok(contract, "Gia hạn hợp đồng thành công");
    }

    // UC-04 & AC-05 & BR-06, BR-07: Quyết toán công nợ, thanh lý hợp đồng, trả phòng & khóa user
    public async Task<ApiResponse<object>> TerminateContractAsync(long id, TerminateContractDto dto)
    {
        var contract = await _db.TenancyContracts
            .Include(c => c.Tenant)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (contract == null) return ApiResponse<object>.Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "ACTIVE")
            return ApiResponse<object>.Fail("Chỉ có thể thanh lý hợp đồng đang ở trạng thái ACTIVE.", 400);

        if (dto.ActualEndDate.Date < contract.StartDate.Date)
            return ApiResponse<object>.Fail("Ngày trả phòng không được trước ngày bắt đầu hợp đồng.", 400);

        // AC-05: Kỳ trả phòng phải đã chốt điện nước và lập hóa đơn để công nợ bao gồm cả tháng cuối
        if (!await _externalClient.IsFinalPeriodBilledAsync(contract.Id, contract.RoomId, dto))
            return ApiResponse<object>.Fail("Chưa chốt kỳ trả phòng. Cần ghi chỉ số điện/nước cuối khớp với số nhập ở đây và lập hóa đơn của hợp đồng cho tháng trả phòng trước khi thanh lý.", 400);

        // BR-03 (Sprint 2 - 3.2): Tự động lấy công nợ chưa thanh toán từ Billing thay vì nhập tay
        var debt = await _externalClient.GetOutstandingDebtAsync(contract.Id);
        if (debt == null)
            return ApiResponse<object>.Fail("Chưa lấy được công nợ từ Billing Service. Không thể tính tiền hoàn cọc, vui lòng thử lại sau.", 503);
        dto.UnpaidInvoiceAmount = debt.TotalOutstanding;

        // Lưu dấu vết trước các thao tác liên dịch vụ để không mất trạng thái nếu tiến trình dừng.
        contract.Status = "TERMINATING";
        contract.TerminationNote = "Đang đồng bộ thanh lý. Nếu tiến trình dừng, cần đối soát Room/Auth trước khi tiếp tục.";
        await _db.SaveChangesAsync();
        var roomChanged = false;
        var accountChanged = false;
        using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            var totalDeduction = dto.DamageCompensation + dto.UnpaidInvoiceAmount;
            var refund = contract.DepositAmount - totalDeduction;

            contract.Status = "ENDED";
            contract.ActualEndDate = dto.ActualEndDate;
            contract.DeductionAmount = totalDeduction;
            contract.DepositRefundAmount = refund;
            contract.TerminationNote = dto.TerminationNote;
            contract.UpdatedAt = DateTime.UtcNow;

            // Lưu biên bản bàn giao trả phòng (CHECK_OUT). Nếu chủ trọ đã lập biên bản kiểm kê
            // trả phòng từ trước (Sprint 2 - 3.1) thì chốt số liệu vào biên bản đó, giữ nguyên danh sách thiết bị.
            var checkOut = await _db.HandoverRecords
                .FirstOrDefaultAsync(h => h.ContractId == contract.Id && h.HandoverType == "CHECK_OUT");
            if (checkOut == null)
            {
                contract.HandoverRecords.Add(new HandoverRecord
                {
                    HandoverType = "CHECK_OUT",
                    HandoverDate = dto.ActualEndDate,
                    ElectricMeterReading = dto.FinalElectricReading,
                    WaterMeterReading = dto.FinalWaterReading,
                    DamageCompensation = dto.DamageCompensation,
                    Notes = dto.TerminationNote ?? "Biên bản bàn giao thanh lý hợp đồng"
                });
            }
            else
            {
                checkOut.HandoverDate = dto.ActualEndDate;
                checkOut.ElectricMeterReading = dto.FinalElectricReading;
                checkOut.WaterMeterReading = dto.FinalWaterReading;
                checkOut.DamageCompensation = dto.DamageCompensation;
                checkOut.Notes = dto.TerminationNote ?? checkOut.Notes;
                checkOut.UpdatedAt = DateTime.UtcNow;
            }

            // BR-02: Trả phòng về trạng thái AVAILABLE
            if (!await _externalClient.UpdateRoomStatusAsync(contract.RoomId, "AVAILABLE", contract.Id))
                throw new InvalidOperationException("Không thể trả phòng về trạng thái AVAILABLE. Chưa hoàn tất thanh lý.");
            roomChanged = true;

            // BR-07: Tự động khóa tài khoản Người thuê khi hợp đồng kết thúc
            if (contract.Tenant?.UserId != null)
            {
                if (!await _externalClient.DeactivateTenantAccountAsync(contract.Tenant.UserId.Value))
                {
                    throw new InvalidOperationException("Không thể khóa tài khoản khách thuê. Chưa hoàn tất thanh lý.");
                }
                accountChanged = true;
            }

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return ApiResponse<object>.Ok(new
            {
                ContractCode = contract.ContractCode,
                DepositAmount = contract.DepositAmount,
                UnpaidDebt = dto.UnpaidInvoiceAmount,
                DamageCompensation = dto.DamageCompensation,
                TotalDeduction = totalDeduction,
                FinalSettlement = refund, // Dương: trả lại khách; Âm: khách đóng thêm
                UnpaidInvoices = debt.Invoices
            }, refund >= 0
                ? $"Thanh lý hợp đồng thành công. Hoàn cọc cho khách {refund:N0} đ; phòng đã chuyển về AVAILABLE và khóa tài khoản khách thuê."
                : $"Thanh lý hợp đồng thành công. Khách cần đóng thêm {-refund:N0} đ; phòng đã chuyển về AVAILABLE và khóa tài khoản khách thuê.");
        }
        catch (Exception error)
        {
            var uncertain = IsUnknown(error);
            await tx.RollbackAsync();
            await tx.DisposeAsync();
            var accountRestored = !uncertain && (!accountChanged || await Compensate(() => _externalClient.ReactivateTenantAccountAsync(contract.Tenant!.UserId!.Value)));
            var roomRestored = !uncertain && (!roomChanged || await Compensate(() => _externalClient.UpdateRoomStatusAsync(contract.RoomId, "OCCUPIED", contract.Id)));
            _db.ChangeTracker.Clear();
            var persisted = await _db.TenancyContracts.FindAsync(id);
            if (persisted is not null)
            {
                persisted.Status = accountRestored && roomRestored ? "ACTIVE" : "RECOVERY_REQUIRED";
                persisted.TerminationNote = accountRestored && roomRestored
                    ? "Thanh lý thất bại, đã phục hồi trạng thái trước thao tác."
                    : "Cần đối soát Room/Auth: phục hồi sau thanh lý chưa hoàn tất.";
                await _db.SaveChangesAsync();
            }
            return ApiResponse<object>.Fail(accountRestored && roomRestored
                ? "Thanh lý chưa hoàn tất. Đã phục hồi trạng thái trước thao tác, vui lòng thử lại."
                : "Thanh lý chưa hoàn tất, cần quản trị viên đối soát Room/Auth trước khi tiếp tục.", 503);
        }
    }
    // Sprint 2 - 3.2: Bảng quyết toán cọc. HĐ đang hiệu lực: tính tạm từ công nợ Billing hiện tại và
    // phí bồi thường ở biên bản trả phòng (nếu đã lập). HĐ đã thanh lý: trả đúng số liệu đã chốt.
    public async Task<ApiResponse<SettlementPreviewDto>> GetSettlementPreviewAsync(long id)
    {
        var contract = await _db.TenancyContracts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (contract == null) return ApiResponse<SettlementPreviewDto>.Fail("Không tìm thấy hợp đồng", 404);

        var checkOut = await _db.HandoverRecords.AsNoTracking()
            .FirstOrDefaultAsync(h => h.ContractId == id && h.HandoverType == "CHECK_OUT");
        var preview = new SettlementPreviewDto
        {
            ContractId = contract.Id,
            ContractCode = contract.ContractCode,
            Status = contract.Status,
            DepositAmount = contract.DepositAmount,
            DamageCompensation = checkOut?.DamageCompensation ?? 0,
            ActualEndDate = contract.ActualEndDate ?? checkOut?.HandoverDate,
            FinalElectricReading = checkOut?.ElectricMeterReading,
            FinalWaterReading = checkOut?.WaterMeterReading
        };

        if (contract.Status == "ENDED" && contract.DeductionAmount.HasValue)
        {
            preview.IsFinal = true;
            preview.TotalDeduction = contract.DeductionAmount.Value;
            preview.UnpaidDebt = Math.Max(0, contract.DeductionAmount.Value - preview.DamageCompensation);
            preview.RefundAmount = contract.DepositRefundAmount ?? contract.DepositAmount - contract.DeductionAmount.Value;
            return ApiResponse<SettlementPreviewDto>.Ok(preview);
        }

        var debt = await _externalClient.GetOutstandingDebtAsync(contract.Id);
        preview.DebtAvailable = debt != null;
        preview.UnpaidDebt = debt?.TotalOutstanding ?? 0;
        preview.UnpaidInvoices = debt?.Invoices ?? new List<SettlementInvoiceDto>();
        preview.TotalDeduction = preview.UnpaidDebt + preview.DamageCompensation;
        preview.RefundAmount = preview.DepositAmount - preview.TotalDeduction;
        return ApiResponse<SettlementPreviewDto>.Ok(preview, debt == null
            ? "Chưa lấy được công nợ từ Billing Service, số liệu công nợ tạm tính bằng 0."
            : "Bảng quyết toán cọc tạm tính");
    }

    private static bool IsUnknown(Exception error) => error is UnknownRemoteOutcomeException or HttpRequestException or TaskCanceledException;
    private static async Task<bool> Compensate(Func<Task<bool>> action)
    {
        try { return await action(); }
        catch (Exception error) when (IsUnknown(error)) { return false; }
    }

}
