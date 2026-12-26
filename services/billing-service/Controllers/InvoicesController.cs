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
    private readonly IBillingReminderService? _reminderService;
    private readonly IPaymentService? _paymentService;

    public InvoicesController(IInvoiceService invoiceService, IBillingReminderService? reminderService = null, IPaymentService? paymentService = null)
    {
        _invoiceService = invoiceService;
        _reminderService = reminderService;
        _paymentService = paymentService;
    }

    private (long? UserId, string Role) GetActor()
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        return (userId > 0 ? userId : null, role);
    }

    [HttpPost("generate")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Generate([FromBody] GenerateInvoiceRequest request)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.GenerateMonthlyInvoiceAsync(request, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("batch-preview")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> GetBatchPreview([FromQuery] int month, [FromQuery] int year, [FromQuery] long? branchId = null)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.GetBatchPreviewAsync(month, year, userId, role, branchId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("generate-batch")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> GenerateBatch([FromBody] BatchGenerateInvoiceRequest request)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.GenerateBatchInvoicesAsync(request, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{id:long}")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateInvoiceRequest request)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.UpdateInvoiceAsync(id, request, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:long}")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Delete(long id)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.DeleteInvoiceAsync(id, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{id:long}/remind")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> SendReminder(long id, [FromBody] SendInvoiceReminderRequest? request = null)
    {
        if (_reminderService == null)
            return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ gửi nhắc nợ chưa sẵn sàng.", 503));

        var (userId, role) = GetActor();
        var result = await _reminderService.SendReminderAsync(id, request, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("reminder-logs")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> GetReminderLogs()
    {
        if (_reminderService == null)
            return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ gửi nhắc nợ chưa sẵn sàng.", 503));

        var (userId, role) = GetActor();
        var result = await _reminderService.GetReminderLogsAsync(userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? month, [FromQuery] int? year, [FromQuery] string? status, [FromQuery] long? roomId)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.GetInvoicesAsync(userId, role, month, year, status, roomId);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var (userId, role) = GetActor();
        var result = await _invoiceService.GetInvoiceByIdAsync(id, userId, role);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{id:long}/payment-status")]
    public async Task<IActionResult> GetPaymentStatus(long id)
    {
        var (userId, role) = GetActor();
        var invoiceRes = await _invoiceService.GetInvoiceByIdAsync(id, userId, role);
        if (!invoiceRes.Success || invoiceRes.Data == null)
            return StatusCode(invoiceRes.StatusCode, invoiceRes);

        var inv = invoiceRes.Data;
        PaymentDto? latest = null;
        if (_paymentService != null)
        {
            var paymentsRes = await _paymentService.GetPaymentsByInvoiceAsync(id);
            latest = paymentsRes.Success ? paymentsRes.Data?.FirstOrDefault() : null;
        }

        return Ok(ApiResponse<InvoicePaymentStatusDto>.Ok(new InvoicePaymentStatusDto
        {
            InvoiceId = inv.Id,
            InvoiceCode = inv.InvoiceCode,
            Status = inv.Status,
            TotalAmount = inv.TotalAmount,
            PaidAmount = inv.PaidAmount,
            RemainingAmount = inv.RemainingAmount,
            PaidAt = inv.PaidAt,
            VietQrImageUrl = inv.VietQrImageUrl,
            BankId = inv.BankId,
            BankAccountNo = inv.BankAccountNo,
            BankAccountName = inv.BankAccountName,
            LatestPayment = latest
        }));
    }
}