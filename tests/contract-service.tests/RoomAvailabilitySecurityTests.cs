using System.Net;
using System.Net.Http.Json;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

public class RoomAvailabilitySecurityTests
{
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
        var account = await new ExternalServiceClient(new Factory(client)).ProvisionTenantAccountAsync(
            new RentalManagement.Services.Contract.Models.DTOs.ProvisionTenantRequest
                { TenantId = 1, FullName = "Test", PhoneNumber = "0900000001" });
        Assert.Equal(accepted, account is not null);
    }
    [Theory]
    [InlineData(401)]
    [InlineData(503)]
    public async Task ProvisionFailure_DoesNotInventTenantAccount(int status)
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))))
            { BaseAddress = new Uri("http://auth.test") };
        var account = await new ExternalServiceClient(new Factory(client)).ProvisionTenantAccountAsync(
            new RentalManagement.Services.Contract.Models.DTOs.ProvisionTenantRequest
                { TenantId = 1, FullName = "Test", PhoneNumber = "0900000001" });
        Assert.Null(account);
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
        Assert.False(await service.UpdateRoomStatusAsync(99, "AVAILABLE"));
        Assert.False(await service.DeactivateTenantAccountAsync(99));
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
