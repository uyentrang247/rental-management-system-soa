using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RentalManagement.Services.Billing.Services;

public interface IPaymentService
{
    Task<ApiResponse<PaymentDto>> ProcessPaymentAsync(CreatePaymentRequest request, string idempotencyKey, long? recordedByUserId, bool verifiedWebhook = false);
    Task<ApiResponse<PaymentDto>> ProcessVietQrWebhookAsync(VietQrWebhookRequest request, long? actorUserId = null);
    Task<ApiResponse<PaymentDto>> ProcessSePayWebhookAsync(SePayWebhookRequest request);
    Task<ApiResponse<List<PaymentDto>>> GetPaymentsByInvoiceAsync(long invoiceId);
}

public class PaymentService : IPaymentService
{
    // Chấp nhận cả INV-202701-001, INV202701001, INV 202701 001 (do nhiều ngân hàng VN tự xóa dấu '-')
    private static readonly Regex InvoiceCodeRegex = new(@"INV[-\s]?(\d{6})[-\s]?(\d{3})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly BillingDbContext _db;

    public PaymentService(BillingDbContext db)
    {
        _db = db;
    }

    public async Task<ApiResponse<PaymentDto>> ProcessPaymentAsync(CreatePaymentRequest request, string idempotencyKey, long? recordedByUserId, bool verifiedWebhook = false)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return ApiResponse<PaymentDto>.Fail("Thiếu header IdempotencyKey để đảm bảo an toàn giao dịch.", 400);

        if (request.Amount <= 0)
            return ApiResponse<PaymentDto>.Fail("Số tiền thanh toán phải lớn hơn 0.", 400);

        var method = request.PaymentMethod?.Trim().ToUpperInvariant();
        if (method is not (PaymentMethods.Cash or PaymentMethods.VietQr))
            return ApiResponse<PaymentDto>.Fail("Phương thức thanh toán không hợp lệ.", 400);

        var key = idempotencyKey.Trim();
        if (key.Length > 200)
            return ApiResponse<PaymentDto>.Fail("IdempotencyKey quá dài.", 400);

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        var bankReference = string.IsNullOrWhiteSpace(request.BankTransactionReference)
            ? null : request.BankTransactionReference.Trim().ToUpperInvariant();
        if (bankReference is { Length: > 150 })
            return ApiResponse<PaymentDto>.Fail("Mã giao dịch ngân hàng quá dài.", 400);

        // Chống thanh toán trùng lặp bằng IdempotencyKey (AC-05)
        var existingPayment = await _db.Payments
            .Include(p => p.Invoice)
            .FirstOrDefaultAsync(p => p.IdempotencyKey == key);

        ApiResponse<PaymentDto> Replay(Payment paymentRecord)
        {
            var sameWebhook = verifiedWebhook && !paymentRecord.IsDeleted && paymentRecord.Invoice is not null &&
                !paymentRecord.Invoice.IsDeleted && paymentRecord.InvoiceId == request.InvoiceId;

            if (!sameWebhook && (paymentRecord.IsDeleted || paymentRecord.Invoice is null || paymentRecord.Invoice.IsDeleted ||
                paymentRecord.RecordedByUserId != recordedByUserId || paymentRecord.InvoiceId != request.InvoiceId ||
                paymentRecord.Amount != request.Amount || paymentRecord.PaymentMethod.Trim().ToUpperInvariant() != method ||
                (string.IsNullOrWhiteSpace(paymentRecord.Notes) ? null : paymentRecord.Notes.Trim()) != notes ||
                paymentRecord.BankTransactionReference != bankReference || paymentRecord.BankTransferredAt != request.BankTransferredAt))
                return ApiResponse<PaymentDto>.Fail("IdempotencyKey đã được dùng cho một yêu cầu khác.", 409);

            var inv = paymentRecord.Invoice!;
            return ApiResponse<PaymentDto>.Ok(new PaymentDto
            {
                Id = paymentRecord.Id,
                InvoiceId = paymentRecord.InvoiceId,
                InvoiceCode = inv.InvoiceCode,
                Amount = paymentRecord.Amount,
                PaymentMethod = paymentRecord.PaymentMethod,
                IdempotencyKey = paymentRecord.IdempotencyKey,
                PaidAt = paymentRecord.PaidAt,
                Notes = paymentRecord.Notes,
                BankTransactionReference = paymentRecord.BankTransactionReference,
                BankTransferredAt = paymentRecord.BankTransferredAt,
                RecordedByUserId = paymentRecord.RecordedByUserId,
                InvoiceStatus = inv.Status,
                RemainingBalance = Math.Max(0, inv.TotalAmount - inv.PaidAmount)
            }, "Giao dịch đã được ghi nhận trước đó (Idempotent).");
        }

        if (existingPayment is not null) return Replay(existingPayment);

        if (!verifiedWebhook && recordedByUserId is not null && method == PaymentMethods.VietQr &&
            (bankReference is null || request.BankTransferredAt is null))
            return ApiResponse<PaymentDto>.Fail("Chuyển khoản cần mã giao dịch và thời gian giao dịch sau khi đã kiểm tra tài khoản ngân hàng.", 400);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var concurrentReceipt = await _db.Payments.Include(p => p.Invoice).FirstOrDefaultAsync(p => p.IdempotencyKey == key);
            if (concurrentReceipt is not null) return Replay(concurrentReceipt);

            if (bankReference is not null && await _db.Payments.AnyAsync(p => p.BankTransactionReference == bankReference))
                return ApiResponse<PaymentDto>.Fail("Mã giao dịch ngân hàng đã được ghi nhận cho hóa đơn khác.", 409);

            var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == request.InvoiceId && !i.IsDeleted);
            if (invoice == null)
                return ApiResponse<PaymentDto>.Fail("Không tìm thấy hóa đơn.", 404);

            if (invoice.Status == InvoiceStatuses.Paid)
                return ApiResponse<PaymentDto>.Fail("Hóa đơn này đã thanh toán đủ và đã khóa.", 400);

            var remaining = invoice.TotalAmount - invoice.PaidAmount;
            var appliedAmount = request.Amount;
            var effectiveNotes = notes;
            if (request.Amount > remaining)
            {
                if (!verifiedWebhook)
                    return ApiResponse<PaymentDto>.Fail($"Số tiền thu ({request.Amount:N0}đ) vượt quá số nợ còn lại ({remaining:N0}đ).", 400);

                // Với webhook ngân hàng thật: không đánh rơi giao dịch khi khách chuyển thừa; chốt đủ hóa đơn và ghi rõ phần thừa để chủ trọ đối soát
                var excess = request.Amount - remaining;
                appliedAmount = remaining;
                var excessNote = $"Thực nhận ngân hàng {request.Amount:N0}đ (chuyển thừa {excess:N0}đ — cần hoàn lại/cấn trừ)";
                effectiveNotes = string.IsNullOrWhiteSpace(effectiveNotes) ? excessNote : $"{effectiveNotes} | {excessNote}";
            }

            var effectivePaidAt = verifiedWebhook && request.BankTransferredAt.HasValue
                ? NormalizeToUtc(request.BankTransferredAt.Value)
                : DateTime.UtcNow;

            var payment = new Payment
            {
                InvoiceId = invoice.Id,
                Amount = appliedAmount,
                PaymentMethod = method,
                IdempotencyKey = key,
                PaidAt = effectivePaidAt,
                RecordedByUserId = recordedByUserId,
                Notes = effectiveNotes,
                BankTransactionReference = bankReference,
                BankTransferredAt = request.BankTransferredAt.HasValue ? NormalizeToUtc(request.BankTransferredAt.Value) : null,
                CreatedAt = DateTime.UtcNow
            };

            _db.Payments.Add(payment);

            invoice.PaidAmount += appliedAmount;
            invoice.UpdatedAt = DateTime.UtcNow;

            if (invoice.PaidAmount >= invoice.TotalAmount)
            {
                invoice.Status = InvoiceStatuses.Paid;
                invoice.PaidAt = effectivePaidAt;
            }
            else
            {
                invoice.Status = InvoiceStatuses.PartiallyPaid;
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return ApiResponse<PaymentDto>.Ok(new PaymentDto
            {
                Id = payment.Id,
                InvoiceId = invoice.Id,
                InvoiceCode = invoice.InvoiceCode,
                Amount = payment.Amount,
                PaymentMethod = payment.PaymentMethod,
                IdempotencyKey = payment.IdempotencyKey,
                PaidAt = payment.PaidAt,
                Notes = payment.Notes,
                BankTransactionReference = payment.BankTransactionReference,
                BankTransferredAt = payment.BankTransferredAt,
                RecordedByUserId = payment.RecordedByUserId,
                InvoiceStatus = invoice.Status,
                RemainingBalance = Math.Max(0, invoice.TotalAmount - invoice.PaidAmount)
            }, "Ghi nhận thanh toán thành công.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            var receipt = await _db.Payments.Include(p => p.Invoice).FirstOrDefaultAsync(p => p.IdempotencyKey == key);
            return receipt is not null ? Replay(receipt) : ApiResponse<PaymentDto>.Fail("Giao dịch xung đột. Vui lòng kiểm tra lại hóa đơn.", 409);
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            return ApiResponse<PaymentDto>.Fail("Chưa thể ghi nhận thanh toán. Vui lòng thử lại với cùng IdempotencyKey.", 503);
        }
    }

    public async Task<ApiResponse<PaymentDto>> ProcessVietQrWebhookAsync(VietQrWebhookRequest request, long? actorUserId = null)
    {
        if (string.IsNullOrWhiteSpace(request.TransactionId))
            return ApiResponse<PaymentDto>.Fail("Thiếu mã giao dịch ngân hàng (TransactionId).", 400);

        var invoiceCode = TryExtractInvoiceCode(request.InvoiceCode)
            ?? TryExtractInvoiceCode(request.Description);

        if (string.IsNullOrWhiteSpace(invoiceCode))
            return ApiResponse<PaymentDto>.Fail("Không tìm thấy mã hóa đơn (định dạng INV-YYYYMM-NNN) trong nội dung chuyển khoản.", 400);

        var invoice = await _db.Invoices
            .AsNoTracking()
            .FirstOrDefaultAsync(i => !i.IsDeleted && i.InvoiceCode == invoiceCode);

        if (invoice == null)
            return ApiResponse<PaymentDto>.Fail($"Không tìm thấy hóa đơn có mã {invoiceCode}.", 404);

        var txId = request.TransactionId.Trim();
        var idempotencyKey = $"webhook-{txId}";
        var bankRef = !string.IsNullOrWhiteSpace(request.BankReference) ? request.BankReference.Trim() : txId;
        var transferredAt = request.TransferredAt ?? DateTime.UtcNow;

        var paymentReq = new CreatePaymentRequest
        {
            InvoiceId = invoice.Id,
            Amount = request.Amount,
            PaymentMethod = PaymentMethods.VietQr,
            BankTransactionReference = bankRef,
            BankTransferredAt = transferredAt,
            Notes = string.IsNullOrWhiteSpace(request.Description)
                ? $"Webhook VietQR ({txId})"
                : $"Webhook VietQR ({txId}): {request.Description.Trim()}"
        };

        return await ProcessPaymentAsync(paymentReq, idempotencyKey, actorUserId, verifiedWebhook: true);
    }

    public async Task<ApiResponse<PaymentDto>> ProcessSePayWebhookAsync(SePayWebhookRequest request)
    {
        if (request == null)
            return ApiResponse<PaymentDto>.Fail("Payload SePay trống.", 400);

        // Chỉ xử lý giao dịch tiền VÀO; bỏ qua giao dịch tiền ra với HTTP 200 để SePay không retry
        if (!string.Equals(request.TransferType, "in", StringComparison.OrdinalIgnoreCase) || request.TransferAmount <= 0)
            return ApiResponse<PaymentDto>.Ok(null, "Bỏ qua giao dịch không phải tiền vào.");

        var invoiceCode = TryExtractInvoiceCode(request.Code)
            ?? TryExtractInvoiceCode(request.Content)
            ?? TryExtractInvoiceCode(request.Description);

        if (string.IsNullOrWhiteSpace(invoiceCode))
            return ApiResponse<PaymentDto>.Ok(null, "Giao dịch cá nhân không chứa mã hóa đơn phòng trọ — đã bỏ qua.");

        var invoice = await _db.Invoices
            .AsNoTracking()
            .FirstOrDefaultAsync(i => !i.IsDeleted && i.InvoiceCode == invoiceCode);

        if (invoice == null)
            return ApiResponse<PaymentDto>.Ok(null, $"Không tìm thấy hóa đơn {invoiceCode} trong hệ thống — đã bỏ qua.");

        // Nếu chủ trọ đã cấu hình STK riêng và SePay gửi kèm STK nhận, đối chiếu khớp (tài khoản chính hoặc subAccount)
        if (invoice.LandlordId > 0 && (!string.IsNullOrWhiteSpace(request.AccountNumber) || !string.IsNullOrWhiteSpace(request.SubAccount)))
        {
            var landlordBank = await _db.LandlordBankAccounts.AsNoTracking()
                .FirstOrDefaultAsync(b => !b.IsDeleted && b.LandlordId == invoice.LandlordId);
            if (landlordBank != null && !string.IsNullOrWhiteSpace(landlordBank.AccountNo))
            {
                var expectedAcc = NormalizeAccountNo(landlordBank.AccountNo);
                var mainAcc = NormalizeAccountNo(request.AccountNumber);
                var subAcc = NormalizeAccountNo(request.SubAccount);
                if (!string.IsNullOrEmpty(expectedAcc) && expectedAcc != mainAcc && expectedAcc != subAcc)
                    return ApiResponse<PaymentDto>.Ok(null, $"Bỏ qua vì STK nhận ({request.AccountNumber}) không khớp STK chủ trọ của hóa đơn {invoiceCode}.");
            }
        }

        var sepayTxId = request.Id > 0
            ? $"SEPAY-{request.Id}"
            : (!string.IsNullOrWhiteSpace(request.ReferenceCode) ? $"SEPAY-{request.ReferenceCode.Trim()}" : $"SEPAY-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");

        var bankRef = !string.IsNullOrWhiteSpace(request.ReferenceCode)
            ? request.ReferenceCode.Trim()
            : sepayTxId;

        var transferredAtUtc = TryParseBankDateTimeToUtc(request.TransactionDate) ?? DateTime.UtcNow;
        var gatewayLabel = string.IsNullOrWhiteSpace(request.Gateway) ? "VietQR" : request.Gateway.Trim();
        var rawContent = !string.IsNullOrWhiteSpace(request.Content) ? request.Content.Trim() : request.Description?.Trim();

        var paymentReq = new CreatePaymentRequest
        {
            InvoiceId = invoice.Id,
            Amount = request.TransferAmount,
            PaymentMethod = PaymentMethods.VietQr,
            BankTransactionReference = bankRef,
            BankTransferredAt = transferredAtUtc,
            Notes = string.IsNullOrWhiteSpace(rawContent)
                ? $"SePay ({gatewayLabel})"
                : $"SePay ({gatewayLabel}): {rawContent}"
        };

        return await ProcessPaymentAsync(paymentReq, $"sepay-{sepayTxId}", recordedByUserId: null, verifiedWebhook: true);
    }

    private static string? TryExtractInvoiceCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = InvoiceCodeRegex.Match(text);
        if (!match.Success) return null;
        return $"INV-{match.Groups[1].Value}-{match.Groups[2].Value}".ToUpperInvariant();
    }

    private static string NormalizeAccountNo(string? accountNo) =>
        string.IsNullOrWhiteSpace(accountNo) ? string.Empty : Regex.Replace(accountNo.Trim(), @"\s+", "").ToUpperInvariant();

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static DateTime? TryParseBankDateTimeToUtc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();

        // Nếu chuỗi có sẵn múi giờ (Z hoặc +07:00)
        if ((trimmed.Contains('Z') || trimmed.Contains('+') || trimmed.LastIndexOf('-') > 10) &&
            DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            return dto.UtcDateTime;

        // SePay thường gửi giờ Việt Nam (UTC+7) dạng "yyyy-MM-dd HH:mm:ss"
        var formats = new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm" };
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var vnLocal) ||
            DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out vnLocal))
        {
            return DateTime.SpecifyKind(vnLocal.AddHours(-7), DateTimeKind.Utc);
        }

        return null;
    }

    public async Task<ApiResponse<List<PaymentDto>>> GetPaymentsByInvoiceAsync(long invoiceId)
    {
        var payments = await _db.Payments
            .Include(p => p.Invoice)
            .Where(p => !p.IsDeleted && p.InvoiceId == invoiceId)
            .OrderByDescending(p => p.PaidAt)
            .ToListAsync();

        var dtos = payments.Select(p => new PaymentDto
        {
            Id = p.Id,
            InvoiceId = p.InvoiceId,
            InvoiceCode = p.Invoice?.InvoiceCode ?? "",
            Amount = p.Amount,
            PaymentMethod = p.PaymentMethod,
            IdempotencyKey = p.IdempotencyKey,
            PaidAt = p.PaidAt,
            Notes = p.Notes,
            BankTransactionReference = p.BankTransactionReference,
            BankTransferredAt = p.BankTransferredAt,
            RecordedByUserId = p.RecordedByUserId,
            InvoiceStatus = p.Invoice?.Status ?? "",
            RemainingBalance = p.Invoice != null ? Math.Max(0, p.Invoice.TotalAmount - p.Invoice.PaidAmount) : 0
        }).ToList();

        return ApiResponse<List<PaymentDto>>.Ok(dtos);
    }
}
