using System.Net;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class CancelDraftTests(CancelDraftFixture api) : IClassFixture<CancelDraftFixture>
{
    [Fact]
    public async Task OwnerCanCancelDraftButCannotCancelActiveOrAnotherOwnersContract()
    {
        using var other = await api.SendAsync(HttpMethod.Post, "/api/contracts/2/cancel-draft", api.Token("LANDLORD", "1"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);

        using var active = await api.SendAsync(HttpMethod.Post, "/api/contracts/3/cancel-draft", api.Token("LANDLORD", "1"), new { });
        Assert.Equal(HttpStatusCode.Conflict, active.StatusCode);

        using var tenant = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/cancel-draft", api.Token("TENANT", "101"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, tenant.StatusCode);

        using var cancelled = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/cancel-draft", api.Token("LANDLORD", "1"), new { });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);

        using var again = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/cancel-draft", api.Token("LANDLORD", "1"), new { });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        using var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(api.Directory, "service.db")};Pooling=False").Options);
        Assert.Equal("CANCELLED", (await db.TenancyContracts.FindAsync(1L))!.Status);
        Assert.Equal("DRAFT", (await db.TenancyContracts.FindAsync(2L))!.Status);
    }
}

public class CancelDraftFixture() : ServiceApiFixture("contract-service", "RentalManagement.Services.Contract")
{
    public string Directory => directory;

    protected override async Task SeedAsync()
    {
        await using var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "service.db")};Pooling=False").Options);
        await db.Database.EnsureCreatedAsync();
        db.TenantProfiles.Add(new TenantProfile
        {
            Id = 1, LandlordId = 1, UserId = 101, FullName = "Tenant",
            IdentityCard = "000000000001", PhoneNumber = "0900000001"
        });
        foreach (var (id, owner, status) in new[] { (1L, 1L, "DRAFT"), (2L, 2L, "DRAFT"), (3L, 1L, "ACTIVE") })
            db.TenancyContracts.Add(new TenancyContract
            {
                Id = id, ContractCode = $"CANCEL-{id}", LandlordId = owner, RoomId = id,
                TenantId = 1, StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow.AddMonths(6),
                MonthlyRent = 2000000, Status = status
            });
        await db.SaveChangesAsync();
    }
}
