using System.Net;
using System.Net.Http.Json;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

public class RoomAvailabilitySecurityTests
{
    [Theory]
    [InlineData(1, "TENANT", 101)]
    [InlineData(2, "TENANT", 0)]
    [InlineData(1, "LANDLORD", 0)]
    [InlineData(0, "TENANT", 0)]
    public async Task RecoveryLinksOnlyOneMatchingTenantAccount(int matches, string role, long expected)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { success = true, data = Enumerable.Range(0, matches).Select(i => new { id = 101+i, phone = "0900000001", role }) })
        }))) { BaseAddress = new("http://auth.test") };
        var resolved = await new ExternalServiceClient(new Factory(client)).FindTenantAccountAsync("0900000001");
        Assert.Equal(expected == 0 ? (long?)null : expected, resolved);
    }
    [Theory]
    [InlineData("OCCUPIED", false)]
    [InlineData("AVAILABLE", true)]
    public async Task RoomMutationCarriesLeaseIdentity(string status, bool release)
    {
        using var client = new HttpClient(new StubHandler(async request =>
        {
            var payload = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.Equal(77, payload.GetProperty("activeContractId").GetInt64());
            Assert.Equal(release, payload.GetProperty("releaseActiveContract").GetBoolean());
            Assert.Equal(status, payload.GetProperty("status").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK);
        })) { BaseAddress = new("http://room.test") };
        Assert.True(await new ExternalServiceClient(new Factory(client)).UpdateRoomStatusAsync(5, status, 77));
    }

    [Theory]
    [InlineData(408)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task RemoteServerFailuresAreUnknownNotRejected(int status)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)))) { BaseAddress = new("http://remote.test") };
        var service = new ExternalServiceClient(new Factory(client));
        await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.UpdateRoomStatusAsync(5, "OCCUPIED", 77));
        await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.DeactivateTenantAccountAsync(99));
        await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.ReactivateTenantAccountAsync(99));
    }
    [Theory]
    [InlineData(true, 77, true)]
    [InlineData(false, 77, false)]
    [InlineData(true, 0, false)]
    public async Task Provision_RequiresSuccessfulEnvelopeAndPositiveUserId(bool success, long userId, bool accepted)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { success, data = new { user = new { id = userId, username = "test" }, initialPassword = "test-only" } })
        }))) { BaseAddress = new Uri("http://auth.test") };
        var service = new ExternalServiceClient(new Factory(client));
        var request = new RentalManagement.Services.Contract.Models.DTOs.ProvisionTenantRequest
            { TenantId = 1, FullName = "Test", PhoneNumber = "0900000001" };
        if (success && userId <= 0)
            await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.ProvisionTenantAccountAsync(request));
        else Assert.Equal(accepted, await service.ProvisionTenantAccountAsync(request) is not null);
    }
    [Theory]
    [InlineData(401)]
    [InlineData(503)]
    public async Task ProvisionFailure_DoesNotInventTenantAccount(int status)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))))
            { BaseAddress = new Uri("http://auth.test") };
        var service = new ExternalServiceClient(new Factory(client));
        var request = new RentalManagement.Services.Contract.Models.DTOs.ProvisionTenantRequest { TenantId = 1, FullName = "Test", PhoneNumber = "0900000001" };
        if (status >= 500) await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.ProvisionTenantAccountAsync(request));
        else Assert.Null(await service.ProvisionTenantAccountAsync(request));
    }
    [Fact]
    public async Task Deactivate_UsesAuthStatusEndpointAndInactivePayload()
    {
        using var client = new HttpClient(new StubHandler(async request =>
        {
            Assert.Equal(HttpMethod.Patch, request.Method);
            Assert.Equal("/api/auth/users/77/status", request.RequestUri!.AbsolutePath);
            var payload = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.False(payload.GetProperty("isActive").GetBoolean());
            return new HttpResponseMessage(HttpStatusCode.OK);
        })) { BaseAddress = new Uri("http://auth.test") };
        Assert.True(await new ExternalServiceClient(new Factory(client)).DeactivateTenantAccountAsync(77));
    }
    [Fact]
    public async Task NetworkFailure_DoesNotReportRemoteMutationSuccess()
    {
        using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")))
            { BaseAddress = new Uri("http://offline.test") };
        var service = new ExternalServiceClient(new Factory(client));
        await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.UpdateRoomStatusAsync(99, "AVAILABLE", 10));
        await Assert.ThrowsAsync<UnknownRemoteOutcomeException>(() => service.DeactivateTenantAccountAsync(99));
    }
    [Theory]
    [InlineData(401)]
    [InlineData(500)]
    public async Task DebtLookup_FailureBlocksTermination(int status)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))))
            { BaseAddress = new Uri("http://billing.test") };
        Assert.True(await new ExternalServiceClient(new Factory(client)).HasUnpaidInvoicesAsync(99));
    }
    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task RoomLookup_FailedResponseNeverAuthorizesDraft(int status)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))))
            { BaseAddress = new Uri("http://room.test") };
        var service = new ExternalServiceClient(new Factory(client));
        var room = await service.CheckRoomAvailabilityAsync(99);
        Assert.False(room.IsAvailable);
    }

    [Fact]
    public async Task RoomLookup_NetworkFailureNeverAuthorizesDraft()
    {
        using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")))
            { BaseAddress = new Uri("http://room.test") };
        var room = await new ExternalServiceClient(new Factory(client)).CheckRoomAvailabilityAsync(99);
        Assert.False(room.IsAvailable);
    }

    [Theory]
    [InlineData("AVAILABLE", true)]
    [InlineData("OCCUPIED", false)]
    public async Task RoomLookup_UsesVerifiedRoomState(string status, bool expected)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { data = new { status, maxOccupants = 3, roomCode = "TEST-99" } })
        }))) { BaseAddress = new Uri("http://room.test") };
        var room = await new ExternalServiceClient(new Factory(client)).CheckRoomAvailabilityAsync(99);
        Assert.Equal(expected, room.IsAvailable);
        Assert.Equal("TEST-99", room.RoomCode);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }

    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
