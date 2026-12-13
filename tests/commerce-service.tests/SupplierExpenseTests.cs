using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RentalManagement.Services.Commerce.Controllers;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class SupplierExpenseTests : IDisposable
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"supplier-expenses-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task PeriodTotalIncludesLatePaymentAndExcludesOtherPeriodsAndLandlords()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var owner = Controller(db, 11);
        var other = Controller(db, 12);

        var power = await owner.Create(new(2026, 11, "ELECTRICITY", " EVN ", new(2026, 11, 25),
            1_200_000, "  Hóa đơn điện  "), default);
        var water = await owner.Create(new(2026, 11, "WATER", "Nhà máy nước", new(2026, 12, 1),
            350_000, null), default);
        await owner.Create(new(2026, 12, "WATER", "Tháng khác", new(2026, 12, 9), 7, null), default);
        await other.Create(new(2026, 11, "OTHER", "Chủ trọ khác", new(2026, 11, 12), 9, null), default);

        Assert.Equal("EVN", power.Value!.Data!.SupplierName);
        Assert.Equal("Hóa đơn điện", power.Value.Data.Note);
        var period = (await owner.List(2026, 11, default)).Data!;
        Assert.Equal(1_550_000m, period.TotalAmount);
        Assert.Equal(new[] { water.Value!.Data!.Id, power.Value.Data.Id }, period.Items.Select(item => item.Id).ToArray());
        Assert.Equal(new DateOnly(2026, 12, 1), period.Items[0].PaidOn);
        Assert.Equal(7m, (await owner.List(2026, 12, default)).Data!.TotalAmount);
        Assert.Equal(9m, (await other.List(2026, 11, default)).Data!.TotalAmount);
        var empty = (await owner.List(2026, 10, default)).Data!;
        Assert.Empty(empty.Items);
        Assert.Equal(0m, empty.TotalAmount);
    }

    [Fact]
    public async Task InvalidDefaultPaymentDateIsRejectedWithoutWrite()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();

        var result = await Controller(db, 11).Create(new(2026, 11, "ELECTRICITY", "EVN",
            DateOnly.MinValue, 1, null), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await db.SupplierExpenses.ToListAsync());
    }

    [Fact]
    public async Task MigrationPreservesOrdersAndMaintenanceTickets()
    {
        await using var db = Open();
        await db.GetService<IMigrator>().MigrateAsync("20261125143719_AddMaintenanceTickets");
        var product = new UtilityProduct { Name = "Nước bình", StockQuantity = 3 };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ServiceOrders (UtilityProductId,TenantUserId,LandlordId,ContractId,RoomId,Quantity,UnitPrice,TotalAmount,CreatedAt,IsDeleted) VALUES ({product.Id},0,0,0,0,2,'0','0','2026-11-01',0)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO MaintenanceTickets (TenantUserId,ContractId,RoomId,LandlordId,Description,Location,Status,CreatedAt,IsDeleted) VALUES (0,0,0,0,'Rò nước','','OPEN','2026-11-01',0)");

        await db.Database.MigrateAsync();

        Assert.Equal(3, (await db.UtilityProducts.SingleAsync()).StockQuantity);
        Assert.Equal(2, (await db.ServiceOrders.SingleAsync()).Quantity);
        Assert.Equal("UNPAID", (await db.ServiceOrders.SingleAsync()).PaymentStatus);
        Assert.Null((await db.ServiceOrders.SingleAsync()).UnitCost);
        Assert.Null((await db.ServiceOrders.SingleAsync()).PaidAt);
        Assert.Null((await db.MaintenanceTickets.SingleAsync()).BilledInvoiceId);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal("Rò nước", (await db.MaintenanceTickets.SingleAsync()).Description);
        Assert.Empty(await db.SupplierExpenses.ToListAsync());
    }

    private CommerceDbContext Open() => new(new DbContextOptionsBuilder<CommerceDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False").Options);

    private static SupplierExpensesController Controller(CommerceDbContext db, long ownerId) => new(db)
    {
        ControllerContext = new()
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, ownerId.ToString())], "Test"))
            }
        }
    };

    public void Dispose() => File.Delete(database);
}
