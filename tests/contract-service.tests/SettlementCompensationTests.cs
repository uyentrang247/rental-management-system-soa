using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

public class SettlementCompensationTests
{
    [Fact]
    public async Task DatabaseFailureAfterRemoteSuccessRestoresAccountAndRoom()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new FailingContext(new DbContextOptionsBuilder<ContractDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var tenant = new TenantProfile { LandlordId = 1, UserId = 77, FullName = "Test", IdentityCard = "123456789012", PhoneNumber = "0900000001" };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract { ContractCode = "COMPENSATE", LandlordId = 1, RoomId = 1,
            TenantId = tenant.Id, Status = "ACTIVE", StartDate = DateTime.UtcNow.AddMonths(-1), EndDate = DateTime.UtcNow.AddMonths(1) };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        db.FailEnding = true;
        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        remote.Setup(x => x.IsFinalPeriodBilledAsync(contract.Id, 1, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        remote.Setup(x => x.UpdateRoomStatusAsync(1, It.IsAny<string>(), It.IsAny<long>())).ReturnsAsync(true);
        remote.Setup(x => x.DeactivateTenantAccountAsync(77)).ReturnsAsync(true);
        remote.Setup(x => x.ReactivateTenantAccountAsync(77)).ReturnsAsync(true);
        var result = await new ContractOrchestrationService(db, remote.Object).TerminateContractAsync(contract.Id, new());
        Assert.False(result.Success);
        Assert.Equal(503, result.StatusCode);
        remote.Verify(x => x.ReactivateTenantAccountAsync(77), Times.Once);
        remote.Verify(x => x.UpdateRoomStatusAsync(1, "OCCUPIED", It.IsAny<long>()), Times.Once);
        db.ChangeTracker.Clear();
        Assert.Equal("ACTIVE", (await db.TenancyContracts.FindAsync(contract.Id))!.Status);
        Assert.Empty(db.HandoverRecords);
    }
    private sealed class FailingContext(DbContextOptions<ContractDbContext> options) : ContractDbContext(options)
    {
        public bool FailEnding;
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailEnding && ChangeTracker.Entries<TenancyContract>().Any(e => e.Entity.Status == "ENDED"))
            {
                FailEnding = false;
                throw new DbUpdateException("Injected write failure");
            }
            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
