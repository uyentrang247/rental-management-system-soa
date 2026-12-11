using System.Net;
using System.Text.Json;

namespace RentalManagement.Services.Contract.Tests;

public class SoaMonitoringTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    [Fact]
    public async Task OwnershipRejectionIsRecordedAs403NotSuccess()
    {
        using var action = await api.SendAsync(HttpMethod.Post, "/api/contracts/2/activate", api.Token("LANDLORD", "1"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, action.StatusCode);
        var id = action.Headers.GetValues("X-Soa-Operation-Id").Single();
        using var response = await api.SendAsync(HttpMethod.Get, $"/api/soa/operations/{id}", api.Token());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(403, json.RootElement.GetProperty("data").GetProperty("operation").GetProperty("httpStatus").GetInt32());
    }
    [Theory]
    [InlineData("LANDLORD", 403)]
    [InlineData("TENANT", 403)]
    [InlineData("ADMIN", 200)]
    public async Task MonitoringIsAdminOnly(string role, int expected)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/soa/operations", api.Token(role));
        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Fact]
    public async Task FailedActionCreatesDurableRecordAndCorrelationHeader()
    {
        using var action = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/activate", api.Token(), new { });
        Assert.Equal(HttpStatusCode.BadRequest, action.StatusCode); // Seeded contract is already ACTIVE.
        var id = Assert.Single(action.Headers.GetValues("X-Soa-Operation-Id"));
        using var detail = await api.SendAsync(HttpMethod.Get, $"/api/soa/operations/{id}", api.Token());
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var json = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("FAILED", data.GetProperty("operation").GetProperty("status").GetString());
        Assert.Equal(1, data.GetProperty("operation").GetProperty("contractId").GetInt64());
        Assert.False(data.GetProperty("canRecover").GetBoolean());
        using var list = await api.SendAsync(HttpMethod.Get, "/api/soa/operations?status=FAILED&contractId=1", api.Token());
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }
}
