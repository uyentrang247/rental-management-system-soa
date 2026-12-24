using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using RentalManagement.Common;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.DTOs;
using RentalManagement.Services.Auth.Models.Entities;

namespace RentalManagement.Services.Auth.Services;

public interface IAuthService
{
    Task<ApiResponse<AuthResponse>> LoginAsync(LoginRequest request);
    Task<ApiResponse<AuthResponse>> VerifyLoginOtpAsync(VerifyLoginOtpRequest request);
    Task<ApiResponse<UserDto>> RegisterAsync(RegisterRequest request, string actorRole);
    Task<ApiResponse<ProvisionTenantResponse>> ProvisionTenantAccountAsync(ProvisionTenantRequest request);
    Task<ApiResponse<AuthResponse>> RefreshTokenAsync(RefreshTokenRequest request);
    Task<ApiResponse<UserDto>> GetUserByIdAsync(long userId);
    Task<ApiResponse<List<UserDto>>> GetAllUsersAsync(string actorRole);
    Task<ApiResponse<List<EmailLogDto>>> GetEmailLogsAsync(string actorRole);
    Task<ApiResponse<UserDto>> UpdateUserStatusAsync(long userId, bool isActive, string actorRole, long currentUserId);
    Task<ApiResponse<bool>> DeleteUserAsync(long userId, string actorRole, long currentUserId);
    Task<ApiResponse<bool>> ChangePasswordAsync(long userId, ChangePasswordRequest request);
}

public class AuthService : IAuthService
{
    private readonly AuthDbContext _context;
    private readonly IConfiguration _config;
    private readonly IEmailService _emailService;
    private readonly TenantOwnershipClient? _ownership;
    private readonly IAuthChallengeService? _challenges;

    public AuthService(AuthDbContext context, IConfiguration config, IEmailService emailService, TenantOwnershipClient? ownership = null, IAuthChallengeService? challenges = null)
    {
        _context = context;
        _config = config;
        _emailService = emailService;
        _ownership = ownership;
        _challenges = challenges;
    }

    public async Task<ApiResponse<AuthResponse>> LoginAsync(LoginRequest request)
    {
        var loginKey = request.Username.Trim();
        var user = await _context.Users
            .FirstOrDefaultAsync(u => !u.IsDeleted &&
                (u.Username == loginKey || u.Email == loginKey || u.Phone == loginKey));

        if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return ApiResponse<AuthResponse>.Fail("Tên đăng nhập hoặc mật khẩu không chính xác.", 401);
        }

        if (!user.IsActive)
        {
            return ApiResponse<AuthResponse>.Fail("Tài khoản của bạn đã bị khóa quyền truy cập. Vui lòng liên hệ quản lý.", 403);
        }

        if (_config.GetValue<bool>("Auth:RequireEmailOtp"))
        {
            if (_challenges == null) return ApiResponse<AuthResponse>.Fail("Xác thực OTP chưa sẵn sàng.", 503);
            if (string.IsNullOrWhiteSpace(user.Email))
                return ApiResponse<AuthResponse>.Fail("Tài khoản chưa có email nhận mã. Vui lòng liên hệ quản lý.", 403);
            var (sent, challengeId) = await _challenges.StartLoginAsync(user);
            if (!sent) return ApiResponse<AuthResponse>.Fail("Chưa gửi được mã xác thực. Vui lòng thử lại sau hoặc kiểm tra cấu hình email.", 503);
            return ApiResponse<AuthResponse>.Ok(new AuthResponse { RequiresOtp = true, ChallengeId = challengeId, User = MapToDto(user) }, "Đã gửi mã xác thực đến email tài khoản.");
        }

        return await IssueTokensAsync(user);
    }

    public async Task<ApiResponse<AuthResponse>> VerifyLoginOtpAsync(VerifyLoginOtpRequest request)
    {
        if (_challenges == null) return ApiResponse<AuthResponse>.Fail("Xác thực OTP chưa sẵn sàng.", 503);
        var user = await _challenges.VerifyLoginAsync(request.ChallengeId.Trim(), request.Code.Trim());
        if (user == null) return ApiResponse<AuthResponse>.Fail("Mã không hợp lệ hoặc đã hết hạn.", 401);
        return await IssueTokensAsync(user);
    }

    private async Task<ApiResponse<AuthResponse>> IssueTokensAsync(User user)
    {
        var accessToken = GenerateJwtToken(user);
        var refreshToken = await CreateRefreshTokenAsync(user.Id);

        var response = new AuthResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken.Token,
            User = MapToDto(user)
        };

        return ApiResponse<AuthResponse>.Ok(response, "Đăng nhập thành công.");
    }

    public async Task<ApiResponse<UserDto>> RegisterAsync(RegisterRequest request, string actorRole)
    {
        var allowedRoles = new[] { UserRoles.Admin, UserRoles.Landlord, UserRoles.Tenant };
        var role = allowedRoles.Contains(request.Role?.ToUpper())
            ? request.Role!.ToUpper()
            : UserRoles.Tenant;

        if (actorRole != UserRoles.Admin && role != UserRoles.Tenant)
        {
            return ApiResponse<UserDto>.Fail("Chỉ Quản trị viên mới được phép tạo tài khoản Chủ trọ hoặc Quản trị.", 403);
        }

        var normalizedUsername = request.Username.Trim();
        var exists = await _context.Users
            .AnyAsync(u => u.Username == normalizedUsername && !u.IsDeleted);

        if (exists)
        {
            return ApiResponse<UserDto>.Fail("Tên đăng nhập đã tồn tại trong hệ thống.", 409);
        }

        var user = new User
        {
            Username = normalizedUsername,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            FullName = request.FullName.Trim(),
            Email = request.Email?.Trim(),
            Phone = request.Phone?.Trim(),
            Role = role,
            IsActive = true
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        var emailResult = await _emailService.SendAccountCredentialsAsync(
            user.Email,
            user.FullName,
            user.Username,
            user.Role,
            "Tài khoản của bạn đã được cấp trên Hệ thống Quản lý Nhà trọ.",
            user.Id);

        return ApiResponse<UserDto>.Ok(MapToDto(user), $"Cấp tài khoản thành công. {emailResult.Message}");
    }

    public async Task<ApiResponse<ProvisionTenantResponse>> ProvisionTenantAccountAsync(ProvisionTenantRequest request)
    {
        var phone = request.Phone.Trim();
        var existingUser = await _context.Users
            .FirstOrDefaultAsync(u => !u.IsDeleted && u.Role == UserRoles.Tenant &&
                (u.Phone == phone || (!string.IsNullOrEmpty(request.Username) && u.Username == request.Username.Trim())));

        if (existingUser != null)
        {
            if (!existingUser.IsActive)
            {
                existingUser.IsActive = true;
                existingUser.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }

            await LinkTenantProfileAsync(request.TenantProfileId, existingUser.Id);

            return ApiResponse<ProvisionTenantResponse>.Ok(new ProvisionTenantResponse
            {
                User = MapToDto(existingUser),
                IsNewlyCreated = false,
                InitialPassword = null,
                EmailSent = false,
                EmailStatus = "Tài khoản khách thuê đã tồn tại nên đã được kích hoạt lại."
            }, "Đã kích hoạt lại tài khoản khách thuê hiện có.");
        }

        if (!string.IsNullOrWhiteSpace(request.Email) &&
            await _context.Users.AnyAsync(u => !u.IsDeleted && u.Email == request.Email.Trim()))
            return ApiResponse<ProvisionTenantResponse>.Fail(
                "Email đã thuộc tài khoản khác nhưng số điện thoại không khớp. Cần đối chiếu hồ sơ khách thuê trước khi kích hoạt.", 409);

        var baseUsername = !string.IsNullOrWhiteSpace(request.Username) ? request.Username.Trim() : phone;
        var candidateUsername = baseUsername;
        var suffix = 1;
        while (await _context.Users.AnyAsync(u => u.Username == candidateUsername && !u.IsDeleted))
        {
            candidateUsername = $"{baseUsername}_{suffix++}";
        }

        var rawPassword = !string.IsNullOrWhiteSpace(request.Password) && request.Password.Trim().Length >= 6
            ? request.Password.Trim()
            : (phone.Length >= 6 ? phone : "Tro123456");

        var newUser = new User
        {
            Username = candidateUsername,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(rawPassword),
            FullName = request.FullName.Trim(),
            Email = request.Email?.Trim(),
            Phone = phone,
            Role = UserRoles.Tenant,
            IsActive = true
        };

        _context.Users.Add(newUser);
        await _context.SaveChangesAsync();

        await LinkTenantProfileAsync(request.TenantProfileId, newUser.Id);

        var emailResult = await _emailService.SendAccountCredentialsAsync(
            newUser.Email,
            newUser.FullName,
            newUser.Username,
            newUser.Role,
            "Hợp đồng thuê phòng của bạn vừa được kích hoạt.",
            newUser.Id);

        return ApiResponse<ProvisionTenantResponse>.Ok(new ProvisionTenantResponse
        {
            User = MapToDto(newUser),
            IsNewlyCreated = true,
            InitialPassword = rawPassword,
            EmailSent = emailResult.Sent,
            EmailStatus = emailResult.Message
        }, $"Hệ thống đã tự động cấp tài khoản cho Khách thuê. {emailResult.Message}");
    }

    private async Task LinkTenantProfileAsync(long? tenantProfileId, long userId)
    {
        // Trong kiến trúc SOA, TenantProfile thuộc Contract Service quản lý.
        // Auth Service chỉ cấp tài khoản và trả về UserId để Contract Service lưu vết qua REST API.
        await Task.CompletedTask;
    }

    public async Task<ApiResponse<AuthResponse>> RefreshTokenAsync(RefreshTokenRequest request)
    {
        var storedToken = await _context.RefreshTokens
            .FirstOrDefaultAsync(t => t.Token == request.RefreshToken && !t.IsDeleted);

        if (storedToken == null || !storedToken.IsActive)
        {
            return ApiResponse<AuthResponse>.Fail("Refresh token không hợp lệ hoặc đã hết hạn.", 401);
        }

        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == storedToken.UserId && !u.IsDeleted);

        if (user == null || !user.IsActive)
        {
            return ApiResponse<AuthResponse>.Fail("Tài khoản không tồn tại hoặc đã bị khóa.", 401);
        }

        // Thu hồi token cũ để chống dùng lại
        storedToken.IsRevoked = true;
        storedToken.UpdatedAt = DateTime.UtcNow;

        var newAccessToken = GenerateJwtToken(user);
        var newRefreshToken = await CreateRefreshTokenAsync(user.Id);
        await _context.SaveChangesAsync();

        return ApiResponse<AuthResponse>.Ok(new AuthResponse
        {
            AccessToken = newAccessToken,
            RefreshToken = newRefreshToken.Token,
            User = MapToDto(user)
        }, "Làm mới token thành công.");
    }

    public async Task<ApiResponse<UserDto>> GetUserByIdAsync(long userId)
    {
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);

        if (user == null)
        {
            return ApiResponse<UserDto>.Fail("Không tìm thấy người dùng.", 404);
        }

        return ApiResponse<UserDto>.Ok(MapToDto(user));
    }

    public async Task<ApiResponse<List<UserDto>>> GetAllUsersAsync(string actorRole)
    {
        var query = _context.Users.AsNoTracking().Where(u => !u.IsDeleted);

        // Chủ trọ chỉ xem và quản lý tài khoản Khách thuê (FR-02)
        if (actorRole != UserRoles.Admin)
        {
            query = query.Where(u => u.Role == UserRoles.Tenant);
        }

        var users = await query
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => MapToDto(u))
            .ToListAsync();

        return ApiResponse<List<UserDto>>.Ok(users);
    }

    public async Task<ApiResponse<List<EmailLogDto>>> GetEmailLogsAsync(string actorRole)
    {
        var query = from e in _context.EmailLogs.AsNoTracking()
                    where !e.IsDeleted
                    join u in _context.Users.AsNoTracking() on e.RelatedUserId equals u.Id into ug
                    from user in ug.DefaultIfEmpty()
                    where actorRole == UserRoles.Admin || (user != null && user.Role == UserRoles.Tenant)
                    orderby e.CreatedAt descending
                    select new EmailLogDto
                    {
                        Id = e.Id,
                        RecipientEmail = e.RecipientEmail,
                        RecipientName = e.RecipientName,
                        Subject = e.Subject,
                        Content = e.Content,
                        DeliveryMode = e.DeliveryMode,
                        Status = e.Status,
                        CreatedAt = e.CreatedAt
                    };

        return ApiResponse<List<EmailLogDto>>.Ok(await query.Take(20).ToListAsync());
    }

    public async Task<ApiResponse<UserDto>> UpdateUserStatusAsync(long userId, bool isActive, string actorRole, long currentUserId)
    {
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);

        if (user == null)
        {
            return ApiResponse<UserDto>.Fail("Không tìm thấy tài khoản.", 404);
        }

        if (user.Id == currentUserId && !isActive)
        {
            return ApiResponse<UserDto>.Fail("Không thể tự khóa tài khoản đang đăng nhập.", 400);
        }

        if (actorRole != UserRoles.Admin && user.Role != UserRoles.Tenant)
        {
            return ApiResponse<UserDto>.Fail("Chủ trọ chỉ được phép khóa/mở khóa tài khoản Khách thuê.", 403);
        }

        if (actorRole != UserRoles.Admin &&
            (_ownership is null || !await _ownership.CanManageAsync(currentUserId, userId)))
            return ApiResponse<UserDto>.Fail("Không có quyền quản lý tài khoản khách thuê này hoặc chưa xác minh được hợp đồng.", 403);

        user.IsActive = isActive;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var message = isActive ? "Đã mở khóa tài khoản." : "Đã khóa tài khoản.";
        return ApiResponse<UserDto>.Ok(MapToDto(user), message);
    }

    public async Task<ApiResponse<bool>> DeleteUserAsync(long userId, string actorRole, long currentUserId)
    {
        if (actorRole != UserRoles.Admin)
            return ApiResponse<bool>.Fail("Chỉ quản trị viên được xóa tài khoản.", 403);
        if (userId == currentUserId)
            return ApiResponse<bool>.Fail("Không thể tự xóa tài khoản đang đăng nhập.", 400);

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);
        if (user is null) return ApiResponse<bool>.Fail("Không tìm thấy tài khoản.", 404);
        if (user.Role is not (UserRoles.Tenant or UserRoles.Landlord))
            return ApiResponse<bool>.Fail("Không hỗ trợ xóa tài khoản quản trị.", 400);
        if (user.IsActive)
            return ApiResponse<bool>.Fail("Hãy khóa tài khoản trước khi xóa.", 409);

        var blocking = _ownership is null ? null : user.Role == UserRoles.Landlord
            ? await _ownership.HasLandlordDataAsync(userId)
            : await _ownership.HasBlockingContractsAsync(userId);
        if (blocking is null)
            return ApiResponse<bool>.Fail("Chưa kiểm tra được dữ liệu hợp đồng và chi nhánh. Vui lòng thử lại khi các dịch vụ hoạt động.", 503);
        if (blocking.Value)
            return ApiResponse<bool>.Fail(user.Role == UserRoles.Landlord
                ? "Chủ trọ còn chi nhánh hoặc hợp đồng; không thể xóa tài khoản."
                : "Tài khoản còn liên kết với hợp đồng chưa kết thúc.", 409);

        await using var transaction = await _context.Database.BeginTransactionAsync();
        user.IsDeleted = true;
        user.IsActive = false;
        user.Email = null;
        user.Phone = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAt = DateTime.UtcNow;
        await _context.RefreshTokens.Where(t => t.UserId == userId && !t.IsRevoked)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.IsRevoked, true));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return ApiResponse<bool>.Ok(true, "Đã xóa tài khoản và giải phóng email.");
    }

    public async Task<ApiResponse<bool>> ChangePasswordAsync(long userId, ChangePasswordRequest request)
    {
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);

        if (user == null)
        {
            return ApiResponse<bool>.Fail("Không tìm thấy người dùng.", 404);
        }

        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
        {
            return ApiResponse<bool>.Fail("Mật khẩu hiện tại không chính xác.", 400);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAt = DateTime.UtcNow;
        await _context.RefreshTokens.Where(t => t.UserId == user.Id && !t.IsRevoked)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.IsRevoked, true));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return ApiResponse<bool>.Ok(true, "Đổi mật khẩu thành công.");
    }

    private string GenerateJwtToken(User user)
    {
        var jwtKey = _config["Jwt:Key"] ?? throw new InvalidOperationException("JWT Key is missing.");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim("fullName", user.FullName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("securityStamp", user.SecurityStamp)
        };

        var expiryMinutes = int.TryParse(_config["Jwt:ExpiryMinutes"], out var mins) ? mins : 60;

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(expiryMinutes),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task<RefreshToken> CreateRefreshTokenAsync(long userId)
    {
        var token = new RefreshToken
        {
            UserId = userId,
            Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            ExpiryDate = DateTime.UtcNow.AddDays(7)
        };

        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync();
        return token;
    }

    private static UserDto MapToDto(User user) => new()
    {
        Id = user.Id,
        Username = user.Username,
        FullName = user.FullName,
        Email = user.Email,
        Phone = user.Phone,
        Role = user.Role,
        IsActive = user.IsActive
    };
}
