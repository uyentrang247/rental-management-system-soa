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
[Route("api/payments")]
[Authorize(Roles = "ADMIN,LANDLORD,TENANT")]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _paymentService;
    private readonly IInvoiceService _invoiceService;

    public PaymentsController(IPaymentService paymentService, IInvoiceService invoiceService)
    {
        _paymentService = paymentService;
        _invoiceService = invoiceService;
    }

    [HttpPost]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Create(
        [FromBody] CreatePaymentRequest request,
        [FromHeader(Name = "IdempotencyKey")] string idempotencyKey)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var invoice = await _invoiceService.GetInvoiceByIdAsync(request.InvoiceId, userId,
            User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
        if (!invoice.Success) return StatusCode(invoice.StatusCode, invoice);
        var result = await _paymentService.ProcessPaymentAsync(request, idempotencyKey, userId > 0 ? userId : null);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("invoice/{invoiceId:long}")]
    public async Task<IActionResult> GetByInvoice(long invoiceId)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId <= 0)
            return Unauthorized();
        var invoice = await _invoiceService.GetInvoiceByIdAsync(invoiceId, userId,
            User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
        if (!invoice.Success) return StatusCode(invoice.StatusCode, invoice);
        var result = await _paymentService.GetPaymentsByInvoiceAsync(invoiceId);
        return StatusCode(result.StatusCode, result);
    }
}
