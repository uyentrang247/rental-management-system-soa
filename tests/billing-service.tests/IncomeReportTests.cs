using System.Net;
using System.Net.Http.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Billing.Tests;

public class IncomeReportTests(IncomeFixture api) : IClassFixture<IncomeFixture>
{
    [Theory]
    [InlineData("ADMIN", 403)]
    [InlineData("TENANT", 403)]
    [InlineData("LANDLORD", 503)]
    public async Task ReportIsPrivateAndNeverReturnsZeroWhenRoomVerificationFails(string role, int status)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/billing/income?year=2026", api.Token(role));
        Assert.Equal(status, (int)response.StatusCode);
    }
}

public class IncomeFixture() : ServiceApiFixture("billing-service", "RentalManagement.Services.Billing")
{
    protected override IReadOnlyDictionary<string,string> Settings => new Dictionary<string,string> { ["ServiceUrls:RoomService"] = "http://127.0.0.1:1" };
}
