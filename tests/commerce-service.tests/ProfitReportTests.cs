using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Controllers;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using RentalManagement.Services.Commerce.Services;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class ProfitReportTests
{
    [Fact]
    public async Task ReportUsesPaidDateVietnamOwnerSnapshotCostAndActualSupplierPaymentDate()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new CommerceDbContext(new DbContextOptionsBuilder<CommerceDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var product = new UtilityProduct { Name = "Test", LandlordId = 1, CostPrice = 999 };
        db.UtilityProducts.Add(product);
        await db.SaveChangesAsync();
        ServiceOrder Paid(long owner, decimal amount, DateTime paidAt) => new() { UtilityProductId = product.Id, LandlordId = owner, TotalAmount = amount, Quantity = 2, UnitCost = 10, PaymentStatus = "PAID", PaidAt = paidAt, CreatedAt = new DateTime(2026,1,1) };
        db.ServiceOrders.AddRange(
            Paid(1,100, new(2026,11,30,17,0,0)),
            Paid(1,40, new(2026,12,31,16,59,59)),
            Paid(2,900,new(2026,12,1)),
            Paid(1,500,new(2026,12,31,17,0,0)),
            new ServiceOrder { UtilityProductId = product.Id, LandlordId = 1, TotalAmount = 300, CreatedAt = new(2026,12,1) });
        db.SupplierExpenses.AddRange(
            new SupplierExpense { LandlordId = 1, Year = 2026, Month = 11, PaidOn = new(2026,12,1), Amount = 30 },
            new SupplierExpense { LandlordId = 1, Year = 2026, Month = 12, PaidOn = new(2027,1,1), Amount = 888 },
            new SupplierExpense { LandlordId = 2, Year = 2026, Month = 12, PaidOn = new(2026,12,1), Amount = 999 },
            new SupplierExpense { LandlordId = 1, PaidOn = new(2026,12,1), Amount = 777, IsDeleted = true });
        db.MaintenanceTickets.AddRange(
            new MaintenanceTicket { LandlordId = 1, Status = "RESOLVED", RepairCost = 100, TenantCharge = 70, UpdatedAt = new(2026,12,1) },
            new MaintenanceTicket { LandlordId = 2, Status = "RESOLVED", RepairCost = 999, UpdatedAt = new(2026,12,1) },
            new MaintenanceTicket { LandlordId = 1, Status = "IN_PROGRESS", RepairCost = 999, UpdatedAt = new(2026,12,1) });
        await db.SaveChangesAsync();
        var responseBody = new { success = true, data = new[] {
            new { id = 1, status = "PAID", paidAt = new DateTime(2026,11,30,17,0,0), roomCharge = 1000m, electricityCharge = 100m, waterCharge = 50m, totalAmount = 1200m, paidAmount = 1200m },
            new { id = 2, status = "PAID", paidAt = new DateTime(2026,12,1), roomCharge = 9000m, electricityCharge = 0m, waterCharge = 0m, totalAmount = 9000m, paidAmount = 1m }
        }};
        using var client = new HttpClient(new ResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(responseBody) })) { BaseAddress = new("http://billing.test") };
        var result = await Controller(db, client).Get(2026,12,default);
        var report = result.Value!.Data!;
        Assert.Equal(12, report.Months.Count);
        Assert.Equal(2, report.Selected.OrderCount);
        Assert.Equal(140, report.Selected.OrderValue);
        Assert.Equal(1150, report.Selected.BillingRevenue);
        Assert.Equal(40, report.Selected.CostOfGoods);
        Assert.Equal(30, report.Selected.SupplierExpenses);
        Assert.Equal(30, report.Selected.MaintenanceExpenses);
        Assert.Equal(1190, report.Selected.NetProfit);
    }

    [Theory]
    [InlineData(503, "{}")]
    [InlineData(200, "{\"success\":false,\"data\":[]}")]
    [InlineData(200, "{\"success\":true,\"data\":[{\"id\":1}]}")]
    [InlineData(200, "not json")]
    public async Task UnavailableOrMalformedBillingNeverBecomesZeroProfit(int status, string body)
    {
        using var client = new HttpClient(new ResponseHandler(() => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") })) { BaseAddress = new("http://billing.test") };
        var result = await new BillingIncomeClient(client).GetAsync(default);
        Assert.False(result.Success);
        Assert.Equal(503, result.StatusCode);
    }

    private static ProfitController Controller(CommerceDbContext db, HttpClient client) => new(db, new(client))
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
        { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "LANDLORD")], "test")) } }
    };
    private sealed class ResponseHandler(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response());
    }
}
