using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Controllers;

[ApiController]
[Route("api/contracts")]
public class ContractsController : ControllerBase
{
    private readonly IContractOrchestrationService _contractService;
    private readonly IContractMemberSubService _memberService;

    public ContractsController(IContractOrchestrationService contractService, IContractMemberSubService memberService)
    {
        _contractService = contractService;
        _memberService = memberService;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TenancyContract>>>> GetAll(
        [FromQuery] long? landlordId, [FromQuery] long? tenantUserId, [FromQuery] string? status)
    {
        var result = await _contractService.GetContractsAsync(landlordId, tenantUserId, status);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> GetById(long id)
    {
        var result = await _contractService.GetByIdAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> CreateDraft([FromBody] CreateContractDto dto)
    {
        var result = await _contractService.CreateDraftAsync(dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/activate")]
    public async Task<ActionResult<ApiResponse<object>>> Activate(long id)
    {
        var result = await _contractService.ActivateContractAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/renew")]
    public async Task<ActionResult<ApiResponse<TenancyContract>>> Renew(long id, [FromBody] RenewContractDto dto)
    {
        var result = await _contractService.RenewContractAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/terminate")]
    public async Task<ActionResult<ApiResponse<object>>> Terminate(long id, [FromBody] TerminateContractDto dto)
    {
        var result = await _contractService.TerminateContractAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    // Quản lý thành viên ở ghép (Góp ý của cô)
    [HttpGet("{id:long}/members")]
    public async Task<ActionResult<ApiResponse<List<ContractMember>>>> GetMembers(long id)
    {
        var result = await _memberService.GetMembersAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/members")]
    public async Task<ActionResult<ApiResponse<ContractMember>>> AddMember(long id, [FromBody] AddContractMemberDto dto)
    {
        var result = await _memberService.AddMemberAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}/members/{memberId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveMember(long id, long memberId)
    {
        var result = await _memberService.RemoveMemberAsync(id, memberId);
        return StatusCode(result.StatusCode, result);
    }
}
