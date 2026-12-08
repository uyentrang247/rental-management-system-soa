using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Controllers;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class ProfitReportTests
{
    [Fact]
    public async Task ReportFiltersOwnerPeriodAndVietnamMonthBoundary()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new CommerceDbContext(new DbContextOptionsBuilder<CommerceDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var product = new UtilityProduct { Name = "Test", LandlordId = 1 };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync();
        db.ServiceOrders.AddRange(
            new ServiceOrder { UtilityProductId = product.Id, LandlordId = 1, TotalAmount = 100, CreatedAt = new DateTime(2026, 11, 30, 17, 0, 0) },
            new ServiceOrder { UtilityProductId = product.Id, LandlordId = 1, TotalAmount = 40, CreatedAt = new DateTime(2026, 12, 31, 16, 59, 59) },
            new ServiceOrder { UtilityProductId = product.Id, LandlordId = 2, TotalAmount = 900, CreatedAt = new DateTime(2026, 12, 1) },
            new ServiceOrder { UtilityProductId = product.Id, LandlordId = 1, TotalAmount = 500, CreatedAt = new DateTime(2026, 12, 31, 17, 0, 0) });
        db.SupplierExpenses.AddRange(
            new SupplierExpense { LandlordId = 1, Year = 2026, Month = 12, Amount = 30 },
            new SupplierExpense { LandlordId = 2, Year = 2026, Month = 12, Amount = 999 });
        await db.SaveChangesAsync();
        var controller = new ProfitController(db)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
            { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "LANDLORD")], "test")) } }
        };
        var report = (await controller.Get(2026, 12, default)).Value!.Data!;
        Assert.Equal(2, report.OrderCount);
        Assert.Equal(140, report.OrderValue);
        Assert.Equal(30, report.SupplierExpenses);
        Assert.Equal(110, report.Difference);
    }
}
