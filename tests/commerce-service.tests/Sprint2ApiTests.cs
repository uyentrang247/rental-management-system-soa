using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;
using RentalManagement.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Xunit;

namespace RentalManagement.Services.Commerce.Tests;

public class Sprint2ApiTests(Sprint2Fixture api) : IClassFixture<Sprint2Fixture>
{
    [Fact]
    public async Task OwnerOrderPagesAreCompleteAndIsolated()
    {
        var ids = new List<long>();
        for (var page = 1; page <= 2; page++)
        {
            using var response = await api.SendAsync(HttpMethod.Get, $"/api/commerce/orders/paged?page={page}&pageSize=1", api.Token("LANDLORD"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var data = json.RootElement.GetProperty("data");
            Assert.Equal(2, data.GetProperty("totalCount").GetInt32());
            ids.Add(data.GetProperty("items")[0].GetProperty("id").GetInt64());
        }
        Assert.Equal(new long[] { 2, 1 }, ids);
        using var invalid = await api.SendAsync(HttpMethod.Get, "/api/commerce/orders/paged?page=0", api.Token("LANDLORD"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var other = await api.SendAsync(HttpMethod.Get, "/api/commerce/orders/paged", api.Token("LANDLORD", "2"));
        using var otherJson = JsonDocument.Parse(await other.Content.ReadAsStringAsync());
        Assert.Equal(3, otherJson.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("id").GetInt64());
    }

    [Theory]
    [InlineData("productPage=0")]
    [InlineData("orderPage=-1")]
    [InlineData("pageSize=51")]
    public async Task MonitorRejectsInvalidPagination(string query)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/commerce/monitor?" + query, api.Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Theory]
    [InlineData("ADMIN", 200)]
    [InlineData("LANDLORD", 403)]
    [InlineData("TENANT", 403)]
    public async Task CommerceMonitorIsAdminOnlyAndDoesNotExposePrivateFinancialFields(string role, int expected)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/commerce/monitor?pageSize=1", api.Token(role));
        Assert.Equal(expected, (int)response.StatusCode);
        if (expected != 200) return;
        var text = await response.Content.ReadAsStringAsync();
        foreach (var field in new[] { "costPrice", "unitCost", "totalAmount", "netProfit", "supplierExpenses", "repairCost", "tenantCharge" })
            Assert.DoesNotContain('"' + field + '"', text);
        using var json = JsonDocument.Parse(text); var data = json.RootElement.GetProperty("data");
        Assert.Equal(1, data.GetProperty("productCount").GetInt32());
        Assert.Equal(3, data.GetProperty("orderCount").GetInt32());
        Assert.Single(data.GetProperty("orders").EnumerateArray());
        var firstId = data.GetProperty("orders")[0].GetProperty("id").GetInt64();
        using var next = await api.SendAsync(HttpMethod.Get, "/api/commerce/monitor?pageSize=1&orderPage=2", api.Token(role));
        using var nextJson = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
        Assert.NotEqual(firstId, nextJson.RootElement.GetProperty("data").GetProperty("orders")[0].GetProperty("id").GetInt64());
    }
    [Fact]
    public async Task PaidCollectionIsOwnerScopedConcurrentAndDoesNotRewriteReceiptTime()
    {
        var token = api.Token("LANDLORD");
        using var other = await api.SendAsync(HttpMethod.Post, "/api/commerce/orders/1/collect", api.Token("LANDLORD", "2"), new { });
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        using var oldOrder = await api.SendAsync(HttpMethod.Post, "/api/commerce/orders/2/collect", token, new { });
        Assert.Equal(HttpStatusCode.Conflict, oldOrder.StatusCode);
        using var tenant = await api.SendAsync(HttpMethod.Post, "/api/commerce/orders/1/collect", api.Token("TENANT"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, tenant.StatusCode);
        var results = await Task.WhenAll(Enumerable.Range(0,2).Select(_ => api.SendAsync(HttpMethod.Post, "/api/commerce/orders/1/collect", token, new { })));
        foreach (var result in results) { using (result) Assert.Equal(HttpStatusCode.OK, result.StatusCode); }
        async Task<string> ReceiptTime()
        {
            using var list = await api.SendAsync(HttpMethod.Get, "/api/commerce/orders", token);
            using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
            var orders = json.RootElement.GetProperty("data").EnumerateArray().ToList();
            Assert.DoesNotContain(orders, o => o.GetProperty("id").GetInt64() == 3);
            return orders.Single(o => o.GetProperty("id").GetInt64() == 1).GetProperty("paidAt").GetString()!;
        }
        var first = await ReceiptTime();
        using var retry = await api.SendAsync(HttpMethod.Post, "/api/commerce/orders/1/collect", token, new { });
        Assert.Equal(first, await ReceiptTime());
    }

    [Fact]
    public async Task ProfitForwardsEachCallersTokenAndFailsWhenBillingIsUnavailable()
    {
        var tokens = new[] { api.Token("LANDLORD"), api.Token("LANDLORD", "2") };
        foreach (var token in tokens)
        {
            using var result = await api.SendAsync(HttpMethod.Get, "/api/commerce/profit?year=2026&month=12", token);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
        Assert.Equal(tokens.Select(t => "Bearer " + t), api.ForwardedTokens.ToArray());
        api.FailBilling = true;
        try
        {
            using var result = await api.SendAsync(HttpMethod.Get, "/api/commerce/profit?year=2026&month=12", tokens[0]);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        }
        finally { api.FailBilling = false; }
    }

    [Theory]
    [InlineData("/api/commerce/maintenance-tickets/unbilled-charges?contractId=0")]
    [InlineData("/api/commerce/profit?year=2026&month=13")]
    public async Task InvalidFiltersReturn400(string path)
    {
        using var result = await api.SendAsync(HttpMethod.Get, path, api.Token("LANDLORD"));
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task InvalidInvoiceIdCannotConsumeCharge(long invoiceId)
    {
        using var result = await api.SendAsync(HttpMethod.Patch, "/api/commerce/maintenance-tickets/3/mark-billed", api.Token("LANDLORD"), new { invoiceId });
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }
    [Fact]
    public async Task SupplierUpdateAndDeleteAreOwnerScopedAndSoftDeleted()
    {
        var body = new { year = 2026, month = 12, category = "WATER", supplierName = " Nước ", paidOn = "2026-12-10", amount = 150000, note = "điều chỉnh" };
        using var denied = await api.SendAsync(HttpMethod.Put, "/api/commerce/supplier-expenses/1", api.Token("LANDLORD", "2"), body);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var updated = await api.SendAsync(HttpMethod.Put, "/api/commerce/supplier-expenses/1", api.Token("LANDLORD"), body);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var json = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal(150000, json.RootElement.GetProperty("data").GetProperty("amount").GetInt64());
        using var deleted = await api.SendAsync(HttpMethod.Delete, "/api/commerce/supplier-expenses/1", api.Token("LANDLORD"));
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using var again = await api.SendAsync(HttpMethod.Put, "/api/commerce/supplier-expenses/1", api.Token("LANDLORD"), body);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task ChargesFilterContractOwnerAndMarkIsIdempotentUnderConcurrentRequests()
    {
        var token = api.Token("LANDLORD");
        using var response = await api.SendAsync(HttpMethod.Get, "/api/commerce/maintenance-tickets/unbilled-charges?contractId=11", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new long[] { 1 }, json.RootElement.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("ticketId").GetInt64()));
        using var forbidden = await api.SendAsync(HttpMethod.Patch, "/api/commerce/maintenance-tickets/1/mark-billed", api.Token("LANDLORD", "2"), new { invoiceId = 1 });
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        var requests = new long[] { 501, 502 }.Select(id => api.SendAsync(HttpMethod.Patch, "/api/commerce/maintenance-tickets/1/mark-billed", token, new { invoiceId = id }));
        var results = await Task.WhenAll(requests);
        try
        {
            Assert.Equal(new[] { 200, 409 }, results.Select(r => (int)r.StatusCode).Order());
            var winner = results[0].IsSuccessStatusCode ? 501 : 502;
            using var retry = await api.SendAsync(HttpMethod.Patch, "/api/commerce/maintenance-tickets/1/mark-billed", token, new { invoiceId = winner });
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        }
        finally { foreach (var result in results) result.Dispose(); }
        using var list = await api.SendAsync(HttpMethod.Get, "/api/commerce/maintenance-tickets/unbilled-charges?contractId=11", token);
        using var after = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Empty(after.RootElement.GetProperty("data").EnumerateArray());
    }

    [Theory]
    [InlineData("TENANT", "/api/commerce/maintenance-tickets/unbilled-charges?contractId=11")]
    [InlineData("TENANT", "/api/commerce/profit?year=2026&month=12")]
    [InlineData("ADMIN", "/api/commerce/profit?year=2026&month=12")]
    [InlineData("ADMIN", "/api/commerce/supplier-expenses?year=2026&month=12")]
    [InlineData("TENANT", "/api/commerce/orders")]
    public async Task PrivateEndpointsRejectWrongRole(string role, string path)
    {
        using var result = await api.SendAsync(HttpMethod.Get, path, api.Token(role));
        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
    }
}

public class Sprint2Fixture() : ServiceApiFixture("commerce-service", "RentalManagement.Services.Commerce")
{
    private WebApplication? billing;
    public bool FailBilling;
    public ConcurrentQueue<string> ForwardedTokens { get; } = new();
    protected override IReadOnlyDictionary<string,string> Settings => new Dictionary<string,string> { ["ServiceUrls:BillingService"] = billing!.Urls.Single() };
    protected override async Task SeedAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        billing = builder.Build();
        billing.MapGet("/api/billing/income", (HttpContext context) =>
        {
            ForwardedTokens.Enqueue(context.Request.Headers.Authorization.ToString());
            return FailBilling ? Results.StatusCode(503) : Results.Json(new { success = true, data = Array.Empty<object>() });
        });
        await billing.StartAsync();
        Directory.CreateDirectory(directory);
        await using var db = new CommerceDbContext(new DbContextOptionsBuilder<CommerceDbContext>().UseSqlite($"Data Source={Path.Combine(directory, "service.db")};Pooling=False").Options);
        await db.Database.MigrateAsync();
        db.SupplierExpenses.Add(new SupplierExpense { Id = 1, LandlordId = 1, Amount = 100000, Year = 2026, Month = 12, PaidOn = new(2026,12,1) });
        db.UtilityProducts.Add(new UtilityProduct { Id = 1, LandlordId = 1, Name = "Test" });
        await db.SaveChangesAsync();
        db.ServiceOrders.AddRange(
            new ServiceOrder { Id = 1, UtilityProductId = 1, LandlordId = 1, Quantity = 2, TotalAmount = 100, UnitCost = 10 },
            new ServiceOrder { Id = 2, UtilityProductId = 1, LandlordId = 1, Quantity = 2, TotalAmount = 100 },
            new ServiceOrder { Id = 3, UtilityProductId = 1, LandlordId = 2, Quantity = 2, TotalAmount = 100, UnitCost = 10 });
        db.MaintenanceTickets.AddRange(
            new MaintenanceTicket { Id = 1, LandlordId = 1, ContractId = 11, Status = "RESOLVED", RepairCost = 100, TenantCharge = 30 },
            new MaintenanceTicket { Id = 2, LandlordId = 2, ContractId = 11, Status = "RESOLVED", RepairCost = 100, TenantCharge = 30 },
            new MaintenanceTicket { Id = 3, LandlordId = 1, ContractId = 12, Status = "RESOLVED", RepairCost = 100, TenantCharge = 30 },
            new MaintenanceTicket { Id = 4, LandlordId = 1, ContractId = 11, Status = "OPEN", TenantCharge = 30 },
            new MaintenanceTicket { Id = 5, LandlordId = 1, ContractId = 11, Status = "RESOLVED", TenantCharge = 0 });
        await db.SaveChangesAsync();
    }
    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (billing is not null) await billing.DisposeAsync();
    }
}
