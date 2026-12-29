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
        // Chọn kỳ hạn theo tháng: hệ thống tự tính ngày kết thúc, tránh chọn nhầm ngày
        if (dto.TermMonths.HasValue)
            dto.EndDate = LeasePolicy.EndDateFor(dto.StartDate, dto.TermMonths.Value);
        // Luồng ngoại lệ 2a (UC-01): Thời hạn thuê tối thiểu
        if (dto.EndDate.Date < LeasePolicy.EndDateFor(dto.StartDate, LeasePolicy.MinTermMonths))
            return ApiResponse<TenancyContract>.Fail($"Thời hạn thuê tối thiểu là {LeasePolicy.MinTermMonths} tháng.", 400);

        if (dto.EndDate.Date > LeasePolicy.EndDateFor(dto.StartDate, LeasePolicy.MaxTermMonths))
            return ApiResponse<TenancyContract>.Fail($"Thời hạn thuê tối đa là {LeasePolicy.MaxTermMonths} tháng.", 400);
        if (dto.StartDate.Date < LeasePolicy.Today.AddMonths(-LeasePolicy.StartDateWindowMonths)
            || dto.StartDate.Date > LeasePolicy.Today.AddMonths(LeasePolicy.StartDateWindowMonths))
            return ApiResponse<TenancyContract>.Fail($"Ngày bắt đầu chỉ được cách hôm nay tối đa {LeasePolicy.StartDateWindowMonths} tháng.", 400);
        if (dto.EndDate.Date <= LeasePolicy.Today)
            return ApiResponse<TenancyContract>.Fail("Hợp đồng đã hết hạn, không thể lập mới.", 400);

        if (LeasePolicy.CheckRent(dto.MonthlyRent) is { } rentError)
            return ApiResponse<TenancyContract>.Fail(rentError, 400);
        if (!LeasePolicy.IsWholeMoney(dto.DepositAmount))
            return ApiResponse<TenancyContract>.Fail("Tiền cọc phải là số tiền chẵn đồng.", 400);
        // Tiền cọc tối thiểu 1 tháng tiền thuê để chủ trọ không lỗ khi khách bỏ đi giữa tháng
        if (dto.DepositAmount < dto.MonthlyRent)
            return ApiResponse<TenancyContract>.Fail($"Tiền cọc tối thiểu bằng 1 tháng tiền thuê ({dto.MonthlyRent:N0} đ).", 400);
        if (dto.DepositAmount > dto.MonthlyRent * LeasePolicy.MaxDepositMonths)
            return ApiResponse<TenancyContract>.Fail($"Tiền cọc tối đa bằng {LeasePolicy.MaxDepositMonths} tháng tiền thuê ({dto.MonthlyRent * LeasePolicy.MaxDepositMonths:N0} đ).", 400);

        var tenant = await _db.TenantProfiles.FindAsync(dto.TenantId);
        if (tenant == null)
            return ApiResponse<TenancyContract>.Fail("Không tìm thấy hồ sơ khách thuê đại diện.", 404);
        if (LeasePolicy.CheckBirthDate(tenant.DateOfBirth) is { } birthError)
            return ApiResponse<TenancyContract>.Fail(birthError, 400);

        // Kiểm tra trùng hợp đồng ACTIVE trên cùng 1 phòng (BR-01)
        var hasActive = await _db.TenancyContracts
            .AnyAsync(c => c.RoomId == dto.RoomId && ContractRoomReservation.States.Contains(c.Status));
        if (hasActive)
            return ApiResponse<TenancyContract>.Fail("Phòng đang có hợp đồng khác còn hiệu lực.", 409);

        // Kiểm tra trạng thái phòng từ Room Service
        var roomInfo = await _externalClient.CheckRoomAvailabilityAsync(dto.RoomId);
        if (!roomInfo.IsAvailable)
            return ApiResponse<TenancyContract>.Fail("Phòng hiện không ở trạng thái AVAILABLE (trống).", 400);

        // Khóa ghi để hai lần lập cùng lúc không trùng mã hợp đồng hoặc trùng phòng
        await using var tx = await _db.Database.BeginTransactionAsync();
        var otherDraft = await _db.TenancyContracts.Where(c => c.RoomId == dto.RoomId && c.Status == "DRAFT")
            .Select(c => c.ContractCode).FirstOrDefaultAsync();
        if (otherDraft != null)
            return ApiResponse<TenancyContract>.Fail($"Phòng đã có hợp đồng nháp {otherDraft}. Hãy kích hoạt hoặc hủy bản nháp đó trước.", 409);
        if (await ResidencyGuard.FindConflictAsync(_db, dto.LandlordId, new[] { tenant.IdentityCard }, 0) is { } residency)
            return ApiResponse<TenancyContract>.Fail(residency, 409);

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
            RoomCode = string.IsNullOrWhiteSpace(roomInfo.RoomCode) ? dto.RoomCode : roomInfo.RoomCode,
            RoomMaxOccupants = roomInfo.MaxOccupants > 0 ? roomInfo.MaxOccupants : dto.RoomMaxOccupants,
            TenantId = dto.TenantId,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            MonthlyRent = dto.MonthlyRent,
            DepositAmount = dto.DepositAmount,
            BillingCycleDay = dto.BillingCycleDay,
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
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
        await tx.CommitAsync();
        return ApiResponse<TenancyContract>.Ok(contract, $"Đã lập hợp đồng nháp {contractCode}");
    }

    // UC-01 & AC-01: Kích hoạt hợp đồng -> Đổi phòng OCCUPIED -> Tự động cấp tài khoản TENANT
    public async Task<ApiResponse<object>> ActivateContractAsync(long id)
    {
        // Khóa ghi trong lúc kiểm tra; nhả khóa trước khi gọi Auth/Room
        await using var tx = await _db.Database.BeginTransactionAsync();
        var contract = await _db.TenancyContracts
            .Include(c => c.Tenant)
            .Include(c => c.Members.Where(m => m.IsActive))
            .FirstOrDefaultAsync(c => c.Id == id);

        if (contract == null)
            return ApiResponse<object>.Fail("Không tìm thấy hợp đồng", 404);

        if (contract.Status != "DRAFT")
            return ApiResponse<object>.Fail($"Chỉ có thể kích hoạt hợp đồng ở trạng thái DRAFT (Hiện tại: {contract.Status}).", 400);

        if (contract.EndDate.Date <= LeasePolicy.Today)
            return ApiResponse<object>.Fail("Hợp đồng đã hết hạn, không thể kích hoạt. Hãy hủy bản nháp và lập hợp đồng mới.", 400);
        if (LeasePolicy.CheckBirthDate(contract.Tenant?.DateOfBirth) is { } birthError)
            return ApiResponse<object>.Fail(birthError, 400);
        if (1 + contract.Members.Count > contract.RoomMaxOccupants)
            return ApiResponse<object>.Fail($"Số người ở vượt sức chứa của phòng ({contract.RoomMaxOccupants} người).", 400);

        // Phải thu đủ cọc trước khi giao phòng
        var missingDeposit = contract.DepositAmount - await DepositSubService.CollectedAsync(_db, id);
        if (missingDeposit > 0)
            return ApiResponse<object>.Fail($"Chưa thu đủ tiền cọc, còn thiếu {missingDeposit:N0} đ. Hãy ghi nhận thu cọc trước khi kích hoạt.", 400);

        // AC-02: Chặn trùng hợp đồng ACTIVE
        var conflict = await _db.TenancyContracts
            .AnyAsync(c => c.Id != id && c.RoomId == contract.RoomId && ContractRoomReservation.States.Contains(c.Status));
        if (conflict)
            return ApiResponse<object>.Fail("Phòng đang có hợp đồng khác còn hiệu lực.", 409);

        // Người ký hoặc người ở ghép có thể đã vào phòng khác sau khi lập bản nháp này
        var residents = contract.Members.Select(m => m.IdentityCard).Append(contract.Tenant!.IdentityCard).ToList();
        if (await ResidencyGuard.FindConflictAsync(_db, contract.LandlordId, residents, id) is { } residency)
            return ApiResponse<object>.Fail(residency, 409);

        contract.Status = "ACTIVATING";
        contract.TerminationNote = "Đang đồng bộ kích hoạt với Auth/Room.";
        try
        {
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }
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
        if (dto.ExtendMonths.HasValue) dto.NewEndDate = LeasePolicy.EndDateFor(contract.EndDate, dto.ExtendMonths.Value);
        if (dto.NewEndDate <= contract.EndDate)
            return ApiResponse<TenancyContract>.Fail("Ngày kết thúc mới phải lớn hơn ngày kết thúc hiện tại.", 400);
        if (dto.NewEndDate.Date <= LeasePolicy.Today)
            return ApiResponse<TenancyContract>.Fail("Ngày kết thúc mới phải sau hôm nay. Hãy chọn kỳ gia hạn dài hơn.", 400);
        if (dto.NewEndDate.Date > LeasePolicy.EndDateFor(contract.EndDate, LeasePolicy.MaxTermMonths))
            return ApiResponse<TenancyContract>.Fail($"Mỗi lần gia hạn tối đa {LeasePolicy.MaxTermMonths} tháng.", 400);
        if (dto.NewMonthlyRent is > 0 && LeasePolicy.CheckRent(dto.NewMonthlyRent.Value) is { } rentError)
            return ApiResponse<TenancyContract>.Fail(rentError, 400);

        _db.ContractRenewals.Add(new ContractRenewal
        {
            ContractId = contract.Id, OldEndDate = contract.EndDate, NewEndDate = dto.NewEndDate,
            OldMonthlyRent = contract.MonthlyRent,
            NewMonthlyRent = dto.NewMonthlyRent > 0 ? dto.NewMonthlyRent.Value : contract.MonthlyRent,
            Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim()
        });
        // Đã gia hạn (duyệt hoặc chủ trọ gia hạn trực tiếp) thì yêu cầu đang chờ của khách coi như xong
        foreach (var request in await _db.ContractRenewalRequests.Where(r => r.ContractId == id && ContractRenewalRequest.OpenStatuses.Contains(r.Status)).ToListAsync())
            request.Close("APPROVED", $"Gia hạn đến {dto.NewEndDate:dd/MM/yyyy}, giá thuê {(dto.NewMonthlyRent > 0 ? dto.NewMonthlyRent.Value : contract.MonthlyRent):N0} đ/tháng");
        contract.ClearMoveOutNotice(); // khách ở tiếp nên báo trả phòng trước đó không còn hiệu lực
        contract.EndDate = dto.NewEndDate;
        if (dto.NewMonthlyRent.HasValue && dto.NewMonthlyRent.Value > 0)
            contract.MonthlyRent = dto.NewMonthlyRent.Value;

        // Tăng giá thuê làm cọc cũ thấp hơn 1 tháng tiền thuê mới: nâng mức cọc để chủ trọ thu bù
        var topUp = Math.Max(0, contract.MonthlyRent - contract.DepositAmount);
        contract.DepositAmount += topUp;
        contract.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        var message = $"Gia hạn hợp đồng thành công đến {contract.EndDate:dd/MM/yyyy}.";
        return ApiResponse<TenancyContract>.Ok(contract, topUp > 0
            ? $"{message} Cần thu bù {topUp:N0} đ tiền cọc cho đủ 1 tháng tiền thuê mới."
            : message);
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

        // Thanh lý sẽ trả phòng về trống và khóa tài khoản ngay nên không được ghi ngày chưa tới
        if (dto.ActualEndDate.Date > LeasePolicy.LatestEventDate(contract))
            return ApiResponse<object>.Fail("Ngày trả phòng không được ở tương lai. Hãy thanh lý vào đúng ngày khách trả phòng.", 400);

        var handovers = await _db.HandoverRecords.AsNoTracking().Where(h => h.ContractId == id).ToListAsync();
        var checkIn = handovers.FirstOrDefault(h => h.HandoverType == HandoverTypes.CheckIn);
        if (checkIn != null && (dto.FinalElectricReading < checkIn.ElectricMeterReading || dto.FinalWaterReading < checkIn.WaterMeterReading))
            return ApiResponse<object>.Fail($"Chỉ số cuối không được nhỏ hơn chỉ số nhận phòng (điện {checkIn.ElectricMeterReading}, nước {checkIn.WaterMeterReading}).", 400);
        // Trừ cọc bồi thường phải có căn cứ: ghi chú thanh lý hoặc biên bản trả phòng đã ghi khoản này
        if (dto.DamageCompensation > 0 && string.IsNullOrWhiteSpace(dto.TerminationNote)
            && !handovers.Any(h => h.HandoverType == HandoverTypes.CheckOut && h.DamageCompensation > 0))
            return ApiResponse<object>.Fail("Trừ tiền bồi thường phải ghi rõ lý do ở ghi chú thanh lý.", 400);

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
            var held = await DepositSubService.HeldAsync(_db, contract);
            var early = LeasePolicy.Evaluate(contract, dto.ActualEndDate, held);
            var penalty = dto.WaiveEarlyPenalty ? 0 : early.Penalty;
            var totalDeduction = dto.DamageCompensation + dto.UnpaidInvoiceAmount + penalty;
            var refund = held - totalDeduction; // chỉ hoàn trên số cọc đã thu thật

            contract.Status = "ENDED";
            contract.ActualEndDate = dto.ActualEndDate;
            contract.DeductionAmount = totalDeduction;
            contract.EarlyTerminationPenalty = penalty;
            contract.DepositRefundAmount = refund;
            contract.TerminationNote = dto.TerminationNote;
            contract.UpdatedAt = DateTime.UtcNow;
            foreach (var request in await _db.ContractRenewalRequests.Where(r => r.ContractId == id && ContractRenewalRequest.OpenStatuses.Contains(r.Status)).ToListAsync())
                request.Close("REJECTED", "Hợp đồng đã thanh lý");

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
                DepositAmount = held,
                UnpaidDebt = dto.UnpaidInvoiceAmount,
                DamageCompensation = dto.DamageCompensation,
                EarlyTerminationPenalty = penalty,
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
            DepositAmount = await DepositSubService.HeldAsync(_db, contract),
            DamageCompensation = checkOut?.DamageCompensation ?? 0,
            ActualEndDate = contract.ActualEndDate ?? checkOut?.HandoverDate,
            FinalElectricReading = checkOut?.ElectricMeterReading,
            FinalWaterReading = checkOut?.WaterMeterReading
        };

        if (contract.Status == "ENDED" && contract.DeductionAmount.HasValue)
        {
            preview.IsFinal = true;
            preview.TotalDeduction = contract.DeductionAmount.Value;
            preview.EarlyTerminationPenalty = contract.EarlyTerminationPenalty ?? 0;
            preview.UnpaidDebt = Math.Max(0, contract.DeductionAmount.Value - preview.DamageCompensation - preview.EarlyTerminationPenalty);
            preview.RefundAmount = contract.DepositRefundAmount ?? preview.DepositAmount - contract.DeductionAmount.Value;
            return ApiResponse<SettlementPreviewDto>.Ok(preview);
        }

        var debt = await _externalClient.GetOutstandingDebtAsync(contract.Id);
        preview.DebtAvailable = debt != null;
        preview.UnpaidDebt = debt?.TotalOutstanding ?? 0;
        preview.UnpaidInvoices = debt?.Invoices ?? new List<SettlementInvoiceDto>();
        // Chưa biết ngày trả thì giả định khách ở hết hạn, không trừ khoản trả phòng sớm
        var early = LeasePolicy.Evaluate(contract, checkOut?.HandoverDate ?? contract.PlannedMoveOutDate ?? contract.EndDate, preview.DepositAmount);
        preview.IsEarlyMoveOut = early.IsEarly;
        preview.NoticeDays = early.NoticeDays;
        preview.MissingNoticeDays = early.MissingNoticeDays;
        preview.EarlyTerminationPenalty = early.Penalty;
        preview.TotalDeduction = preview.UnpaidDebt + preview.DamageCompensation + early.Penalty;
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
