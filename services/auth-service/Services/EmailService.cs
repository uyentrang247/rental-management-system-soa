using System;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.Entities;

namespace RentalManagement.Services.Auth.Services;

public record EmailDispatchResult(bool Sent, string DeliveryMode, string Message);

public interface IEmailService
{
    Task<EmailDispatchResult> SendSecurityCodeAsync(string toEmail, string subject, string content);
    Task<EmailDispatchResult> SendAccountCredentialsAsync(
        string? toEmail,
        string fullName,
        string username,
        string role,
        string reason,
        long? relatedUserId = null);
}

public class EmailService : IEmailService
{
    private readonly AuthDbContext _context;
    private readonly IConfiguration _config;
    private readonly ILogger<EmailService> _logger;

    public EmailService(AuthDbContext context, IConfiguration config, ILogger<EmailService> logger)
    {
        _context = context;
        _config = config;
        _logger = logger;
    }

    public async Task<EmailDispatchResult> SendSecurityCodeAsync(string toEmail, string subject, string content)
    {
        var host = _config["Smtp:Host"];
        var from = _config["Smtp:From"];
        var user = _config["Smtp:User"];
        var password = _config["Smtp:Password"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) ||
            string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password))
            return new EmailDispatchResult(false, "NOT_CONFIGURED", "Máy chủ email chưa được cấu hình.");

        try
        {
            var port = int.TryParse(_config["Smtp:Port"], out var p) ? p : 587;
            using var client = new SmtpClient(host, port)
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(user, password)
            };
            using var mail = new MailMessage(from, toEmail, subject, content);
            await client.SendMailAsync(mail);
            return new EmailDispatchResult(true, "SMTP", "Đã gửi email xác thực.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không gửi được email bảo mật tới {Email}.", toEmail);
            return new EmailDispatchResult(false, "SMTP_FAILED", "Không gửi được email xác thực.");
        }
    }

    public async Task<EmailDispatchResult> SendAccountCredentialsAsync(
        string? toEmail,
        string fullName,
        string username,
        string role,
        string reason,
        long? relatedUserId = null)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            return new EmailDispatchResult(false, "SKIPPED", "Tài khoản chưa có email nên chưa gửi thư thông báo.");
        }

        var roleName = role switch
        {
            "ADMIN" => "Quản trị viên",
            "LANDLORD" => "Chủ trọ / Quản lý",
            _ => "Khách thuê trọ"
        };

        var loginUrl = _config["FrontendUrl"] ?? "http://localhost:5000";
        var subject = "[Quản lý nhà trọ] Thông tin tài khoản đăng nhập hệ thống";
        var content =
            $"Xin chào {fullName},\n" +
            $"{reason}\n\n" +
            $"- Vai trò: {roleName}\n" +
            $"- Tên đăng nhập: {username}\n" +
            $"- Đường dẫn đăng nhập: {loginUrl}\n" +
            $"- Thiết lập mật khẩu: {loginUrl.TrimEnd('/')}/Auth/ForgotPassword\n\n" +
            "Vui lòng dùng email này để nhận mã và tự thiết lập mật khẩu trước lần đăng nhập đầu tiên.";

        var smtpHost = _config["Smtp:Host"];
        var smtpFrom = _config["Smtp:From"];
        var smtpPort = int.TryParse(_config["Smtp:Port"], out var p) ? p : 587;
        var smtpUser = _config["Smtp:User"];
        var smtpPass = _config["Smtp:Password"];

        var log = new EmailLog
        {
            RelatedUserId = relatedUserId,
            RecipientEmail = toEmail.Trim(),
            RecipientName = fullName,
            Subject = subject,
            Content = content
        };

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
                using var mail = new MailMessage(smtpFrom, toEmail.Trim(), subject, content);
                await client.SendMailAsync(mail);

                log.DeliveryMode = "SMTP";
                log.Status = "SENT";
                _context.EmailLogs.Add(log);
                await _context.SaveChangesAsync();

                return new EmailDispatchResult(true, "SMTP", $"Đã gửi thông tin tài khoản tới email {toEmail.Trim()}.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gửi SMTP tới {Email} thất bại, lưu vào EmailLogs.", toEmail);
                log.DeliveryMode = "SMTP";
                log.Status = "FAILED";
                log.ErrorMessage = ex.Message;
                _context.EmailLogs.Add(log);
                await _context.SaveChangesAsync();

                return new EmailDispatchResult(false, "SMTP_FAILED",
                    $"Tạo tài khoản thành công nhưng gửi SMTP tới {toEmail.Trim()} lỗi (đã lưu nhật ký).");
            }
        }

        // Chế độ dev chưa cấu hình SMTP thật: ghi nhận vào Outbox trong SQLite để kiểm tra trực tiếp
        log.DeliveryMode = "OUTBOX_LOG";
        log.Status = "SENT";
        _context.EmailLogs.Add(log);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Đã ghi nhận email cấp tài khoản cho {Email} (Username: {Username})", toEmail.Trim(), username);
        return new EmailDispatchResult(true, "OUTBOX_LOG",
            $"Đã tạo thư gửi tới {toEmail.Trim()} (lưu trong Nhật ký Email vì máy chủ chưa cấu hình SMTP).");
    }
}

