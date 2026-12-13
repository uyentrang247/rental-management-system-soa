using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Controllers;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class OrderHistoryTests
{
    [Fact]
    public async Task UnpaidOldestOrderRemainsReachableBeyondTwoHundredNewerOrders()
    {
        await using var db = new CommerceDbContext(new DbContextOptionsBuilder<CommerceDbContext>().UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        db.UtilityProducts.Add(new UtilityProduct { Id = 1, LandlordId = 1, Name = "Test" });
        await db.SaveChangesAsync();
        db.ServiceOrders.AddRange(Enumerable.Range(1, 205).Select(id => new ServiceOrder
        {
            Id = id, LandlordId = 1, UtilityProductId = 1, PaymentStatus = id == 1 ? "UNPAID" : "PAID"
        }));
        db.ServiceOrders.Add(new ServiceOrder { Id = 206, LandlordId = 2, UtilityProductId = 1 });
        db.ServiceOrders.Add(new ServiceOrder { Id = 207, LandlordId = 1, UtilityProductId = 1, IsDeleted = true });
        await db.SaveChangesAsync();
        var controller = new OrderCollectionsController(db)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1") }, "test")) } }
        };
        async Task<JsonElement> Page(int page, string? status = null)
        {
            var response = Assert.IsType<OkObjectResult>(await controller.Paged(default, page, 20, status));
            return JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("data");
        }
        var oldest = await Page(11);
        Assert.Equal(205, oldest.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, oldest.GetProperty("items").EnumerateArray().Last().GetProperty("id").GetInt64());
        var unpaid = await Page(1, "UNPAID");
        Assert.Equal(1, unpaid.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, unpaid.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.IsType<BadRequestResult>(await controller.Paged(default, 1, 51));
        Assert.IsType<BadRequestResult>(await controller.Paged(default, 1, 20, "INVALID"));
    }
}
