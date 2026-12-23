using System;
using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Frontend.Models;

public class ApiResponse<T>
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public T? Data { get; set; }
    public int StatusCode { get; set; }
}

public class LoginViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập tên đăng nhập.")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    public string Password { get; set; } = string.Empty;
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập tên đăng nhập.")]
    [MinLength(3, ErrorMessage = "Tên đăng nhập tối thiểu 3 ký tự.")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [MinLength(6, ErrorMessage = "Mật khẩu tối thiểu 6 ký tự.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    public string FullName { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    public string? Email { get; set; }

    public string? Phone { get; set; }
    public string Role { get; set; } = "TENANT";
}

public class UserViewModel
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public class AuthResponseViewModel
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public UserViewModel User { get; set; } = new();
    public bool RequiresOtp { get; set; }
    public string? ChallengeId { get; set; }
}

public class LoginOtpViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập mã xác thực.")]
    [RegularExpression("^[0-9]{6}$", ErrorMessage = "Mã xác thực gồm 6 chữ số.")]
    public string Code { get; set; } = string.Empty;
}

public class ForgotPasswordViewModel
{
    [Required, EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordViewModel
{
    [Required, EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    public string Email { get; set; } = string.Empty;

    [Required, RegularExpression("^[0-9]{6}$", ErrorMessage = "Mã gồm 6 chữ số.")]
    public string Code { get; set; } = string.Empty;

    [Required, MinLength(8, ErrorMessage = "Mật khẩu mới cần ít nhất 8 ký tự.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required, Compare(nameof(NewPassword), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại.")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
    [MinLength(6, ErrorMessage = "Mật khẩu mới tối thiểu 6 ký tự.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
    [Compare("NewPassword", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class DashboardSummaryViewModel
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int LandlordCount { get; set; }
    public int TenantCount { get; set; }

    public int TotalBranches { get; set; }
    public int TotalRooms { get; set; }
    public int AvailableRooms { get; set; }
    public int OccupiedRooms { get; set; }
    public int MaintenanceRooms { get; set; }
    public int ActiveContracts { get; set; }
    public int UnpaidInvoices { get; set; }
    public int OpenTickets { get; set; }
    public int WaitlistCount { get; set; }
}

public class DashboardAccountSummaryViewModel
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int LandlordCount { get; set; }
    public int TenantCount { get; set; }
}

public class EmailLogViewModel
{
    public long Id { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string RecipientName { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string DeliveryMode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

