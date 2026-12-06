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
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public ContractsController(IContractOrchestrationService contractService, IContractMemberSubService memberService, ContractDbContext db)
    {
        _contractService = contractService;
        _memberService = memberService;
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TenancyContract>>>> GetAll(
        [FromQuery] long? landlordId, [FromQuery] long? tenantUserId, [FromQuery] string? status,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 100000)] int page = 1,
        [FromQuery, System.ComponentModel.DataAnnotations.Range(1, 100)] int? pageSize = null)
    {
        if (User.IsInRole("LANDLORD")) landlordId = UserId;
        if (User.IsInRole("TENANT")) tenantUserId = UserId;
        var result = await _contractService.GetContractsAsync(landlordId, tenantUserId, status,
            pageSize.HasValue ? (page - 1) * pageSize.Value : null, pageSize + 1);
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

    [HttpPost("{id:long}/renew")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> Renew(long id, [FromBody] RenewContractDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.RenewContractAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/terminate")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<object>>> Terminate(long id, [FromBody] TerminateContractDto dto)
    {
        if (!await CanAccessAsync(id)) return Forbid();
        var result = await _contractService.TerminateContractAsync(id, dto);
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

    private Task<bool> CanAccessAsync(long id)
    {
        var userId = UserId;
        var isAdmin = User.IsInRole("ADMIN");
        var isLandlord = User.IsInRole("LANDLORD");
        return _db.TenancyContracts.AnyAsync(contract => contract.Id == id &&
            (isAdmin || (isLandlord && contract.LandlordId == userId) ||
             (!isLandlord && contract.Tenant != null && contract.Tenant.UserId == userId)));
    }
}
