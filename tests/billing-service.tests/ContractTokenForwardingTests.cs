using System.Net;
using System.Text.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Billing.Tests;

public class ContractTokenForwardingTests(BillingForwardingFixture api) : IClassFixture<BillingForwardingFixture>
{
    [Fact]
    public async Task InvoiceCreation_ForwardsTokenAndUsesVerifiedContract()
    {
        var token = api.Token("LANDLORD", "1");
        using var meter = await api.SendAsync(HttpMethod.Post, "/api/meter-readings", token,
            new { roomId = 1, roomCode = "TEST-1", billingMonth = 12, billingYear = 2026,
                electricityOld = 0, electricityNew = 10, waterOld = 0, waterNew = 2 });
        Assert.True(meter.IsSuccessStatusCode, await meter.Content.ReadAsStringAsync());
        using var meterJson = JsonDocument.Parse(await meter.Content.ReadAsStringAsync());
        var meterId = meterJson.RootElement.GetProperty("data").GetProperty("id").GetInt64();
        var otherToken = api.Token("LANDLORD", "999");
        using var otherRead = await api.SendAsync(HttpMethod.Get, "/api/meter-readings/room/1", otherToken);
        Assert.Equal(HttpStatusCode.Forbidden, otherRead.StatusCode);
        using var otherEdit = await api.SendAsync(HttpMethod.Put, $"/api/meter-readings/{meterId}", otherToken,
            new { electricityOld = 0, electricityNew = 10, waterOld = 0, waterNew = 2 });
        Assert.Equal(HttpStatusCode.Forbidden, otherEdit.StatusCode);
        using var otherDelete = await api.SendAsync(HttpMethod.Delete, $"/api/meter-readings/{meterId}", otherToken);
        Assert.Equal(HttpStatusCode.Forbidden, otherDelete.StatusCode);
        using var invoice = await api.SendAsync(HttpMethod.Post, "/api/invoices/generate", token,
            new { roomId = 1, billingMonth = 12, billingYear = 2026 });
        Assert.Equal(HttpStatusCode.OK, invoice.StatusCode);
        using var json = JsonDocument.Parse(await invoice.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(11, data.GetProperty("contractId").GetInt64());
        Assert.Equal(3456000, data.GetProperty("roomCharge").GetDecimal());
        Assert.Equal(new[] { "Bearer " + token }, api.ForwardedTokens.ToArray());
        var invoiceId = data.GetProperty("id").GetInt64();
        using var otherOwner = await api.SendAsync(HttpMethod.Get, $"/api/invoices/{invoiceId}", api.Token("LANDLORD", "999"));
        Assert.Equal(HttpStatusCode.Forbidden, otherOwner.StatusCode);
        using var editOther = await api.SendAsync(HttpMethod.Put, $"/api/invoices/{invoiceId}", api.Token("LANDLORD", "999"), new { serviceCharge = 0 });
        Assert.Equal(HttpStatusCode.Forbidden, editOther.StatusCode);
        using var otherTenant = await api.SendAsync(HttpMethod.Get, $"/api/payments/invoice/{invoiceId}", api.Token("TENANT", "202"));
        Assert.Equal(HttpStatusCode.Forbidden, otherTenant.StatusCode);
        using var ownTenant = await api.SendAsync(HttpMethod.Get, $"/api/payments/invoice/{invoiceId}", api.Token("TENANT", "101"));
        Assert.Equal(HttpStatusCode.OK, ownTenant.StatusCode);
    }
}

public sealed class BillingForwardingFixture() : ContractStubFixture("billing-service", "RentalManagement.Services.Billing");
