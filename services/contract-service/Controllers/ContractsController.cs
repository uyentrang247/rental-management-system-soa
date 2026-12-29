using System.Collections.Generic;
using System.Threading.Tasks;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Controllers;

[ApiController]
[Route("api/contracts")]
[Authorize(Roles = "ADMIN,LANDLORD,TENANT")]
public class ContractsController : ControllerBase
{
    private readonly IContractOrchestrationService _contractService;
    private readonly IContractMemberSubService _memberService;
    private readonly ContractDbContext _db;
    private readonly IExternalServiceClient _external;
    private readonly IHandoverSubService _handoverService;
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public ContractsController(IContractOrchestrationService contractService, IContractMemberSubService memberService, ContractDbContext db, IExternalServiceClient external, IHandoverSubService? handoverService = null)
    {
        _contractService = contractService;
        _memberService = memberService;
        _db = db;
        _external = external;
        _handoverService = handoverService ?? new HandoverSubService(db);
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TenancyContract>>>> GetAll(
        [FromQuery] long? landlordId, [FromQuery] long? tenantUserId, [FromQuery] string? status,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 100000)] int page = 1,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 100)] int? pageSize = null,
        [FromQuery, System.ComponentModel.DataAnnotations.StringLength(ContractSearch.MaxLength)] string? search = null)
    {
        if (User.IsInRole("LANDLORD")) landlordId = UserId;
        if (User.IsInRole("TENANT"))
        {
            tenantUserId = UserId;
            status = status?.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase) == true ? "ACTIVE"
                : status?.Equals("TERMINATED", StringComparison.OrdinalIgnoreCase) == true ? "TERMINATED"
                : "ACTIVE,TERMINATED";
        }
        var result = await _contractService.GetContractsAsync(landlordId, tenantUserId, status,
            pageSize.HasValue ? (page - 1) * pageSize.Value : null, pageSize + 1, search);
        if (pageSize.HasValue && result.Data is not null)
        {
            var hasNext = result.Data.Count > pageSize.Value;
            Response.Headers["X-Has-Next"] = hasNext ? "true" : "false";
            if (hasNext) result.Data.RemoveAt(result.Data.Count - 1);
        }
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> GetById(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.GetByIdAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> CreateDraft([FromBody] CreateContractDto dto)
    {
        if (User.IsInRole("LANDLORD")) dto.LandlordId = UserId;
        var tenant = await _db.TenantProfiles.FindAsync(dto.TenantId);
        if (tenant is null) return NotFound(ApiResponse<TenancyContract>.Fail("Không tìm thấy khách thuê.", 404));
        if (tenant.LandlordId != dto.LandlordId) return Forbid();
        var result = await _contractService.CreateDraftAsync(dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/activate")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<object>>> Activate(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.ActivateContractAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/cancel-draft")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<ActionResult<ApiResponse<object>>> CancelDraft(long id)
    {
        var contract = await _db.TenancyContracts.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.LandlordId, c.Status })
            .FirstOrDefaultAsync();
        if (contract is null) return NotFound(ApiResponse<object>.Fail("Không tìm thấy hợp đồng.", 404));
        if (contract.LandlordId != UserId) return Forbid();
        if (contract.Status != "DRAFT")
            return Conflict(ApiResponse<object>.Fail("Chỉ được hủy hợp đồng còn ở trạng thái bản nháp.", 409));
        if (await _db.DepositReceipts.AnyAsync(r => r.ContractId == id))
            return Conflict(ApiResponse<object>.Fail("Bản nháp đã thu tiền cọc. Hãy hoàn lại cọc cho khách và hủy phiếu thu trước.", 409));

        var updated = await _db.TenancyContracts
            .Where(c => c.Id == id && c.LandlordId == UserId && c.Status == "DRAFT")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.Status, "CANCELLED")
                .SetProperty(c => c.UpdatedAt, DateTime.UtcNow));
        return updated == 1
            ? Ok(ApiResponse<object>.Ok(new { id, status = "CANCELLED" }, "Đã hủy bản nháp hợp đồng."))
            : Conflict(ApiResponse<object>.Fail("Trạng thái hợp đồng đã thay đổi. Vui lòng tải lại trang.", 409));
    }

    [HttpPost("{id:long}/renew")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> Renew(long id, [FromBody] RenewContractDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.RenewContractAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}/renewals")]
    public async Task<IActionResult> GetRenewals(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var items = await _db.ContractRenewals.AsNoTracking().Where(r => r.ContractId == id).OrderByDescending(r => r.Id).ToListAsync();
        return Ok(ApiResponse<List<ContractRenewal>>.Ok(items));
    }

    // Khách gửi yêu cầu gia hạn, chủ trọ duyệt hoặc từ chối
    [HttpGet("renewal-requests/pending")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> GetPendingRenewalRequests([FromServices] IRenewalRequestSubService requests)
    {
        var result = await requests.GetPendingAsync(UserId);
        return StatusCode(result.StatusCode, result);
    }

    // Khách xem kết quả yêu cầu gia hạn chưa đọc
    [HttpGet("renewal-requests/notices")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> GetRenewalNotices([FromServices] IRenewalRequestSubService requests)
    {
        var result = await requests.GetNoticesAsync(UserId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renewal-requests/{requestId:long}/seen")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> MarkRenewalNoticeSeen(long id, long requestId, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.MarkSeenAsync(id, requestId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renewal-requests/{requestId:long}/accept")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> AcceptRenewalOffer(long id, long requestId, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.AcceptOfferAsync(id, requestId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}/renewal-requests")]
    public async Task<IActionResult> GetRenewalRequests(long id, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.GetByContractAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renewal-requests")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> RequestRenewal(long id, [FromBody] CreateRenewalRequestDto dto, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.CreateAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}/renewal-requests/{requestId:long}")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> CancelRenewalRequest(long id, long requestId, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.CancelAsync(id, requestId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renewal-requests/{requestId:long}/approve")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> ApproveRenewalRequest(long id, long requestId, [FromBody] ApproveRenewalRequestDto dto, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.ApproveAsync(id, requestId, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renewal-requests/{requestId:long}/reject")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> RejectRenewalRequest(long id, long requestId, [FromBody] RejectRenewalRequestDto dto, [FromServices] IRenewalRequestSubService requests)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await requests.RejectAsync(id, requestId, dto);
        return StatusCode(result.StatusCode, result);
    }

    // Phòng sắp trống: hợp đồng sắp/đã hết hạn hoặc khách đã báo trả phòng
    [HttpGet("expiring")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<IActionResult> GetExpiring([FromServices] IMoveOutSubService moveOut,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 365)] int days = LeasePolicy.DefaultWarningDays)
    {
        var result = await moveOut.GetExpiringAsync(User.IsInRole("LANDLORD") ? UserId : null, days);
        return StatusCode(result.StatusCode, result);
    }

    // Khách thuê tự báo, hoặc chủ trọ ghi nhận giúp khi khách báo trực tiếp
    [HttpPost("{id:long}/move-out-notice")]
    [Authorize(Roles = "LANDLORD,TENANT")]
    public async Task<IActionResult> NotifyMoveOut(long id, [FromBody] MoveOutNoticeDto dto, [FromServices] IMoveOutSubService moveOut)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await moveOut.NotifyAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}/move-out-notice")]
    [Authorize(Roles = "LANDLORD,TENANT")]
    public async Task<IActionResult> CancelMoveOut(long id, [FromServices] IMoveOutSubService moveOut)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await moveOut.CancelNoticeAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}/deposit")]
    public async Task<IActionResult> GetDeposit(long id, [FromServices] IDepositSubService deposits)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await deposits.GetSummaryAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/deposit-receipts")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<IActionResult> AddDepositReceipt(long id, [FromBody] CreateDepositReceiptDto dto, [FromServices] IDepositSubService deposits)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await deposits.AddReceiptAsync(id, dto, UserId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}/deposit-receipts/{receiptId:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<IActionResult> RemoveDepositReceipt(long id, long receiptId, [FromServices] IDepositSubService deposits)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await deposits.RemoveReceiptAsync(id, receiptId);
        return StatusCode(result.StatusCode, result);
    }

    // Sprint 2 - 3.2: Chỉ LANDLORD sở hữu HĐ được thanh lý (ADMIN chỉ xem & phục hồi qua /recover)
    [HttpPost("{id:long}/terminate")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<ActionResult<ApiResponse<object>>> Terminate(long id, [FromBody] TerminateContractDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.TerminateContractAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    // Bảng quyết toán cọc: LANDLORD/ADMIN xem HĐ trong phạm vi, TENANT chỉ xem HĐ của mình
    [HttpGet("{id:long}/settlement")]
    public async Task<ActionResult<ApiResponse<SettlementPreviewDto>>> GetSettlement(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.GetSettlementPreviewAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    // Quản lý thành viên ở ghép (Góp ý của cô)
    [HttpGet("{id:long}/members")]
    public async Task<ActionResult<ApiResponse<List<ContractMember>>>> GetMembers(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _memberService.GetMembersAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/members")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<ContractMember>>> AddMember(long id, [FromBody] AddContractMemberDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _memberService.AddMemberAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}/members/{memberId:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveMember(long id, long memberId)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _memberService.RemoveMemberAsync(id, memberId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}/handovers")]
    public async Task<ActionResult<ApiResponse<List<HandoverRecordDto>>>> GetHandovers(long id)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _handoverService.GetHandoversAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/handovers")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<HandoverRecordDto>>> CreateHandover(long id, [FromBody] UpsertHandoverRecordDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _handoverService.CreateHandoverAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}/handovers/{handoverId:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<HandoverRecordDto>>> UpdateHandover(long id, long handoverId, [FromBody] UpsertHandoverRecordDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _handoverService.UpdateHandoverAsync(id, handoverId, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/recover")]
    [Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> Recover(long id, [FromQuery] string target)
    {
        if (target is not ("ACTIVE" or "DRAFT")) return BadRequest();
        var contract = await _db.TenancyContracts.Include(c => c.Tenant).FirstOrDefaultAsync(c => c.Id == id);
        if (contract is null) return NotFound();
        if (contract.Status is not ("ACTIVATING" or "TERMINATING" or "RECOVERY_REQUIRED")) return Conflict();
        if (contract.Tenant is null) return Conflict();
        if (contract.Tenant.UserId is null)
        {
            var resolved = await _external.FindTenantAccountAsync(contract.Tenant.PhoneNumber);
            if (resolved is not > 0) return Conflict(ApiResponse<object>.Fail("Chưa xác minh được duy nhất tài khoản khách thuê từ Auth. Giữ trạng thái cần đối soát.", 409));
            contract.Tenant.UserId = resolved;
            await _db.SaveChangesAsync();
        }
        try
        {
            var room = await _external.UpdateRoomStatusAsync(contract.RoomId, target == "ACTIVE" ? "OCCUPIED" : "AVAILABLE", contract.Id);
            if (!room) return StatusCode(503, ApiResponse<object>.Fail("Phòng chưa khớp hợp đồng. Không thay đổi tài khoản, cần đối soát trước khi tiếp tục.", 503));
            var account = target == "ACTIVE"
                ? await _external.ReactivateTenantAccountAsync(contract.Tenant.UserId.Value)
                : await _external.DeactivateTenantAccountAsync(contract.Tenant.UserId.Value);
            if (!account) return StatusCode(503, ApiResponse<object>.Fail("Chưa phục hồi được Auth. Giữ trạng thái cần đối soát.", 503));
        }
        catch (UnknownRemoteOutcomeException)
        {
            contract.Status = "RECOVERY_REQUIRED";
            contract.TerminationNote = "Phản hồi phục hồi Room/Auth chưa xác định. Cần đối soát, không coi là đã hoàn tất.";
            await _db.SaveChangesAsync();
            return StatusCode(503, ApiResponse<object>.Fail(contract.TerminationNote, 503));
        }
        contract.Status = target;
        contract.TerminationNote = $"Quản trị viên {UserId} phục hồi về {target} lúc {DateTime.UtcNow:O}.";
        contract.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { contract.Id, contract.Status }));
    }

    private Task<bool> CanAccessAsync(long id)
    {
        var userId = UserId;
        var isAdmin = User.IsInRole("ADMIN");
        var isLandlord = User.IsInRole("LANDLORD");
        return _db.TenancyContracts.AnyAsync(contract => contract.Id == id &&
            (isAdmin || (isLandlord && contract.LandlordId == userId) ||
             (!isLandlord && contract.Tenant != null && contract.Tenant.UserId == userId &&
              (contract.Status == "ACTIVE" || contract.Status == "ENDED" || contract.Status == "TERMINATED"))));
    }
}
