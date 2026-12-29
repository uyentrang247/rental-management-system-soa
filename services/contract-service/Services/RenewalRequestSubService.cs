using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

public interface IRenewalRequestSubService
{
    Task<ApiResponse<List<ContractRenewalRequest>>> GetByContractAsync(long contractId);
    Task<ApiResponse<List<PendingRenewalRequestDto>>> GetPendingAsync(long landlordId);
    Task<ApiResponse<List<RenewalNoticeDto>>> GetNoticesAsync(long tenantUserId);
    Task<ApiResponse<bool>> MarkSeenAsync(long contractId, long requestId);
    Task<ApiResponse<ContractRenewalRequest>> AcceptOfferAsync(long contractId, long requestId);
    Task<ApiResponse<ContractRenewalRequest>> CreateAsync(long contractId, CreateRenewalRequestDto dto);
    Task<ApiResponse<ContractRenewalRequest>> CancelAsync(long contractId, long requestId);
    Task<ApiResponse<ContractRenewalRequest>> ApproveAsync(long contractId, long requestId, ApproveRenewalRequestDto dto);
    Task<ApiResponse<ContractRenewalRequest>> RejectAsync(long contractId, long requestId, RejectRenewalRequestDto dto);
}

// Khách gửi yêu cầu gia hạn, chủ trọ duyệt hoặc từ chối kèm lý do. Tăng giá thì phải được khách đồng ý.
// Mỗi thao tác khóa ghi bằng transaction trước khi đọc để bấm hai lần không gia hạn hai lần.
public class RenewalRequestSubService : IRenewalRequestSubService
{
    private readonly ContractDbContext _db;
    private readonly IContractOrchestrationService _contracts;

    public RenewalRequestSubService(ContractDbContext db, IContractOrchestrationService contracts)
    {
        _db = db;
        _contracts = contracts;
    }

    public async Task<ApiResponse<List<ContractRenewalRequest>>> GetByContractAsync(long contractId) =>
        ApiResponse<List<ContractRenewalRequest>>.Ok(await _db.ContractRenewalRequests.AsNoTracking()
            .Where(r => r.ContractId == contractId).OrderByDescending(r => r.Id).ToListAsync());

    public async Task<ApiResponse<List<PendingRenewalRequestDto>>> GetPendingAsync(long landlordId) =>
        ApiResponse<List<PendingRenewalRequestDto>>.Ok(await (
            from r in _db.ContractRenewalRequests
            join c in _db.TenancyContracts on r.ContractId equals c.Id
            where ContractRenewalRequest.OpenStatuses.Contains(r.Status) && c.Status == "ACTIVE" && c.LandlordId == landlordId
            orderby c.EndDate, r.Id
            select new PendingRenewalRequestDto
            {
                RequestId = r.Id, ContractId = c.Id, ContractCode = c.ContractCode, RoomCode = c.RoomCode,
                TenantName = c.Tenant!.FullName, TenantPhone = c.Tenant.PhoneNumber, EndDate = c.EndDate,
                ExtendMonths = r.ExtendMonths, Note = r.Note, CreatedAt = r.CreatedAt,
                Status = r.Status, OfferedMonthlyRent = r.OfferedMonthlyRent
            }).AsNoTracking().ToListAsync());

    // Kết quả khách chưa đọc; giá mới thì nhắc tới khi khách trả lời
    public async Task<ApiResponse<List<RenewalNoticeDto>>> GetNoticesAsync(long tenantUserId) =>
        ApiResponse<List<RenewalNoticeDto>>.Ok(await (
            from r in _db.ContractRenewalRequests
            join c in _db.TenancyContracts on r.ContractId equals c.Id
            where c.Status == "ACTIVE" && c.Tenant!.UserId == tenantUserId
                && (r.Status == "OFFERED" || ((r.Status == "APPROVED" || r.Status == "REJECTED") && r.TenantSeenAt == null))
            orderby r.Id descending
            select new RenewalNoticeDto
            {
                RequestId = r.Id, ContractId = c.Id, RoomCode = c.RoomCode, Status = r.Status, ExtendMonths = r.ExtendMonths,
                ResponseNote = r.ResponseNote, EndDate = c.EndDate, MonthlyRent = c.MonthlyRent,
                OfferedMonthlyRent = r.OfferedMonthlyRent, RespondedAt = r.RespondedAt
            }).AsNoTracking().ToListAsync());

    public async Task<ApiResponse<bool>> MarkSeenAsync(long contractId, long requestId)
    {
        var request = await FindAsync(contractId, requestId);
        if (request == null) return ApiResponse<bool>.Fail("Không tìm thấy yêu cầu gia hạn", 404);
        if (request.Status is not ("APPROVED" or "REJECTED"))
            return ApiResponse<bool>.Fail("Yêu cầu này chưa có kết quả.", 409);
        request.TenantSeenAt ??= System.DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true, "Đã đánh dấu đã xem.");
    }

    public async Task<ApiResponse<ContractRenewalRequest>> CreateAsync(long contractId, CreateRenewalRequestDto dto)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var contract = await _db.TenancyContracts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contractId);
        if (contract == null) return Fail("Không tìm thấy hợp đồng", 404);
        if (contract.Status != "ACTIVE") return Fail("Chỉ gửi yêu cầu gia hạn cho hợp đồng đang hiệu lực.", 400);
        if (contract.MoveOutNoticeAt.HasValue)
            return Fail("Bạn đã báo trả phòng. Hãy hủy thông báo trả phòng trước khi xin gia hạn.", 409);
        var openFrom = contract.EndDate.Date.AddDays(-LeasePolicy.RenewalRequestWindowDays);
        if (LeasePolicy.Today < openFrom)
            return Fail($"Chỉ xin gia hạn khi hợp đồng còn {LeasePolicy.RenewalRequestWindowDays} ngày trở xuống. Bạn có thể gửi yêu cầu từ ngày {openFrom:dd/MM/yyyy}.", 400);
        if (LeasePolicy.EndDateFor(contract.EndDate, dto.ExtendMonths) <= LeasePolicy.Today)
            return Fail("Hợp đồng đã quá hạn lâu. Hãy chọn thời gian gia hạn dài hơn.", 400);
        if (await _db.ContractRenewalRequests.AnyAsync(r => r.ContractId == contractId && ContractRenewalRequest.OpenStatuses.Contains(r.Status)))
            return Fail("Đã có một yêu cầu gia hạn đang chờ xử lý.", 409);

        var request = new ContractRenewalRequest
        {
            ContractId = contractId, ExtendMonths = dto.ExtendMonths,
            Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim()
        };
        _db.ContractRenewalRequests.Add(request);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<ContractRenewalRequest>.Ok(request, $"Đã gửi yêu cầu gia hạn thêm {dto.ExtendMonths} tháng. Vui lòng chờ chủ trọ duyệt.");
    }

    public Task<ApiResponse<ContractRenewalRequest>> CancelAsync(long contractId, long requestId) =>
        CloseAsync(contractId, requestId, "CANCELLED", null, "Đã hủy yêu cầu gia hạn.");

    public Task<ApiResponse<ContractRenewalRequest>> RejectAsync(long contractId, long requestId, RejectRenewalRequestDto dto) =>
        CloseAsync(contractId, requestId, "REJECTED", dto.Reason.Trim(), "Đã từ chối yêu cầu gia hạn.");

    public async Task<ApiResponse<ContractRenewalRequest>> ApproveAsync(long contractId, long requestId, ApproveRenewalRequestDto dto)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var request = await FindAsync(contractId, requestId);
        if (request == null) return Fail("Không tìm thấy yêu cầu gia hạn", 404);
        if (request.Status != "PENDING") return Fail("Yêu cầu gia hạn này đã được xử lý.", 409);
        var contract = await _db.TenancyContracts.AsNoTracking().FirstAsync(c => c.Id == contractId);
        if (contract.Status != "ACTIVE") return Fail("Hợp đồng không còn hiệu lực, không thể gia hạn.", 409);

        // Khách xin gia hạn theo giá hiện tại nên tăng giá thì phải hỏi lại khách
        if (dto.NewMonthlyRent > contract.MonthlyRent)
        {
            if (LeasePolicy.CheckRent(dto.NewMonthlyRent.Value) is { } rentError) return Fail(rentError, 400);
            request.Status = "OFFERED";
            request.OfferedMonthlyRent = dto.NewMonthlyRent;
            request.RespondedAt = request.UpdatedAt = System.DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return ApiResponse<ContractRenewalRequest>.Ok(request, $"Đã báo giá mới {dto.NewMonthlyRent:N0} đ/tháng cho khách. Hợp đồng sẽ gia hạn khi khách đồng ý.");
        }

        // RenewContractAsync đồng thời chuyển yêu cầu đang chờ của hợp đồng sang APPROVED
        var renewed = await _contracts.RenewContractAsync(contractId, new RenewContractDto
        {
            ExtendMonths = request.ExtendMonths, NewMonthlyRent = dto.NewMonthlyRent, Note = "Duyệt yêu cầu gia hạn của khách thuê"
        });
        if (!renewed.Success) return Fail(renewed.Message, renewed.StatusCode);
        await tx.CommitAsync();
        return ApiResponse<ContractRenewalRequest>.Ok(request, renewed.Message);
    }

    public async Task<ApiResponse<ContractRenewalRequest>> AcceptOfferAsync(long contractId, long requestId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var request = await FindAsync(contractId, requestId);
        if (request == null) return Fail("Không tìm thấy yêu cầu gia hạn", 404);
        if (request.Status != "OFFERED") return Fail("Không có giá mới nào đang chờ bạn đồng ý.", 409);
        var renewed = await _contracts.RenewContractAsync(contractId, new RenewContractDto
        {
            ExtendMonths = request.ExtendMonths, NewMonthlyRent = request.OfferedMonthlyRent, Note = "Khách thuê đồng ý giá mới khi gia hạn"
        });
        if (!renewed.Success) return Fail(renewed.Message, renewed.StatusCode);
        request.TenantSeenAt = System.DateTime.UtcNow; // khách tự bấm đồng ý nên không cần báo lại
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<ContractRenewalRequest>.Ok(request, renewed.Message);
    }

    private async Task<ApiResponse<ContractRenewalRequest>> CloseAsync(long contractId, long requestId, string status, string? note, string message)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var request = await FindAsync(contractId, requestId);
        if (request == null) return Fail("Không tìm thấy yêu cầu gia hạn", 404);
        if (!ContractRenewalRequest.OpenStatuses.Contains(request.Status)) return Fail("Yêu cầu gia hạn này đã được xử lý.", 409);
        request.Close(status, note);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ApiResponse<ContractRenewalRequest>.Ok(request, message);
    }

    private Task<ContractRenewalRequest?> FindAsync(long contractId, long requestId) =>
        _db.ContractRenewalRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.ContractId == contractId);

    private static ApiResponse<ContractRenewalRequest> Fail(string message, int code) => ApiResponse<ContractRenewalRequest>.Fail(message, code);
}
