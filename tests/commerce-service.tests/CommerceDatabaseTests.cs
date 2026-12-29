using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Controllers;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Models.Entities;
using RentalManagement.Services.Commerce.Services;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class CommerceDatabaseTests : IDisposable
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"commerce-{Guid.NewGuid():N}.db");

    private CommerceDbContext Open() => new(new DbContextOptionsBuilder<CommerceDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False").Options);

    [Fact]
    public async Task LandlordCanListAndEditOnlyOwnProducts()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var owner = Controller(db, 1);
        var other = Controller(db, 2);
        var created = await owner.Create(new("Nước bình", 20000, 10000, 5), default);
        Assert.Single((await owner.List(default)).Data!);
        Assert.Empty((await other.List(default)).Data!);
        Assert.IsType<NotFoundObjectResult>((await other.Update(created.Data!.Id,
            new("Nước bình", 1, 1, 1), default)).Result);
        var updated = await owner.Update(created.Data.Id, new("Nước bình", 22000, 11000, 4), default);
        Assert.Equal(4, updated.Value!.Data!.StockQuantity);
    }

    [Theory]
    [InlineData("", 0, 0, 0)]
    [InlineData("Nước bình", -1, 0, 0)]
    [InlineData("Nước bình", 0, -1, 0)]
    [InlineData("Nước bình", 0, 0, -1)]
    public void InvalidProductDataFailsValidation(string name, int price, int cost, int quantity)
    {
        var values = new object[] { name, (decimal)price, (decimal)cost, quantity };
        var parameters = typeof(ProductRequest).GetConstructors().Single().GetParameters();
        Assert.Contains(parameters.Select((parameter, index) =>
            parameter.GetCustomAttributes(false).OfType<ValidationAttribute>()
                .All(attribute => attribute.IsValid(values[index]))), valid => !valid);
    }

    [Fact]
    public async Task OrderStoresPriceAndRejectsExcessOrOtherLandlord()
    {
        var productId = await SeedAsync(5);
        await using var db = Open();
        var service = new OrderService(db);

        var ordered = await service.PlaceAsync(7, Contract(1), new(4, productId, 2), default);
        Assert.Equal(40000m, ordered.Data!.TotalAmount);
        Assert.Equal(21, ordered.Data.RoomId);
        Assert.Equal(409, (await service.PlaceAsync(7, Contract(1), new(4, productId, 4), default)).StatusCode);
        Assert.Equal(404, (await service.PlaceAsync(7, Contract(2), new(4, productId, 1), default)).StatusCode);

        Assert.Equal(3, (await db.UtilityProducts.SingleAsync()).StockQuantity);
        Assert.Equal(20000m, (await db.ServiceOrders.SingleAsync()).UnitPrice);
        Assert.Equal(10000m, (await db.ServiceOrders.SingleAsync()).UnitCost);
        Assert.Equal("UNPAID", (await db.ServiceOrders.SingleAsync()).PaymentStatus);
    }

    [Fact]
    public async Task ConcurrentOrdersCanOnlyBuyLastItemOnce()
    {
        var productId = await SeedAsync(1);
        async Task<int> PlaceAsync(long userId)
        {
            await using var db = Open();
            return (await new OrderService(db).PlaceAsync(userId, Contract(1), new(4, productId, 1), default)).StatusCode;
        }

        var results = await Task.WhenAll(Task.Run(() => PlaceAsync(7)), Task.Run(() => PlaceAsync(8)));
        Assert.Equal(new[] { 200, 409 }, results.Order().ToArray());
        await using var db = Open();
        Assert.Equal(0, (await db.UtilityProducts.SingleAsync()).StockQuantity);
        Assert.Single(await db.ServiceOrders.ToListAsync());
    }

    [Fact]
    public async Task FailedOrderInsertRollsBackStock()
    {
        var productId = await SeedAsync(5);
        await using var db = Open();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_order BEFORE INSERT ON ServiceOrders
            BEGIN SELECT RAISE(ABORT, 'simulated write failure'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            new OrderService(db).PlaceAsync(7, Contract(1), new(4, productId, 2), default));

        Assert.Equal(5, (await db.UtilityProducts.SingleAsync()).StockQuantity);
        Assert.Empty(await db.ServiceOrders.ToListAsync());
    }

    [Fact]
    public async Task MigrationUpgradesExistingEmptySqliteDatabase()
    {
        await using var db = Open();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 42;");
        await db.Database.CloseConnectionAsync();
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();

        Assert.Empty(await db.UtilityProducts.ToListAsync());
        Assert.Empty(await db.ServiceOrders.ToListAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    private async Task<long> SeedAsync(int stock)
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var product = new UtilityProduct
        {
            LandlordId = 1, Name = "Nước bình", UnitPrice = 20000, CostPrice = 10000, StockQuantity = stock
        };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    private static TenantContract Contract(long landlordId) =>
        new(4, landlordId, 21, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1), "ACTIVE");

    private static UtilityProductsController Controller(CommerceDbContext db, long landlordId) =>
        new(db)
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, landlordId.ToString())], "Test"))
                }
            }
        };

    public void Dispose() => File.Delete(database);
}
