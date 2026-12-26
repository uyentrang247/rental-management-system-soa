using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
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

    [HttpGet("import-template")]
    public async Task<IActionResult> DownloadImportTemplate([FromQuery] int month, [FromQuery] int year, [FromQuery] long? branchId = null)
    {
        var result = await _meterService.GenerateImportTemplateAsync(month, year, branchId);
        if (!result.Success || result.Data == null)
            return StatusCode(result.StatusCode, result);

        return File(result.Data.Content, result.Data.ContentType, result.Data.FileName);
    }

    [HttpPost("import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> Import(
        IFormFile? file,
        [FromForm] int billingMonth,
        [FromForm] int billingYear,
        [FromForm] bool overwriteExisting = false,
        [FromForm] bool dryRun = true,
        [FromForm] long? branchId = null)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("Vui lòng chọn file Excel (.xlsx) hoặc CSV (.csv) để import.", 400));

        if (file.Length > 5 * 1024 * 1024)
            return BadRequest(ApiResponse<object>.Fail("Dung lượng file vượt quá giới hạn tối đa 5 MB.", 400));

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        await using var stream = file.OpenReadStream();
        var result = await _meterService.ImportMeterReadingsAsync(
            stream,
            file.FileName,
            billingMonth,
            billingYear,
            overwriteExisting,
            dryRun,
            userId > 0 ? userId : null,
            branchId);

        return StatusCode(result.StatusCode, result);
    }
}