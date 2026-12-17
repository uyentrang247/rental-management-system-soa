using System;
using RentalManagement.Common;

namespace RentalManagement.Services.Billing.Models.Entities;

public class InvoiceReminderLog : BaseEntity
{
    public long InvoiceId { get; set; }
    public string InvoiceCode { get; set; } = string.Empty;
    public long LandlordId { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public decimal RemainingAmount { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string DeliveryMode { get; set; } = "OUTBOX_LOG";
    public string Status { get; set; } = "SENT";
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
}