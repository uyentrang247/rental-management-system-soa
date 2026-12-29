using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using RentalManagement.Services.Commerce.Services;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class MaintenanceTicketTests : IDisposable
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"maintenance-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task TenantCreatesAndReadsOnlyOwnTicket()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        using var client = Client();
        var service = new MaintenanceService(db, new(client));

        var result = await service.CreateAsync(7, new(4, " Vòi rò nước ", " Phòng tắm "), default);
        Assert.True(result.Success);
        var ticket = Assert.Single(await db.MaintenanceTickets.ToListAsync());
        Assert.Equal((7L, 11L, 21L, 4L), (ticket.TenantUserId, ticket.LandlordId, ticket.RoomId, ticket.ContractId));
        Assert.Equal("Vòi rò nước", ticket.Description);
        Assert.Equal(MaintenanceTicket.Open, ticket.Status);
        Assert.Single(await service.ListAsync(7, false, default));
        Assert.Single(await service.ListAsync(11, true, default));
        Assert.Empty(await service.ListAsync(8, false, default));
        Assert.Empty(await service.ListAsync(12, true, default));
        Assert.Null(await service.GetAsync(ticket.Id, 8, false, default));
        Assert.Null(await service.GetAsync(ticket.Id, 12, true, default));
    }

    [Theory]
    [InlineData(99, false, false, 403)]
    [InlineData(4, true, false, 403)]
    [InlineData(4, false, true, 503)]
    public async Task UnverifiedContractDoesNotCreateTicket(long contractId, bool expired, bool unavailable, int status)
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        using var client = Client(expired, unavailable);
        var result = await new MaintenanceService(db, new(client))
            .CreateAsync(7, new(contractId, "Vòi rò nước", "Phòng tắm"), default);

        Assert.Equal(status, result.StatusCode);
        Assert.Empty(await db.MaintenanceTickets.ToListAsync());
    }

    [Fact]
    public async Task OnlyOwnerCanAcceptAndResolveInOrder()
    {
        await using var db = Open();
        using var client = Client();
        var id = await SeedAsync(db);
        var service = new MaintenanceService(db, new(client));

        Assert.Equal(404, (await service.AcceptAsync(id, 12, default)).StatusCode);
        Assert.Equal(409, (await service.ResolveAsync(id, 11, new(120000, 20000), default)).StatusCode);
        Assert.True((await service.AcceptAsync(id, 11, default)).Success);
        Assert.Equal(409, (await service.CancelAsync(id, 7, default)).StatusCode);
        Assert.Equal(400, (await service.ResolveAsync(id, 11, new(-1, 0), default)).StatusCode);
        Assert.Equal(400, (await service.ResolveAsync(id, 11, new(0, 1), default)).StatusCode);
        var pending = await service.GetAsync(id, 11, true, default);
        Assert.Equal(MaintenanceTicket.InProgress, pending!.Status);
        Assert.Null(pending.RepairCost);

        Assert.True((await service.ResolveAsync(id, 11, new(120000, 20000), default)).Success);
        Assert.Equal(409, (await service.ResolveAsync(id, 11, new(0, 0), default)).StatusCode);
        var owner = await service.GetAsync(id, 11, true, default);
        var tenant = await service.GetAsync(id, 7, false, default);
        Assert.Equal(MaintenanceTicket.Resolved, owner!.Status);
        Assert.Equal(120000m, owner.RepairCost);
        Assert.Equal(20000m, tenant!.TenantCharge);
        Assert.Null(tenant.RepairCost);
    }

    [Fact]
    public async Task TenantCanCancelOwnOpenTicket()
    {
        await using var db = Open();
        using var client = Client();
        var id = await SeedAsync(db);
        var service = new MaintenanceService(db, new(client));

        Assert.Equal(404, (await service.CancelAsync(id, 8, default)).StatusCode);
        Assert.True((await service.CancelAsync(id, 7, default)).Success);
        Assert.Equal(409, (await service.AcceptAsync(id, 11, default)).StatusCode);
        Assert.Equal(MaintenanceTicket.Cancelled, (await service.GetAsync(id, 7, false, default))!.Status);
    }

    [Fact]
    public async Task ConcurrentCancelAndAcceptOnlyChangeStatusOnce()
    {
        await using var db = Open();
        using var client = Client();
        var id = await SeedAsync(db);

        async Task<ApiResponse<bool>> Execute(bool accept)
        {
            await using var connection = Open();
            var service = new MaintenanceService(connection, new(client));
            return accept
                ? await service.AcceptAsync(id, 11, default)
                : await service.CancelAsync(id, 7, default);
        }

        var results = await Task.WhenAll(Task.Run(() => Execute(true)), Task.Run(() => Execute(false)));
        Assert.Equal(new[] { 200, 409 }, results.Select(result => result.StatusCode).Order().ToArray());
        Assert.Equal(results[0].Success ? MaintenanceTicket.InProgress : MaintenanceTicket.Cancelled,
            (await db.MaintenanceTickets.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task NewMigrationPreservesExistingOrders()
    {
        await using var db = Open();
        await db.GetService<IMigrator>().MigrateAsync("20261125135315_InitialUtilityOrdering");
        var product = new UtilityProduct { Name = "Nước bình", StockQuantity = 3 };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ServiceOrders (UtilityProductId,TenantUserId,LandlordId,ContractId,RoomId,Quantity,UnitPrice,TotalAmount,CreatedAt,IsDeleted) VALUES ({product.Id},0,0,0,0,2,'0','0','2026-11-01',0)");

        await db.Database.MigrateAsync();
        Assert.Equal(3, (await db.UtilityProducts.SingleAsync()).StockQuantity);
        Assert.Equal(2, (await db.ServiceOrders.SingleAsync()).Quantity);
        Assert.Empty(await db.MaintenanceTickets.ToListAsync());
    }

    private static async Task<long> SeedAsync(CommerceDbContext db)
    {
        await db.Database.MigrateAsync();
        var ticket = new MaintenanceTicket { TenantUserId = 7, LandlordId = 11, RoomId = 21, ContractId = 4 };
        db.MaintenanceTickets.Add(ticket);
        await db.SaveChangesAsync();
        return ticket.Id;
    }

    private CommerceDbContext Open() => new(new DbContextOptionsBuilder<CommerceDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False").Options);

    private static HttpClient Client(bool expired = false, bool unavailable = false) =>
        new(new ContractHandler(expired, unavailable)) { BaseAddress = new Uri("http://contracts.test") };

    private sealed class ContractHandler(bool expired, bool unavailable) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("?tenantUserId=7&status=ACTIVE", request.RequestUri!.Query);
            if (unavailable)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

            var today = DateTime.UtcNow.AddHours(7).Date;
            var contract = new TenantContract(4, 11, 21, today.AddDays(-2), today.AddDays(expired ? -1 : 1), "ACTIVE");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(ApiResponse<List<TenantContract>>.Ok([contract]))
            });
        }
    }

    public void Dispose() => File.Delete(database);
}
