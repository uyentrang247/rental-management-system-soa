using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RentalManagement.Common;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Services;

namespace RentalManagement.Services.Room.Controllers;

[ApiController]
[Route("api/branches")]
[Authorize(Roles = "ADMIN,LANDLORD,TENANT")]
public class BranchesController : ControllerBase
{
    private readonly IBranchService _branchService;

    public BranchesController(IBranchService branchService)
    {
        _branchService = branchService;
    }

    /// <summary>
    /// Lấy danh sách chi nhánh công khai trên bản đồ (không yêu cầu đăng nhập).
    /// </summary>
    [HttpGet("map")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<List<BranchMapDto>>>> GetMapBranches()
    {
        var result = await _branchService.GetMapBranchesAsync();
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Tìm chi nhánh gần trường ĐH / tọa độ trong bán kính radiusKm (công thức Haversine).
    /// </summary>
    [HttpGet("nearby")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<List<BranchMapDto>>>> GetNearbyBranches(
        [FromQuery] double lat,
        [FromQuery] double lng,
        [FromQuery] double radiusKm = 3)
    {
        var result = await _branchService.GetNearbyBranchesAsync(lat, lng, radiusKm);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Lấy danh sách chi nhánh / dãy trọ (lọc theo quyền sở hữu chủ trọ, quận/huyện, từ khóa).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<BranchResponseDto>>>> GetBranches(
        [FromQuery] string? district = null,
        [FromQuery] string? search = null)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _branchService.GetBranchesAsync(user, district, search);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Xem chi tiết một chi nhánh / dãy trọ.
    /// </summary>
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<BranchResponseDto>>> GetBranchById(long id)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _branchService.GetBranchByIdAsync(id, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Tạo mới chi nhánh / dãy trọ (ADMIN, LANDLORD).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<BranchResponseDto>>> CreateBranch([FromBody] CreateBranchDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _branchService.CreateBranchAsync(dto, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Cập nhật thông tin chi nhánh (chỉ chủ sở hữu hoặc ADMIN).
    /// </summary>
    [HttpPut("{id:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<BranchResponseDto>>> UpdateBranch(long id, [FromBody] UpdateBranchDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _branchService.UpdateBranchAsync(id, dto, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Xóa mềm chi nhánh nếu không còn phòng đang có khách thuê.
    /// </summary>
    [HttpDelete("{id:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteBranch(long id)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _branchService.DeleteBranchAsync(id, user);
        return StatusCode(result.StatusCode, result);
    }
}
