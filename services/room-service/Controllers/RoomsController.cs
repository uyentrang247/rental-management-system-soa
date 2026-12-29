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
[Route("api/rooms")]
[Authorize(Roles = "ADMIN,LANDLORD,TENANT")]
public class RoomsController : ControllerBase
{
    private readonly IRoomService _roomService;

    public RoomsController(IRoomService roomService)
    {
        _roomService = roomService;
    }

    /// <summary>
    /// Lấy danh sách phòng trọ & thống kê sơ đồ phòng (lọc theo Chi nhánh, trạng thái, tầng, khoảng giá, từ khóa).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<RoomGridSummaryDto>>> GetRooms([FromQuery] RoomFilterDto filter)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.GetRoomsAsync(filter, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Xem chi tiết 1 phòng trọ.
    /// </summary>
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> GetRoomById(long id)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.GetRoomByIdAsync(id, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Tạo mới phòng trọ (kiểm tra duy nhất RoomCode trong cùng chi nhánh, trùng trả 409).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> CreateRoom([FromBody] CreateRoomDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.CreateRoomAsync(dto, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Cập nhật thông tin phòng trọ.
    /// </summary>
    [HttpPut("{id:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> UpdateRoom(long id, [FromBody] UpdateRoomDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.UpdateRoomAsync(id, dto, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Đổi trạng thái phòng giữa AVAILABLE, OCCUPIED, MAINTENANCE, INACTIVE (tuân thủ BR-01).
    /// </summary>
    [HttpPatch("{id:long}/status")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> UpdateRoomStatus(long id, [FromBody] UpdateRoomStatusDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.UpdateRoomStatusAsync(id, dto, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Xóa phòng trọ (chỉ cho phép khi phòng đang Trống và không có hợp đồng hiệu lực).
    /// </summary>
    [HttpDelete("{id:long}")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteRoom(long id)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.DeleteRoomAsync(id, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Giữ chỗ phòng trọ trong 24h cho Khách vãng lai (Guest) hoặc người tìm phòng (Soft-lock chống tranh chấp đồng thời - FR-05).
    /// </summary>
    [HttpPost("{id:long}/reserve")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> ReserveRoom(long id, [FromBody] ReserveRoomDto dto)
    {
        var result = await _roomService.ReserveRoomAsync(id, dto, UserContext.FromHttpContext(HttpContext));
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Giải phóng giữ chỗ 24h thủ công (Chủ trọ / Admin).
    /// </summary>
    [HttpPost("{id:long}/release-reservation")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<RoomResponseDto>>> ReleaseReservation(long id)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.ReleaseReservationAsync(id, user);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Đăng ký vào danh sách chờ thuê phòng (Waitlist - FR-05).
    /// </summary>
    [HttpPost("{id:long}/waitlist")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<WaitlistResponseDto>>> RegisterWaitlist(long id, [FromBody] CreateWaitlistDto dto)
    {
        var result = await _roomService.RegisterWaitlistAsync(id, dto);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Xem danh sách khách đang chờ thuê phòng (Chủ trọ / Admin).
    /// </summary>
    [HttpGet("waitlist")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<List<WaitlistResponseDto>>>> GetWaitlists(
        [FromQuery] long? branchId = null,
        [FromQuery] long? roomId = null,
        [FromQuery] string? status = null)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.GetWaitlistsAsync(user, branchId, roomId, status);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Cập nhật trạng thái xử lý khách trong danh sách chờ (WAITING -> CONTACTED -> CONVERTED / CANCELLED).
    /// </summary>
    [HttpPatch("waitlist/{waitlistId:long}/status")]
    [Authorize(Roles = "ADMIN,LANDLORD")]
    public async Task<ActionResult<ApiResponse<WaitlistResponseDto>>> UpdateWaitlistStatus(
        long waitlistId,
        [FromBody] UpdateWaitlistStatusDto dto)
    {
        var user = UserContext.FromHttpContext(HttpContext);
        var result = await _roomService.UpdateWaitlistStatusAsync(waitlistId, dto, user);
        return StatusCode(result.StatusCode, result);
    }
}
