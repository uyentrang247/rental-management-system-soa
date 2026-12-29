using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using RentalManagement.Frontend.Controllers;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Services.Contract.Tests;

public class RoomAndCommercePortalTests
{
    [Theory]
    [InlineData("TENANT", 0)]
    [InlineData("LANDLORD", 1)]
    [InlineData("ADMIN", 1)]
    public async Task RoomsOnlyLoadsWaitlistForManagers(string role, int expected)
    {
        var (http, handler, api) = Client(role);
        var controller = new RoomsController(api) { ControllerContext = new() { HttpContext = http } };
        var result = Assert.IsType<ViewResult>(await controller.Index());
        var page = Assert.IsType<RoomDashboardViewModel>(result.Model);
        Assert.Null(page.ErrorMessage); Assert.Equal(1, page.Grid.TotalRooms);
        Assert.Equal(expected, handler.Paths.Count(p => p.StartsWith("/api/rooms/waitlist")));
        Assert.All(handler.Tokens, token => Assert.Equal("Bearer test-token", token));
    }

    [Theory]
    [InlineData(401, "Login")]
    [InlineData(403, "AccessDenied")]
    public async Task RoomAccessFailureDoesNotPretendServiceIsOffline(int status, string expected)
    {
        var (http, _, api) = Client("TENANT", status);
        var controller = new RoomsController(api) { ControllerContext = new() { HttpContext = http } };
        Assert.Equal(expected, Assert.IsType<RedirectToActionResult>(await controller.Index()).ActionName);
    }

    [Fact]
    public async Task AdminGetsReadOnlyMonitorInsteadOfTenantEmptyState()
    {
        var (http, handler, api) = Client("ADMIN");
        var controller = new CommerceController(api) { ControllerContext = new() { HttpContext = http } };
        var result = Assert.IsType<ViewResult>(await controller.Index(null, null));
        Assert.Equal("Monitor", result.ViewName);
        Assert.Single(handler.Paths); Assert.StartsWith("/api/commerce/monitor", handler.Paths[0]);
    }

    [Fact]
    public async Task LandlordDashboardUsesOwnedTenantProfilesInsteadOfSystemAccounts()
    {
        var (http, handler, api) = Client("LANDLORD");
        var controller = new DashboardController(api) { ControllerContext = new() { HttpContext = http } };
        var view = Assert.IsType<ViewResult>(await controller.Index());
        var model = Assert.IsType<DashboardSummaryViewModel>(view.Model);
        Assert.Equal(2, model.TenantCount);
        Assert.DoesNotContain("/api/dashboard/summary", handler.Paths);
    }

    [Fact]
    public async Task MissingOwnedTenantStatisticsShowsPartialDataWithoutGlobalFallback()
    {
        var (http, handler, api) = Client("LANDLORD", 503);
        var controller = new DashboardController(api) { ControllerContext = new() { HttpContext = http } };
        Assert.IsType<ViewResult>(await controller.Index());
        Assert.Equal(true, controller.ViewData["PartialData"]);
        Assert.DoesNotContain("/api/dashboard/summary", handler.Paths);
    }

    [Fact]
    public async Task AdminDashboardStillLoadsSystemAccounts()
    {
        var (http, handler, api) = Client("ADMIN");
        var controller = new DashboardController(api) { ControllerContext = new() { HttpContext = http } };
        var model = Assert.IsType<DashboardSummaryViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.Equal(17, model.TotalUsers);
        Assert.Contains("/api/dashboard/summary", handler.Paths);
        Assert.DoesNotContain("/api/tenants", handler.Paths);
    }

    [Fact]
    public void GlobalAccountStatisticsAreAdminOnly()
    {
        var attribute = Assert.Single(typeof(RentalManagement.Services.Auth.Controllers.DashboardController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        Assert.Equal("ADMIN", ((Microsoft.AspNetCore.Authorization.AuthorizeAttribute)attribute).Roles);
    }

    [Fact]
    public async Task ReverseGeocode_ReturnsNominatimAddress_WhenAvailable()
    {
        var (http, _, api) = Client("TENANT");
        var factory = new Mock<IHttpClientFactory>();
        var nominatimJson = """
            {
              "display_name": "170 An Dương Vương, Phường Nguyễn Văn Cừ, Quy Nhơn, Bình Định, Việt Nam",
              "address": { "house_number": "170", "road": "An Dương Vương" }
            }
            """;
        factory.Setup(f => f.CreateClient("Geocoding")).Returns(new HttpClient(new StubHttpHandler(HttpStatusCode.OK, nominatimJson))
        {
            BaseAddress = new Uri("https://nominatim.openstreetmap.org/")
        });

        var controller = new RoomsController(api, factory.Object) { ControllerContext = new() { HttpContext = http } };
        var ok = Assert.IsType<OkObjectResult>(await controller.ReverseGeocode(13.7587, 109.2185, "map"));
        var json = System.Text.Json.JsonSerializer.SerializeToElement(ok.Value);

        Assert.True(json.GetProperty("Success").GetBoolean());
        var data = json.GetProperty("Data");
        Assert.Equal("170 An Dương Vương, Phường Nguyễn Văn Cừ, Quy Nhơn, Bình Định, Việt Nam", data.GetProperty("displayName").GetString());
        Assert.Equal("170 An Dương Vương", data.GetProperty("shortName").GetString());
        Assert.True(data.GetProperty("resolved").GetBoolean());
        Assert.Equal("nominatim", data.GetProperty("provider").GetString());
    }

    [Fact]
    public async Task ReverseGeocode_FallsBackToPhoton_WhenNominatimFails()
    {
        var (http, _, api) = Client("TENANT");
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("Geocoding")).Returns(new HttpClient(new StubHttpHandler(HttpStatusCode.TooManyRequests, "{}"))
        {
            BaseAddress = new Uri("https://nominatim.openstreetmap.org/")
        });
        var photonJson = """
            {
              "features": [
                {
                  "properties": {
                    "name": "Đại học FPT Quy Nhơn",
                    "street": "Võ Nguyên Giáp",
                    "city": "Quy Nhơn",
                    "state": "Bình Định",
                    "country": "Việt Nam"
                  }
                }
              ]
            }
            """;
        factory.Setup(f => f.CreateClient("PhotonGeocoding")).Returns(new HttpClient(new StubHttpHandler(HttpStatusCode.OK, photonJson))
        {
            BaseAddress = new Uri("https://photon.komoot.io/")
        });

        var controller = new RoomsController(api, factory.Object) { ControllerContext = new() { HttpContext = http } };
        var ok = Assert.IsType<OkObjectResult>(await controller.ReverseGeocode(13.8041, 109.2192, "map"));
        var json = System.Text.Json.JsonSerializer.SerializeToElement(ok.Value);
        var data = json.GetProperty("Data");

        Assert.Equal("Đại học FPT Quy Nhơn, Võ Nguyên Giáp, Quy Nhơn, Bình Định, Việt Nam", data.GetProperty("displayName").GetString());
        Assert.Equal("Đại học FPT Quy Nhơn", data.GetProperty("shortName").GetString());
        Assert.True(data.GetProperty("resolved").GetBoolean());
        Assert.Equal("photon", data.GetProperty("provider").GetString());
    }

    [Fact]
    public async Task ReverseGeocode_ReturnsCleanMapFallbackAndRejectsInvalidCoords()
    {
        var (http, _, api) = Client("TENANT");
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient(new StubHttpHandler(HttpStatusCode.ServiceUnavailable, ""))
        {
            BaseAddress = new Uri("https://example.local/")
        });

        var controller = new RoomsController(api, factory.Object) { ControllerContext = new() { HttpContext = http } };

        Assert.IsType<BadRequestObjectResult>(await controller.ReverseGeocode(95, 109.2, "map"));

        var ok = Assert.IsType<OkObjectResult>(await controller.ReverseGeocode(13.7587, 109.2185, "map"));
        var json = System.Text.Json.JsonSerializer.SerializeToElement(ok.Value);
        var data = json.GetProperty("Data");
        Assert.StartsWith("Vị trí đã chọn", data.GetProperty("displayName").GetString());
        Assert.False(data.GetProperty("resolved").GetBoolean());
        Assert.Equal("fallback", data.GetProperty("provider").GetString());
    }

    private sealed class StubHttpHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }

    private static (DefaultHttpContext, PortalHandler, BackendApiClient) Client(string role, int? roomFailure = null)
    {
        var session = new Mock<ISession>();
        byte[]? roleBytes = Encoding.UTF8.GetBytes(role), tokenBytes = Encoding.UTF8.GetBytes("test-token");
        session.Setup(s => s.TryGetValue("Role", out roleBytes)).Returns(true);
        session.Setup(s => s.TryGetValue("AccessToken", out tokenBytes)).Returns(true);
        var http = new DefaultHttpContext { Session = session.Object };
        var handler = new PortalHandler(role, roomFailure);
        var api = new BackendApiClient(new HttpClient(handler), new HttpContextAccessor { HttpContext = http }, new ConfigurationBuilder().Build());
        return (http, handler, api);
    }

    private sealed class PortalHandler(string role, int? roomFailure) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        public List<string?> Tokens { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery; Paths.Add(path); Tokens.Add(request.Headers.Authorization?.ToString());
            if (path.StartsWith("/api/rooms/waitlist") && role == "TENANT") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            if ((path == "/api/rooms" || path == "/api/tenants") && roomFailure is int status) return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status));
            object data = path switch
            {
                "/api/dashboard/summary" => new { totalUsers = 17, activeUsers = 15, landlordCount = 3, tenantCount = 13 },
                "/api/tenants" => new[] { new { id = 1 }, new { id = 2 } },
                "/api/branches" => new[] { new { id = 1, name = "Test" } },
                "/api/rooms" => new { totalRooms = 1, rooms = new[] { new { id = 1, roomCode = "TEST-1" } } },
                _ when path.StartsWith("/api/commerce/monitor") => new { productCount = 1, orderCount = 1, products = Array.Empty<object>(), orders = Array.Empty<object>() },
                _ => Array.Empty<object>()
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { success = true, data }) });
        }
    }
}
