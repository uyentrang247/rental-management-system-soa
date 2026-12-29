using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

public class SoaConsistencyTests
{
    [Fact]
    public async Task ExistingDatabaseGetsReservationIndexWithoutDeletingConflictingHistory()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        await db.Database.ExecuteSqlRawAsync("DROP INDEX IX_TenancyContracts_ReservedRoom");
        db.TenantProfiles.Add(new TenantProfile { Id = 1, LandlordId = 1, FullName = "Test", IdentityCard = "999999999999", PhoneNumber = "0900000001" });
        db.TenancyContracts.AddRange(
            new TenancyContract { Id = 1, ContractCode = "LEGACY-1", TenantId = 1, RoomId = 10, Status = "ACTIVE" },
            new TenancyContract { Id = 2, ContractCode = "LEGACY-2", TenantId = 1, RoomId = 10, Status = "DRAFT" });
        await db.SaveChangesAsync();
        await ContractRoomReservation.EnsureIndexAsync(db);
        await ContractRoomReservation.EnsureIndexAsync(db);
        (await db.TenancyContracts.FindAsync(2L))!.Status = "ACTIVATING";
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear(); Assert.Equal(2, await db.TenancyContracts.CountAsync());
    }

    [Fact]
    public async Task UnknownProvisionRemainsRecoverableAndDoesNotInventUserId()
    {
        using var db = Context("DRAFT"); var peer = new Mock<IExternalServiceClient>();
        peer.Setup(p => p.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>())).ThrowsAsync(new UnknownRemoteOutcomeException("Auth"));
        var result = await new ContractOrchestrationService(db, peer.Object).ActivateContractAsync(1);
        Assert.Equal(503, result.StatusCode); Assert.Equal("RECOVERY_REQUIRED", (await db.TenancyContracts.FindAsync(1L))!.Status);
        Assert.Null((await db.TenantProfiles.FindAsync(1L))!.UserId);
        peer.Verify(p => p.DeactivateTenantAccountAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task LostAccountLockResponseLeavesPendingRecoveryAndNoCheckoutRecord()
    {
        using var db = Context("ACTIVE", 101); var peer = new Mock<IExternalServiceClient>();
        peer.Setup(p => p.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        peer.Setup(p => p.IsFinalPeriodBilledAsync(1, 10, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        peer.Setup(p => p.UpdateRoomStatusAsync(10, "AVAILABLE", 1)).ReturnsAsync(true);
        peer.Setup(p => p.DeactivateTenantAccountAsync(101)).ThrowsAsync(new UnknownRemoteOutcomeException("Auth"));
        var result = await new ContractOrchestrationService(db, peer.Object).TerminateContractAsync(1, new());
        Assert.Equal(503, result.StatusCode); Assert.Equal("RECOVERY_REQUIRED", (await db.TenancyContracts.FindAsync(1L))!.Status);
        Assert.Empty(await db.HandoverRecords.ToListAsync());
        peer.Verify(p => p.ReactivateTenantAccountAsync(101), Times.Never);
    }

    [Fact]
    public async Task AdminCanResolveLostProvisionResponseWithoutCreatingSecondAccount()
    {
        using var db = Context("RECOVERY_REQUIRED"); var peer = new Mock<IExternalServiceClient>();
        peer.Setup(p => p.FindTenantAccountAsync("0900000001")).ReturnsAsync(101L);
        peer.Setup(p => p.UpdateRoomStatusAsync(10, "AVAILABLE", 1)).ReturnsAsync(true);
        peer.Setup(p => p.DeactivateTenantAccountAsync(101)).ReturnsAsync(true);
        var controller = new RentalManagement.Services.Contract.Controllers.ContractsController(null!, null!, db, peer.Object)
        {
            ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            { User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new(System.Security.Claims.ClaimTypes.NameIdentifier, "1")], "test")) } }
        };
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await controller.Recover(1, "DRAFT"));
        Assert.Equal(101, (await db.TenantProfiles.FindAsync(1L))!.UserId);
        Assert.Equal("DRAFT", (await db.TenancyContracts.FindAsync(1L))!.Status);
        peer.Verify(p => p.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>()), Times.Never);
    }

    private static ContractDbContext Context(string status, long? userId = null)
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        db.TenantProfiles.Add(new TenantProfile { Id = 1, LandlordId = 1, UserId = userId, FullName = "Test", IdentityCard = "999999999999", PhoneNumber = "0900000001" });
        db.TenancyContracts.Add(new TenancyContract { Id = 1, ContractCode = "TEST", TenantId = 1, RoomId = 10, LandlordId = 1, Status = status, EndDate = DateTime.UtcNow.AddMonths(6) });
        db.SaveChanges(); return db;
    }
    [Fact]
    public async Task DifferentContractsCannotReserveSameRoomDuringActivation()
    {
        var file = Path.Combine(Path.GetTempPath(), $"contract-race-{Guid.NewGuid():N}.db");
        ContractDbContext Open() => new(new DbContextOptionsBuilder<ContractDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options);
        try
        {
            await using (var setup = Open())
            {
                await setup.Database.EnsureCreatedAsync();
                for (var i = 1; i <= 2; i++)
                {
                    setup.TenantProfiles.Add(new TenantProfile { Id = i, LandlordId = 1, FullName = "Test", IdentityCard = i.ToString("D12"), PhoneNumber = $"090000000{i}" });
                    setup.TenancyContracts.Add(new TenancyContract { Id = i, ContractCode = $"RACE-{i}", TenantId = i, RoomId = 10, LandlordId = 1, Status = "DRAFT", EndDate = DateTime.UtcNow.AddMonths(6) });
                }
                await setup.SaveChangesAsync();
            }
            await using var first = Open(); await using var second = Open();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0; var peer = new Mock<IExternalServiceClient>();
            peer.Setup(p => p.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>())).Returns(async (ProvisionTenantRequest request) =>
            {
                if (Interlocked.Increment(ref calls) == 1) { entered.SetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                return new ProvisionTenantResponse { UserId = 100 + request.TenantId };
            });
            peer.Setup(p => p.UpdateRoomStatusAsync(10, "OCCUPIED", It.IsAny<long>())).ReturnsAsync(true);
            var pending = new ContractOrchestrationService(first, peer.Object).ActivateContractAsync(1);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var competing = await new ContractOrchestrationService(second, peer.Object).ActivateContractAsync(2);
            release.SetResult(); var completed = await pending;
            Assert.Equal(409, competing.StatusCode); Assert.True(completed.Success); Assert.Equal(1, calls);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task LostRoomResponseDoesNotClaimRollbackSucceeded()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        db.TenantProfiles.Add(new TenantProfile { Id = 1, LandlordId = 1, FullName = "Test", IdentityCard = "999999999999", PhoneNumber = "0900000001" });
        db.TenancyContracts.Add(new TenancyContract { Id = 1, ContractCode = "UNCERTAIN", TenantId = 1, RoomId = 10, LandlordId = 1, Status = "DRAFT", EndDate = DateTime.UtcNow.AddMonths(6) });
        await db.SaveChangesAsync(); var peer = new Mock<IExternalServiceClient>();
        peer.Setup(p => p.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>())).ReturnsAsync(new ProvisionTenantResponse { UserId = 101 });
        var remoteRoomStatus = "AVAILABLE";
        peer.Setup(p => p.UpdateRoomStatusAsync(10, "OCCUPIED", It.IsAny<long>()))
            .Callback(() => remoteRoomStatus = "OCCUPIED")
            .ThrowsAsync(new HttpRequestException("Response lost after remote write"));
        peer.Setup(p => p.DeactivateTenantAccountAsync(101)).ReturnsAsync(true);
        var result = await new ContractOrchestrationService(db, peer.Object).ActivateContractAsync(1);
        Assert.Equal(503, result.StatusCode);
        Assert.Equal("RECOVERY_REQUIRED", (await db.TenancyContracts.FindAsync(1L))!.Status);
        Assert.Equal("OCCUPIED", remoteRoomStatus);
        peer.Verify(p => p.DeactivateTenantAccountAsync(101), Times.Never);
    }
}
