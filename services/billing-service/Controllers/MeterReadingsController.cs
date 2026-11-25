using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Services;
using System.Security.Claims;
using System.Threading.Tasks;

namespace RentalManagement.Services.Billing.Controllers;

[ApiController]
[Route("api/meter-readings")]
[Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
public class MeterReadingsController : ControllerBase
{
    private readonly IMeterService _meterService;

    public MeterReadingsController(IMeterService meterService)
    {
        _meterService = meterService;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateMeterReadingRequest request)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var result = await _meterService.RecordMeterReadingAsync(request, userId > 0 ? userId : null);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateMeterReadingRequest request)
    {
        var result = await _meterService.UpdateMeterReadingAsync(id, request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        var result = await _meterService.DeleteMeterReadingAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("room/{roomId:long}")]
    public async Task<IActionResult> GetByRoom(long roomId)
    {
        var result = await _meterService.GetByRoomAsync(roomId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? month, [FromQuery] int? year)
    {
        var result = await _meterService.GetAllAsync(month, year);
        return StatusCode(result.StatusCode, result);
    }
    [HttpGet("room/{roomId:long}/previous")]
    public async Task<IActionResult> GetPrevious(long roomId, [FromQuery] int month, [FromQuery] int year)
    {
        var result = await _meterService.GetPreviousReadingAsync(roomId, month, year);
        return StatusCode(result.StatusCode, result);
    }
}