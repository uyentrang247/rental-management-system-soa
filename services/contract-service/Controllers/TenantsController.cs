using System.Collections.Generic;
using System.Threading.Tasks;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Controllers;

[ApiController]
[Route("api/tenants")]
[Authorize(Roles = "ADMIN,LANDLORD")]
public class TenantsController : ControllerBase
{
    private readonly ITenantSubService _tenantService;
    private readonly ContractDbContext _db;
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public TenantsController(ITenantSubService tenantService, ContractDbContext db)
    {
        _tenantService = tenantService;
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TenantProfile>>>> GetAll([FromQuery] long landlordId = 1, [FromQuery] string? keyword = null)
    {
        if (User.IsInRole("LANDLORD")) landlordId = UserId;
        var result = await _tenantService.GetAllAsync(landlordId, keyword);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<TenantProfile>>> Create([FromBody] CreateTenantDto dto)
    {
        if (User.IsInRole("LANDLORD")) dto.LandlordId = UserId;
        var result = await _tenantService.CreateAsync(dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<TenantProfile>>> Update(long id, [FromBody] CreateTenantDto dto)
    {
        var tenant = await _db.TenantProfiles.FindAsync(id);
        if (tenant is null) return NotFound(ApiResponse<TenantProfile>.Fail("Không tìm thấy khách thuê.", 404));
        if (!User.IsInRole("ADMIN") && tenant.LandlordId != UserId) return Forbid();
        var result = await _tenantService.UpdateAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id)
    {
        var tenant = await _db.TenantProfiles.FindAsync(id);
        if (tenant is null) return NotFound(ApiResponse<bool>.Fail("Không tìm thấy khách thuê.", 404));
        if (!User.IsInRole("ADMIN") && tenant.LandlordId != UserId) return Forbid();
        var result = await _tenantService.DeleteAsync(id);
        return StatusCode(result.StatusCode, result);
    }
}
