using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Services;

public interface IBillingReminderService
{
    Task<ApiResponse<InvoiceReminderLogDto>> SendReminderAsync(long invoiceId, SendInvoiceReminderRequest? request, long? currentUserId, string role);
    Task<ApiResponse<List<InvoiceReminderLogDto>>> GetReminderLogsAsync(long? currentUserId, string role);
}

public class BillingReminderService : IBillingReminderService
{
    private readonly BillingDbContext _db;
    private readonly IInvoiceService _invoiceService;
    private readonly IExternalServiceClient _externalClient;
    private readonly IConfiguration _config;
    private readonly ILogger<BillingReminderService> _logger;

    public BillingReminderService(
        BillingDbContext db,
        IInvoiceService invoiceService,
        IExternalServiceClient externalClient,
        IConfiguration config,
        ILogger<BillingReminderService> logger)
    {
        _db = db;
        _invoiceService = invoiceService;
        _externalClient = externalClient;
        _config = config;
        _logger = logger;
    }

    public async Task<ApiResponse<InvoiceReminderLogDto>> SendReminderAsync(
        long invoiceId,
        SendInvoiceReminderRequest? request,
        long? currentUserId,
        string role)
    {
        // Kiểm tra tồn tại + quyền sở hữu hóa đơn (chặn Chủ trọ B nhắc nợ hóa đơn Chủ trọ A)
        var invoiceRes = await _invoiceService.GetInvoiceByIdAsync(invoiceId, currentUserId, role);
        if (!invoiceRes.Success || invoiceRes.Data == null)
            return ApiResponse<InvoiceReminderLogDto>.Fail(invoiceRes.Message, invoiceRes.StatusCode);

        var inv = invoiceRes.Data;
        if (inv.Status == InvoiceStatuses.Paid || inv.RemainingAmount <= 0)
            return ApiResponse<InvoiceReminderLogDto>.Fail("Hóa đơn này đã thanh toán đủ, không cần gửi nhắc nợ.", 400);

        var contractEmail = await _externalClient.GetTenantEmailByContractAsync(inv.ContractId);
        var suppliedEmail = request?.RecipientEmail?.Trim();
        var alternate = string.Equals(request?.RecipientMode, "OTHER", StringComparison.OrdinalIgnoreCase);
        if (request?.RecipientMode is not (null or "CONTRACT" or "OTHER"))
            return ApiResponse<InvoiceReminderLogDto>.Fail("Cách chọn email người nhận không hợp lệ.", 400);
        if (!alternate && !string.IsNullOrWhiteSpace(suppliedEmail))
            return ApiResponse<InvoiceReminderLogDto>.Fail("Hãy chọn 'Nhập email khác' trước khi thay đổi người nhận.", 400);
        var recipientEmail = alternate ? suppliedEmail : contractEmail?.Trim();

        if (string.IsNullOrWhiteSpace(recipientEmail))
            return ApiResponse<InvoiceReminderLogDto>.Fail(alternate
                ? "Vui lòng nhập email người nhận khác."
                : "Hợp đồng chưa có email khách thuê. Hãy chọn 'Nhập email khác' và nhập địa chỉ nhận thư.", 400);
        if (!MailAddress.TryCreate(recipientEmail, out var parsedEmail) || parsedEmail.Address != recipientEmail)
            return ApiResponse<InvoiceReminderLogDto>.Fail("Email người nhận không hợp lệ.", 400);

        var isOverdue = DateTime.UtcNow > inv.DueDate;
        var subject = isOverdue
            ? $"[QUÁ HẠN] Nhắc thanh toán hóa đơn {inv.InvoiceCode} - Phòng {inv.RoomCode}"
            : $"[Nhắc thanh toán] Hóa đơn kỳ {inv.BillingMonth}/{inv.BillingYear} ({inv.InvoiceCode}) - Phòng {inv.RoomCode}";

        var htmlBody = BuildReminderHtml(inv, request?.CustomNote, isOverdue);

        var log = new InvoiceReminderLog
        {
            InvoiceId = inv.Id,
            InvoiceCode = inv.InvoiceCode,
            LandlordId = inv.LandlordId > 0 ? inv.LandlordId : (currentUserId ?? 0),
            RecipientName = inv.TenantName,
            RecipientEmail = recipientEmail,
            RemainingAmount = inv.RemainingAmount,
            Subject = subject,
            Content = htmlBody,
            SentAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };

        var smtpHost = _config["Smtp:Host"];
        var smtpFrom = _config["Smtp:From"];
        var smtpPort = int.TryParse(_config["Smtp:Port"], out var p) ? p : 587;
        var smtpUser = _config["Smtp:User"];
        var smtpPass = _config["Smtp:Password"];

        string message;
        if (!string.IsNullOrWhiteSpace(smtpHost) && !string.IsNullOrWhiteSpace(smtpFrom))
        {
            try
            {
                using var client = new SmtpClient(smtpHost, smtpPort)
                {
                    EnableSsl = true,
                    Credentials = string.IsNullOrWhiteSpace(smtpUser)
                        ? CredentialCache.DefaultNetworkCredentials
                        : new NetworkCredential(smtpUser, smtpPass)
                };
                using var mail = new MailMessage(smtpFrom, recipientEmail, subject, htmlBody)
                {
                    IsBodyHtml = true
                };
                await client.SendMailAsync(mail);

                log.DeliveryMode = "SMTP";
                log.Status = "SENT";
                message = $"Đã gửi email nhắc nợ kèm VietQR tới {recipientEmail}.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gửi SMTP nhắc nợ hóa đơn {InvoiceCode} tới {Email} thất bại.", inv.InvoiceCode, recipientEmail);
                log.DeliveryMode = "SMTP";
                log.Status = "FAILED";
                _db.InvoiceReminderLogs.Add(log);
                await _db.SaveChangesAsync();
                return ApiResponse<InvoiceReminderLogDto>.Fail($"Gửi email SMTP thất bại ({ex.Message}). Đã lưu nhật ký lỗi.", 502);
            }
        }
        else
        {
            // Fallback khi chạy trên máy chưa cấu hình SMTP (VD: unit test hoặc máy teammate)
            log.DeliveryMode = "OUTBOX_LOG";
            log.Status = "DRAFT";
            message = $"Đã tạo thông báo nhắc nợ gửi tới {recipientEmail} (lưu Nhật ký vì chưa cấu hình SMTP).";
        }

        _db.InvoiceReminderLogs.Add(log);
        await _db.SaveChangesAsync();

        return ApiResponse<InvoiceReminderLogDto>.Ok(MapToDto(log), message);
    }

    public async Task<ApiResponse<List<InvoiceReminderLogDto>>> GetReminderLogsAsync(long? currentUserId, string role)
    {
        var query = _db.InvoiceReminderLogs.AsNoTracking().Where(r => !r.IsDeleted);

        if (role == UserRoles.Landlord && currentUserId.HasValue)
            query = query.Where(r => r.LandlordId == currentUserId.Value);

        var logs = await query
            .OrderByDescending(r => r.SentAt)
            .Take(50)
            .ToListAsync();

        return ApiResponse<List<InvoiceReminderLogDto>>.Ok(logs.Select(MapToDto).ToList());
    }

    private static string BuildReminderHtml(InvoiceDto inv, string? customNote, bool isOverdue)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        var noteHtml = !string.IsNullOrWhiteSpace(customNote)
            ? $"<p><strong>Lời nhắn từ chủ trọ:</strong> {E(customNote.Trim())}</p>"
            : string.Empty;

        var maintRow = inv.MaintenanceCharge > 0
            ? $"<tr><td style='padding:6px;border:1px solid #ddd;'>Phí sửa chữa / bồi thường</td><td style='padding:6px;border:1px solid #ddd;text-align:right;'>{inv.MaintenanceCharge:N0} đ</td></tr>"
            : string.Empty;

        var qrHtml = !string.IsNullOrWhiteSpace(inv.VietQrImageUrl)
            ? $"<div style='text-align:center;margin:16px 0;'><img src='{E(inv.VietQrImageUrl)}' alt='VietQR' style='max-width:260px;border:1px solid #ccc;border-radius:8px;padding:6px;' /></div>"
            : string.Empty;

        return $"""
            <div style="font-family:Arial,sans-serif;max-width:600px;margin:auto;color:#222;line-height:1.5;">
                <h2 style="color:{(isOverdue ? "#c62828" : "#087766")};margin-bottom:8px;">
                    {(isOverdue ? "Thông báo hóa đơn quá hạn thanh toán" : "Thông báo thanh toán hóa đơn phòng trọ")}
                </h2>
                <p>Xin chào <strong>{E(inv.TenantName)}</strong>,</p>
                <p>Hóa đơn <strong>{E(inv.InvoiceCode)}</strong> của phòng <strong>{E(inv.RoomCode)}</strong> (kỳ {inv.BillingMonth}/{inv.BillingYear}) hiện còn số tiền cần thanh toán là <strong style="color:#c62828;">{inv.RemainingAmount:N0} đ</strong> (hạn thanh toán: <strong>{inv.DueDate.ToLocalTime():dd/MM/yyyy}</strong>).</p>
                {noteHtml}
                <table style="width:100%;border-collapse:collapse;margin:12px 0;font-size:14px;">
                    <tr><td style="padding:6px;border:1px solid #ddd;">Tiền phòng</td><td style="padding:6px;border:1px solid #ddd;text-align:right;">{inv.RoomCharge:N0} đ</td></tr>
                    <tr><td style="padding:6px;border:1px solid #ddd;">Tiền điện</td><td style="padding:6px;border:1px solid #ddd;text-align:right;">{inv.ElectricityCharge:N0} đ</td></tr>
                    <tr><td style="padding:6px;border:1px solid #ddd;">Tiền nước</td><td style="padding:6px;border:1px solid #ddd;text-align:right;">{inv.WaterCharge:N0} đ</td></tr>
                    <tr><td style="padding:6px;border:1px solid #ddd;">Phí dịch vụ</td><td style="padding:6px;border:1px solid #ddd;text-align:right;">{inv.ServiceCharge:N0} đ</td></tr>
                    {maintRow}
                    <tr style="background:#f5f5f5;font-weight:bold;"><td style="padding:6px;border:1px solid #ddd;">Còn phải thanh toán</td><td style="padding:6px;border:1px solid #ddd;text-align:right;color:#c62828;">{inv.RemainingAmount:N0} đ</td></tr>
                </table>
                <p style="margin-bottom:4px;"><strong>Thông tin chuyển khoản VietQR Napas247:</strong></p>
                <ul style="margin-top:4px;">
                    <li>Ngân hàng: <strong>{E(inv.BankId)}</strong></li>
                    <li>Số tài khoản: <strong>{E(inv.BankAccountNo)}</strong></li>
                    <li>Chủ tài khoản: <strong>{E(inv.BankAccountName)}</strong></li>
                    <li>Nội dung chuyển khoản: <strong>Thanh toan {E(inv.InvoiceCode)}</strong></li>
                </ul>
                {qrHtml}
                <p style="font-size:12px;color:#666;">Cảm ơn bạn đã thanh toán đúng hạn!</p>
            </div>
            """;
    }

    private static InvoiceReminderLogDto MapToDto(InvoiceReminderLog r) => new()
    {
        Id = r.Id,
        InvoiceId = r.InvoiceId,
        InvoiceCode = r.InvoiceCode,
        LandlordId = r.LandlordId,
        RecipientName = r.RecipientName,
        RecipientEmail = r.RecipientEmail,
        RemainingAmount = r.RemainingAmount,
        Subject = r.Subject,
        DeliveryMode = r.DeliveryMode,
        Status = r.Status,
        SentAt = r.SentAt
    };
}
