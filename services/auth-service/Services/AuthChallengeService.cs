using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.DTOs;
using RentalManagement.Services.Auth.Models.Entities;

namespace RentalManagement.Services.Auth.Services;

public interface IAuthChallengeService
{
    Task<(bool Sent, string? ChallengeId)> StartLoginAsync(User user);
    Task<User?> VerifyLoginAsync(string challengeId, string code);
    Task<ApiResponse<bool>> RequestResetAsync(string email);
    Task<ApiResponse<bool>> ResetPasswordAsync(ResetPasswordRequest request);
}

public class AuthChallengeService : IAuthChallengeService
{
    private const string LoginPurpose = "LOGIN";
    private const string ResetPurpose = "RESET";
    private readonly AuthDbContext _db;
    private readonly IEmailService _email;
    private readonly byte[] _key;

    public AuthChallengeService(AuthDbContext db, IEmailService email, IConfiguration config)
    {
        _db = db;
        _email = email;
        _key = Encoding.UTF8.GetBytes(config["Auth:OtpPepper"] ?? config["Jwt:Key"]
            ?? throw new InvalidOperationException("OTP pepper is missing."));
    }

    public async Task<(bool Sent, string? ChallengeId)> StartLoginAsync(User user)
    {
        var challenge = await CreateAndSendAsync(user, LoginPurpose);
        return (challenge != null, challenge?.ChallengeId);
    }

    public async Task<User?> VerifyLoginAsync(string challengeId, string code)
    {
        var challenge = await _db.AuthChallenges.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ChallengeId == challengeId && c.Purpose == LoginPurpose);
        if (challenge == null || !await ConsumeAsync(challenge, code)) return null;
        return await _db.Users.FirstOrDefaultAsync(u => u.Id == challenge.UserId && !u.IsDeleted && u.IsActive);
    }

    public async Task<ApiResponse<bool>> RequestResetAsync(string email)
    {
        const string message = "Nếu email thuộc một tài khoản, mã đặt lại mật khẩu sẽ được gửi đến hộp thư đó.";
        var normalized = email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => !u.IsDeleted && u.IsActive && u.Email != null && u.Email.ToLower() == normalized);
        if (user != null) await CreateAndSendAsync(user, ResetPurpose);
        return ApiResponse<bool>.Ok(true, message);
    }

    public async Task<ApiResponse<bool>> ResetPasswordAsync(ResetPasswordRequest request)
    {
        var normalized = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => !u.IsDeleted && u.IsActive && u.Email != null && u.Email.ToLower() == normalized);
        if (user == null) return ApiResponse<bool>.Fail("Mã không hợp lệ hoặc đã hết hạn.", 400);

        var challenges = await _db.AuthChallenges.AsNoTracking()
            .Where(c => c.UserId == user.Id && c.Purpose == ResetPurpose && c.UsedAt == null && c.ExpiresAt > DateTime.UtcNow && c.FailedAttempts < 5)
            .OrderByDescending(c => c.CreatedAt).Take(1).ToListAsync();
        if (challenges.Count == 0)
            return ApiResponse<bool>.Fail("Mã không hợp lệ hoặc đã hết hạn.", 400);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (!await ConsumeAsync(challenges[0], request.Code))
        {
            await transaction.CommitAsync(); // Preserve the failed-attempt counter.
            return ApiResponse<bool>.Fail("Mã không hợp lệ hoặc đã hết hạn.", 400);
        }
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAt = DateTime.UtcNow;
        await _db.RefreshTokens.Where(t => t.UserId == user.Id && !t.IsRevoked)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.IsRevoked, true));
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ApiResponse<bool>.Ok(true, "Đã đặt lại mật khẩu. Vui lòng đăng nhập.");
    }

    private async Task<AuthChallenge?> CreateAndSendAsync(User user, string purpose)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return null;
        var now = DateTime.UtcNow;
        var recent = await _db.AuthChallenges.AnyAsync(c => c.UserId == user.Id && c.Purpose == purpose && c.CreatedAt > now.AddSeconds(-60));
        if (recent) return null;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var challenge = new AuthChallenge
        {
            UserId = user.Id,
            Purpose = purpose,
            ChallengeId = Guid.NewGuid().ToString("N"),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(5)
        };
        challenge.TokenHash = Hash(challenge, code);
        var subject = purpose == LoginPurpose ? "[Quản lý nhà trọ] Mã xác thực đăng nhập" : "[Quản lý nhà trọ] Mã đặt lại mật khẩu";
        var body = $"Mã của bạn: {code}\nMã có hiệu lực 5 phút và chỉ dùng một lần. Nếu bạn không yêu cầu, hãy bỏ qua email này.";
        var result = await _email.SendSecurityCodeAsync(user.Email, subject, body);
        if (!result.Sent) return null;
        _db.AuthChallenges.Add(challenge);
        await _db.SaveChangesAsync();
        return challenge;
    }

    private async Task<bool> ConsumeAsync(AuthChallenge challenge, string code)
    {
        if (challenge.UsedAt != null || challenge.ExpiresAt <= DateTime.UtcNow || challenge.FailedAttempts >= 5 || code.Length != 6)
            return false;
        var provided = Convert.FromHexString(Hash(challenge, code));
        var expected = Convert.FromHexString(challenge.TokenHash);
        if (!CryptographicOperations.FixedTimeEquals(provided, expected))
        {
            await _db.AuthChallenges.Where(c => c.Id == challenge.Id && c.UsedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1));
            return false;
        }
        return await _db.AuthChallenges.Where(c => c.Id == challenge.Id && c.UsedAt == null && c.ExpiresAt > DateTime.UtcNow && c.FailedAttempts < 5)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.UsedAt, DateTime.UtcNow)) == 1;
    }

    private string Hash(AuthChallenge challenge, string code)
    {
        using var hmac = new HMACSHA256(_key);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{challenge.Purpose}:{challenge.ChallengeId}:{code}")));
    }
}
