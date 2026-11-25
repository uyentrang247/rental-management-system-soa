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
[Authorize]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _paymentService;

    public PaymentsController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    [HttpPost]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Create(
        [FromBody] CreatePaymentRequest request,
        [FromHeader(Name = "IdempotencyKey")] string idempotencyKey)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var result = await _paymentService.ProcessPaymentAsync(request, idempotencyKey, userId > 0 ? userId : null);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("invoice/{invoiceId:long}")]
    public async Task<IActionResult> GetByInvoice(long invoiceId)
    {
        var result = await _paymentService.GetPaymentsByInvoiceAsync(invoiceId);
        return StatusCode(result.StatusCode, result);
    }
}