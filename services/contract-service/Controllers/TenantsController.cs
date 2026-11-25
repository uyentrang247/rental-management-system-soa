using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Controllers;

[ApiController]
[Route("api/tenants")]
public class TenantsController : ControllerBase
{
    private readonly ITenantSubService _tenantService;

    public TenantsController(ITenantSubService tenantService) => _tenantService = tenantService;

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TenantProfile>>>> GetAll([FromQuery] long landlordId = 1, [FromQuery] string? keyword = null)
    {
        var result = await _tenantService.GetAllAsync(landlordId, keyword);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<TenantProfile>>> Create([FromBody] CreateTenantDto dto)
    {
        var result = await _tenantService.CreateAsync(dto);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<TenantProfile>>> Update(long id, [FromBody] CreateTenantDto dto)
    {
        var result = await _tenantService.UpdateAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }
}