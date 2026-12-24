using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.DTOs;
using RentalManagement.Services.Auth.Models.Entities;
using RentalManagement.Services.Auth.Services;

namespace RentalManagement.Services.Contract.Tests;

public class AuthChallengeTests
{
    [Fact]
    public async Task AccountEmailLog_DoesNotStorePlaintextPassword()
    {
        var (db, connection, _, _, user) = Create();
        await using (db)
        await using (connection)
        {
            var sender = new EmailService(db, new ConfigurationBuilder().Build(), NullLogger<EmailService>.Instance);
            await sender.SendAccountCredentialsAsync(user.Email, user.FullName, user.Username, user.Role, "Đã cấp tài khoản", user.Id);
            var log = await db.EmailLogs.SingleAsync();
            Assert.Contains("Thiết lập mật khẩu", log.Content);
            Assert.DoesNotContain("Mật khẩu khởi tạo", log.Content);
        }
    }

    private static (AuthDbContext Db, SqliteConnection Connection, Mock<IEmailService> Mail, AuthChallengeService Service, User User) Create()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var user = new User { Username = "tenant", FullName = "Khách thuê", Email = "tenant@example.com", PasswordHash = BCrypt.Net.BCrypt.HashPassword("old-password"), IsActive = true };
        db.Users.Add(user);
        db.SaveChanges();
        var mail = new Mock<IEmailService>();
        mail.Setup(m => m.SendSecurityCodeAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new EmailDispatchResult(true, "SMTP", "sent"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = "test-only-secret-longer-than-thirty-two-characters" }).Build();
        return (db, connection, mail, new AuthChallengeService(db, mail.Object, config), user);
    }

    private static string Code(Mock<IEmailService> mail)
    {
        var body = mail.Invocations.Last().Arguments[2].ToString()!;
        return Regex.Match(body, @"\b\d{6}\b").Value;
    }

    [Fact]
    public async Task ChangePassword_RotatesSecurityStampAndRevokesRefreshTokens()
    {
        var (db, connection, mail, _, user) = Create();
        await using (db)
        await using (connection)
        {
            db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, Token = "old-refresh", ExpiryDate = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
            var stamp = user.SecurityStamp;
            var auth = new AuthService(db, new ConfigurationBuilder().Build(), mail.Object);
            Assert.True((await auth.ChangePasswordAsync(user.Id, new ChangePasswordRequest { CurrentPassword = "old-password", NewPassword = "changed-password-123" })).Success);
            Assert.NotEqual(stamp, user.SecurityStamp);
            Assert.True((await db.RefreshTokens.AsNoTracking().SingleAsync()).IsRevoked);
            Assert.True(BCrypt.Net.BCrypt.Verify("changed-password-123", user.PasswordHash));
        }
    }

    [Fact]
    public async Task LoginOtp_IsSingleUse_AndWrongCodesAreLimited()
    {
        var (db, connection, mail, service, user) = Create();
        await using (db)
        await using (connection)
        {
            var first = await service.StartLoginAsync(user);
            Assert.True(first.Sent);
            var code = Code(mail);
            Assert.Null(await service.VerifyLoginAsync(first.ChallengeId!, "000000" == code ? "111111" : "000000"));
            Assert.NotNull(await service.VerifyLoginAsync(first.ChallengeId!, code));
            Assert.Null(await service.VerifyLoginAsync(first.ChallengeId!, code));

            var firstRow = await db.AuthChallenges.SingleAsync();
            firstRow.CreatedAt = DateTime.UtcNow.AddMinutes(-2);
            await db.SaveChangesAsync();
            var second = await service.StartLoginAsync(user);
            Assert.True(second.Sent);
            for (var i = 0; i < 5; i++) Assert.Null(await service.VerifyLoginAsync(second.ChallengeId!, "xxxxxx"));
            Assert.Null(await service.VerifyLoginAsync(second.ChallengeId!, Code(mail)));
        }
    }

    [Fact]
    public async Task Login_RequiresOtpBeforeIssuingJwt_WhenEnabled()
    {
        var (db, connection, mail, challenges, user) = Create();
        await using (db)
        await using (connection)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RequireEmailOtp"] = "true",
                ["Jwt:Key"] = "test-only-secret-longer-than-thirty-two-characters",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience"
            }).Build();
            var auth = new AuthService(db, config, mail.Object, challenges: challenges);
            var pending = await auth.LoginAsync(new LoginRequest { Username = user.Username, Password = "old-password" });
            Assert.True(pending.Success);
            Assert.True(pending.Data!.RequiresOtp);
            Assert.Empty(pending.Data.AccessToken);
            Assert.NotNull(pending.Data.ChallengeId);

            var verified = await auth.VerifyLoginOtpAsync(new VerifyLoginOtpRequest { ChallengeId = pending.Data.ChallengeId!, Code = Code(mail) });
            Assert.True(verified.Success);
            Assert.False(verified.Data!.RequiresOtp);
            Assert.NotEmpty(verified.Data.AccessToken);
            Assert.False((await auth.VerifyLoginOtpAsync(new VerifyLoginOtpRequest { ChallengeId = pending.Data.ChallengeId!, Code = Code(mail) })).Success);
        }
    }

    [Fact]
    public async Task ResetPassword_IsGenericForUnknownEmail_Expires_AndRevokesRefreshTokens()
    {
        var (db, connection, mail, service, user) = Create();
        await using (db)
        await using (connection)
        {
            db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, Token = "refresh", ExpiryDate = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
            var unknown = await service.RequestResetAsync("unknown@example.com");
            var known = await service.RequestResetAsync(user.Email!);
            Assert.Equal(unknown.Message, known.Message);
            Assert.Single(mail.Invocations);

            var code = Code(mail);
            var originalStamp = user.SecurityStamp;
            var request = new ResetPasswordRequest { Email = user.Email!, Code = code, NewPassword = "new-password-123" };
            var token = await db.AuthChallenges.SingleAsync();
            token.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            Assert.False((await service.ResetPasswordAsync(request)).Success);

            token.ExpiresAt = DateTime.UtcNow.AddMinutes(3);
            await db.SaveChangesAsync();
            Assert.True((await service.ResetPasswordAsync(request)).Success);
            Assert.False((await service.ResetPasswordAsync(request)).Success);
            Assert.True(BCrypt.Net.BCrypt.Verify(request.NewPassword, user.PasswordHash));
            Assert.NotEqual(originalStamp, user.SecurityStamp);
            Assert.True((await db.RefreshTokens.AsNoTracking().SingleAsync()).IsRevoked);
        }
    }
}
