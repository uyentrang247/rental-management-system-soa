using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using System;

namespace RentalManagement.Services.Billing.Models.Entities;

public class Payment : BaseEntity
{
    public long InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }

    public decimal Amount { get; set; }
    public string PaymentMethod { get; set; } = PaymentMethods.VietQr;
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;

    public long? RecordedByUserId { get; set; }
    public string? Notes { get; set; }
    public string? BankTransactionReference { get; set; }
    public DateTime? BankTransferredAt { get; set; }
}
