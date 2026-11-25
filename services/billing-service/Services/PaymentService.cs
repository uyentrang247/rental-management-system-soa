using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RentalManagement.Services.Billing.Services;

public interface IPaymentService
{
    Task<ApiResponse<PaymentDto>> ProcessPaymentAsync(CreatePaymentRequest request, string idempotencyKey, long? recordedByUserId);
    Task<ApiResponse<List<PaymentDto>>> GetPaymentsByInvoiceAsync(long invoiceId);
}

public class PaymentService : IPaymentService
{
    private readonly BillingDbContext _db;

    public PaymentService(BillingDbContext db)
    {
        _db = db;
    }

    public async Task<ApiResponse<PaymentDto>> ProcessPaymentAsync(CreatePaymentRequest request, string idempotencyKey, long? recordedByUserId)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return ApiResponse<PaymentDto>.Fail("Thiếu header IdempotencyKey để đảm bảo an toàn giao dịch.", 400);

        if (request.Amount <= 0)
            return ApiResponse<PaymentDto>.Fail("Số tiền thanh toán phải lớn hơn 0.", 400);

        // Chống thanh toán trùng lặp bằng IdempotencyKey (AC-05)
        var existingPayment = await _db.Payments
            .Include(p => p.Invoice)
            .FirstOrDefaultAsync(p => p.IdempotencyKey == idempotencyKey.Trim());

        if (existingPayment != null)
        {
            var inv = existingPayment.Invoice!;
            return ApiResponse<PaymentDto>.Ok(new PaymentDto
            {
                Id = existingPayment.Id,
                InvoiceId = existingPayment.InvoiceId,
                InvoiceCode = inv.InvoiceCode,
                Amount = existingPayment.Amount,
                PaymentMethod = existingPayment.PaymentMethod,
                IdempotencyKey = existingPayment.IdempotencyKey,
                PaidAt = existingPayment.PaidAt,
                Notes = existingPayment.Notes,
                InvoiceStatus = inv.Status,
                RemainingBalance = Math.Max(0, inv.TotalAmount - inv.PaidAmount)
            }, "Giao dịch đã được ghi nhận trước đó (Idempotent).");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == request.InvoiceId && !i.IsDeleted);
            if (invoice == null)
                return ApiResponse<PaymentDto>.Fail("Không tìm thấy hóa đơn.", 404);

            if (invoice.Status == InvoiceStatuses.Paid)
                return ApiResponse<PaymentDto>.Fail("Hóa đơn này đã thanh toán đủ và đã khóa.", 400);

            var remaining = invoice.TotalAmount - invoice.PaidAmount;
            if (request.Amount > remaining)
                return ApiResponse<PaymentDto>.Fail($"Số tiền thu ({request.Amount:N0}đ) vượt quá số nợ còn lại ({remaining:N0}đ).", 400);

            var payment = new Payment
            {
                InvoiceId = invoice.Id,
                Amount = request.Amount,
                PaymentMethod = request.PaymentMethod.ToUpperInvariant(),
                IdempotencyKey = idempotencyKey.Trim(),
                PaidAt = DateTime.UtcNow,
                RecordedByUserId = recordedByUserId,
                Notes = request.Notes,
                CreatedAt = DateTime.UtcNow
            };

            _db.Payments.Add(payment);

            invoice.PaidAmount += request.Amount;
            invoice.UpdatedAt = DateTime.UtcNow;

            if (invoice.PaidAmount >= invoice.TotalAmount)
            {
                invoice.Status = InvoiceStatuses.Paid;
                invoice.PaidAt = DateTime.UtcNow;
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
                InvoiceStatus = invoice.Status,
                RemainingBalance = Math.Max(0, invoice.TotalAmount - invoice.PaidAmount)
            }, "Ghi nhận thanh toán thành công.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return ApiResponse<PaymentDto>.Fail($"Lỗi xử lý thanh toán: {ex.Message}", 500);
        }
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
            InvoiceStatus = p.Invoice?.Status ?? "",
            RemainingBalance = p.Invoice != null ? Math.Max(0, p.Invoice.TotalAmount - p.Invoice.PaidAmount) : 0
        }).ToList();

        return ApiResponse<List<PaymentDto>>.Ok(dtos);
    }
}