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
[Route("api/invoices")]
[Authorize]
public class InvoicesController : ControllerBase
{
    private readonly IInvoiceService _invoiceService;

    public InvoicesController(IInvoiceService invoiceService)
    {
        _invoiceService = invoiceService;
    }

    [HttpPost("generate")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Generate([FromBody] GenerateInvoiceRequest request)
    {
        var result = await _invoiceService.GenerateMonthlyInvoiceAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("generate-batch")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> GenerateBatch([FromBody] BatchGenerateInvoiceRequest request)
    {
        var result = await _invoiceService.GenerateBatchInvoicesAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateInvoiceRequest request)
    {
        var result = await _invoiceService.UpdateInvoiceAsync(id, request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Delete(long id)
    {
        var result = await _invoiceService.DeleteInvoiceAsync(id);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? month, [FromQuery] int? year, [FromQuery] string? status)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

        var result = await _invoiceService.GetInvoicesAsync(userId > 0 ? userId : null, role, month, year, status);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

        var result = await _invoiceService.GetInvoiceByIdAsync(id, userId > 0 ? userId : null, role);
        return StatusCode(result.StatusCode, result);
    }
}