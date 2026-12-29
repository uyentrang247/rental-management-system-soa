using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Services;
using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace RentalManagement.Services.Billing.Controllers;

[ApiController]
[Route("api/payments")]
[Authorize(Roles = "ADMIN,LANDLORD,TENANT")]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _paymentService;
    private readonly IInvoiceService _invoiceService;
    private readonly IConfiguration _configuration;

    public PaymentsController(IPaymentService paymentService, IInvoiceService invoiceService, IConfiguration configuration)
    {
        _paymentService = paymentService;
        _invoiceService = invoiceService;
        _configuration = configuration;
    }

    [HttpPost]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> Create(
        [FromBody] CreatePaymentRequest request,
        [FromHeader(Name = "IdempotencyKey")] string? idempotencyKey = null)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var invoice = await _invoiceService.GetInvoiceByIdAsync(request.InvoiceId, userId > 0 ? userId : null,
            User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
        if (!invoice.Success) return StatusCode(invoice.StatusCode, invoice);

        var result = await _paymentService.ProcessPaymentAsync(request, idempotencyKey ?? string.Empty, userId > 0 ? userId : null);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Webhook nhận biến động số dư từ ngân hàng / SePay / PayOS (xác thực qua X-Webhook-Secret).
    /// </summary>
    [HttpPost("webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> Webhook(
        [FromBody] VietQrWebhookRequest request,
        [FromHeader(Name = "X-Webhook-Secret")] string? webhookSecret = null)
    {
        if (!_configuration.GetValue<bool>("Payments:EnableExternalWebhook")) return NotFound();
        var expectedSecret = _configuration["Webhook:Secret"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expectedSecret) || !SecretsMatch(webhookSecret, expectedSecret))
        {
            return Unauthorized(ApiResponse<object>.Fail("X-Webhook-Secret không hợp lệ hoặc bị thiếu.", 401));
        }

        var result = await _paymentService.ProcessVietQrWebhookAsync(request, actorUserId: null);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Webhook nhận biến động số dư thật trực tiếp từ SePay (xác thực header Authorization: Apikey &lt;Secret&gt;).
    /// </summary>
    [HttpPost("webhook/sepay")]
    [AllowAnonymous]
    public async Task<IActionResult> SePayWebhook(
        [FromBody] SePayWebhookRequest request,
        [FromHeader(Name = "Authorization")] string? authorization = null,
        [FromHeader(Name = "X-Webhook-Secret")] string? webhookSecret = null)
    {
        if (!_configuration.GetValue<bool>("Payments:EnableExternalWebhook")) return NotFound();

        var expectedSecret = _configuration["Webhook:Secret"] ?? string.Empty;
        var providedSecret = ExtractSePayApiKey(authorization) ?? webhookSecret;
        if (string.IsNullOrWhiteSpace(expectedSecret) || !SecretsMatch(providedSecret, expectedSecret))
        {
            return Unauthorized(ApiResponse<object>.Fail("API Key SePay không hợp lệ hoặc bị thiếu.", 401));
        }

        var result = await _paymentService.ProcessSePayWebhookAsync(request);
        // Với hóa đơn đã thanh toán đủ hoặc bỏ qua giao dịch cá nhân, luôn trả 200 để SePay không retry vô hạn
        if (result.StatusCode is 200 or 400 or 404 or 409)
            return Ok(new { success = true, message = result.Message, data = result.Data });

        return StatusCode(result.StatusCode, result);
    }

    /// <summary>
    /// Nút mô phỏng ngân hàng báo có trên giao diện Chủ trọ / Admin (CẤM TENANT tự gạch nợ).
    /// </summary>
    [HttpPost("simulate-webhook")]
    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    public async Task<IActionResult> SimulateWebhook([FromBody] SimulateWebhookRequest request)
    {
        if (!_configuration.GetValue<bool>("Payments:EnableDemoWebhook")) return NotFound();
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

        var invoiceRes = await _invoiceService.GetInvoiceByIdAsync(request.InvoiceId, userId > 0 ? userId : null, role);
        if (!invoiceRes.Success || invoiceRes.Data == null)
            return StatusCode(invoiceRes.StatusCode, invoiceRes);

        var inv = invoiceRes.Data;
        var amount = request.Amount ?? inv.RemainingAmount;
        if (amount <= 0)
            return BadRequest(ApiResponse<object>.Fail("Hóa đơn này đã thanh toán đủ.", 400));

        var txId = string.IsNullOrWhiteSpace(request.TransactionId)
            ? $"SIM-{inv.InvoiceCode}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}"
            : request.TransactionId.Trim();

        var webhookReq = new VietQrWebhookRequest
        {
            TransactionId = txId,
            BankReference = txId,
            TransferredAt = DateTime.UtcNow,
            InvoiceCode = inv.InvoiceCode,
            Amount = amount,
            Description = $"Thanh toan {inv.InvoiceCode} (Mo phong bao co)"
        };

        var result = await _paymentService.ProcessVietQrWebhookAsync(webhookReq, userId > 0 ? userId : null);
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

    private static string? ExtractSePayApiKey(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader)) return null;
        var trimmed = authorizationHeader.Trim();
        const string apiKeyPrefix = "Apikey ";
        if (trimmed.StartsWith(apiKeyPrefix, StringComparison.OrdinalIgnoreCase))
            return trimmed[apiKeyPrefix.Length..].Trim();
        const string bearerPrefix = "Bearer ";
        if (trimmed.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
            return trimmed[bearerPrefix.Length..].Trim();
        return trimmed;
    }

    private static bool SecretsMatch(string? provided, string expected)
    {
        if (string.IsNullOrEmpty(provided)) return false;
        var a = Encoding.UTF8.GetBytes(provided.Trim());
        var b = Encoding.UTF8.GetBytes(expected.Trim());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
