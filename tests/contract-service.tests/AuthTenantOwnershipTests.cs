using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Moq;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.Entities;
using RentalManagement.Services.Auth.Services;

namespace RentalManagement.Services.Contract.Tests;

public class AuthTenantOwnershipTests
{
    [Theory]
    [InlineData("LANDLORD", false, false)]
    [InlineData("LANDLORD", true, true)]
    [InlineData("ADMIN", false, true)]
    public async Task StatusChange_RequiresOwnershipUnlessAdmin(string role, bool owner, bool expected)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        db.Users.Add(new User { Id = 77, Username = "test-only", FullName = "Test", Role = "TENANT", IsActive = true });
        await db.SaveChangesAsync();
        using var http = new HttpClient();
        var ownership = new Mock<TenantOwnershipClient>(http, new HttpContextAccessor());
        ownership.Setup(client => client.CanManageAsync(2, 77)).ReturnsAsync(owner);
        var service = new AuthService(db, new ConfigurationBuilder().Build(), Mock.Of<IEmailService>(), ownership.Object);
        var result = await service.UpdateUserStatusAsync(77, false, role, 2);
        Assert.Equal(expected, result.Success);
        db.ChangeTracker.Clear();
        Assert.Equal(!expected, (await db.Users.FindAsync(77L))!.IsActive);
    }
}
