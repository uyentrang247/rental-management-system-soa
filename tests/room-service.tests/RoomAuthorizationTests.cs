using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using RentalManagement.Services.Room.Common;
using Xunit;

namespace RentalManagement.Services.Room.Tests;

public class RoomAuthorizationTests(RoomApiFixture api) : IClassFixture<RoomApiFixture>
{
    [Fact]
    public async Task AnonymousGuestCanReserveOneRoomPerPhoneAndPublicMapRemainsAvailable()
    {
        using var map = await api.Client.GetAsync("/api/branches/map");
        Assert.Equal(HttpStatusCode.OK, map.StatusCode);

        using var first = await api.Client.PostAsJsonAsync("/api/rooms/1/reserve", new { fullName = "Khách Vãng Lai", phoneNumber = "0911111111" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Cùng SĐT (kể cả viết +84) không được giữ đồng thời 2 phòng
        using var second = await api.Client.PostAsJsonAsync("/api/rooms/4/reserve", new { fullName = "Khách Vãng Lai", phoneNumber = "+84911111111" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        // Dọn dẹp trạng thái giữ chỗ bằng Landlord chủ sở hữu chi nhánh 1
        using var release = await api.SendAsync(HttpMethod.Post, "/api/rooms/1/release-reservation", api.Token("LANDLORD", "2"));
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);
    }

    [Fact]
    public void UserContext_DoesNotTrustGatewayHeaders()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-User-Id"] = "1";
        http.Request.Headers["X-User-Role"] = "ADMIN";
        var user = UserContext.FromHttpContext(http);
        Assert.False(user.IsAuthenticated);
        Assert.False(user.IsAdmin);
        Assert.False(user.IsLandlord);
        Assert.Equal(0, user.UserId);
    }

    [Fact]
    public void UserContext_MissingClaimsDoesNotBecomeLandlord()
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([], "test"))
        };
        var user = UserContext.FromHttpContext(http);
        Assert.False(user.IsAuthenticated);
        Assert.Equal(0, user.UserId);
        Assert.False(user.IsLandlord);
    }

    [Theory]
    [InlineData("/api/rooms")]
    [InlineData("/api/branches")]
    [InlineData("/api/rooms/waitlist")]
    public async Task ForgedHeadersWithoutToken_Return401(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-User-Id", "1");
        request.Headers.Add("X-User-Role", "ADMIN");
        using var response = await api.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("missing-id")]
    [InlineData("zero-id")]
    [InlineData("negative-id")]
    public async Task InvalidToken_Returns401(string kind)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/rooms", api.Token(kind: kind));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("ADMIN")]
    [InlineData("LANDLORD")]
    [InlineData("TENANT")]
    public async Task RecognizedRole_CanReadRooms(string role)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/rooms", api.Token(role));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnknownRole_CannotReadRooms()
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/rooms", api.Token("OTHER"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Tenant_CannotCreateBranchOrReadWaitlist()
    {
        using var create = await api.SendAsync(HttpMethod.Post, "/api/branches", api.Token("TENANT"), new { name = "Forbidden" });
        using var waitlist = await api.SendAsync(HttpMethod.Get, "/api/rooms/waitlist", api.Token("TENANT"));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, waitlist.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/rooms")]
    [InlineData("PUT", "/api/rooms/1")]
    [InlineData("PATCH", "/api/rooms/1/status")]
    [InlineData("DELETE", "/api/rooms/1")]
    [InlineData("PATCH", "/api/rooms/waitlist/1/status")]
    [InlineData("POST", "/api/branches")]
    [InlineData("PUT", "/api/branches/1")]
    [InlineData("DELETE", "/api/branches/1")]
    public async Task EveryManagementEndpoint_RejectsAnonymousAndTenant(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { })
        };
        using var anonymous = await api.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var tenant = await api.SendAsync(new HttpMethod(method), path, api.Token("TENANT"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, tenant.StatusCode);
    }

    [Fact]
    public async Task Landlord_CannotUseHeadersToAccessAnotherOwnersBranch()
    {
        using var own = await api.SendAsync(HttpMethod.Get, "/api/branches/1", api.Token("LANDLORD", "2"));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/branches/1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", api.Token("LANDLORD", "999"));
        request.Headers.Add("X-User-Role", "ADMIN");
        request.Headers.Add("X-User-Id", "2");
        using var response = await api.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

public sealed class RoomApiFixture() : RentalManagement.Tests.ServiceApiFixture("room-service", "RentalManagement.Services.Room")
{
    private Microsoft.AspNetCore.Builder.WebApplication? auth;
    protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    {
        ["ServiceUrls:AuthService"] = auth!.Urls.Single()
    };
    protected override async Task SeedAsync()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        auth = builder.Build();
        auth.MapGet("/api/auth/verify", () => new { success = true, data = new { valid = true } });
        await auth.StartAsync();
    }
    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (auth is not null) { await auth.DisposeAsync(); auth = null; }
    }
}
