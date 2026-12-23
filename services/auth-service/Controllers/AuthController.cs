using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RentalManagement.Common;
using RentalManagement.Services.Auth.Models.DTOs;
using RentalManagement.Services.Auth.Services;

namespace RentalManagement.Services.Auth.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IAuthChallengeService _challenges;

    public AuthController(IAuthService authService, IAuthChallengeService challenges)
    {
        _authService = authService;
        _challenges = challenges;
    }

    [HttpPost("login")]
    [EnableRateLimiting("AuthSensitive")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await _authService.LoginAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("verify-login-otp")]
    [EnableRateLimiting("AuthSensitive")]
    public async Task<IActionResult> VerifyLoginOtp([FromBody] VerifyLoginOtpRequest request)
    {
        var result = await _authService.VerifyLoginOtpAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("forgot-password")]
    [EnableRateLimiting("AuthSensitive")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        var result = await _challenges.RequestResetAsync(request.Email);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("AuthSensitive")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var result = await _challenges.ResetPasswordAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var actorRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var result = await _authService.RegisterAsync(request, actorRole);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    [HttpPost("provision-tenant")]
    public async Task<IActionResult> ProvisionTenant([FromBody] ProvisionTenantRequest request)
    {
        var result = await _authService.ProvisionTenantAccountAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("refresh-token")]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request)
    {
        var result = await _authService.RefreshTokenAsync(request);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize]
    [HttpGet("verify")]
    public IActionResult VerifyToken()
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(userIdStr, out var userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("Token không hợp lệ.", 401));
        }

        DateTime? expiresAt = null;
        if (long.TryParse(User.FindFirstValue("exp"), out var expSeconds))
        {
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(expSeconds).UtcDateTime;
        }

        var verification = new TokenVerificationDto
        {
            Valid = true,
            UserId = userId,
            Username = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            FullName = User.FindFirstValue("fullName") ?? string.Empty,
            Role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty,
            ExpiresAt = expiresAt
        };

        return Ok(ApiResponse<TokenVerificationDto>.Ok(verification, "Token hợp lệ."));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser()
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(userIdStr, out var userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("Token không hợp lệ.", 401));
        }

        var result = await _authService.GetUserByIdAsync(userId);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    [HttpGet("users")]
    public async Task<IActionResult> GetAllUsers()
    {
        var actorRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var result = await _authService.GetAllUsersAsync(actorRole);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    [HttpGet("email-logs")]
    public async Task<IActionResult> GetEmailLogs()
    {
        var actorRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var result = await _authService.GetEmailLogsAsync(actorRole);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = $"{UserRoles.Admin},{UserRoles.Landlord}")]
    [HttpPatch("users/{id:long}/status")]
    public async Task<IActionResult> UpdateUserStatus(long id, [FromBody] UpdateUserStatusRequest request)
    {
        var actorRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId);
        var result = await _authService.UpdateUserStatusAsync(id, request.IsActive, actorRole, currentUserId);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize(Roles = UserRoles.Admin)]
    [HttpDelete("users/{id:long}")]
    public async Task<IActionResult> DeleteUser(long id)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId);
        var result = await _authService.DeleteUserAsync(id, UserRoles.Admin, currentUserId);
        return StatusCode(result.StatusCode, result);
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(userIdStr, out var userId))
        {
            return Unauthorized(ApiResponse<object>.Fail("Token không hợp lệ.", 401));
        }

        var result = await _authService.ChangePasswordAsync(userId, request);
        return StatusCode(result.StatusCode, result);
    }
}

