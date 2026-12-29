using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using RentalManagement.Frontend.Controllers;
using RentalManagement.Frontend.Models;

namespace RentalManagement.Services.Contract.Tests;

public class BillingPortalTokenTests
{
    [Theory]
    [InlineData("ADMIN")]
    [InlineData("LANDLORD")]
    public async Task Meters_LoadsOptionsWithCallerTokenOnce(string role)
    {
        var handler = new OptionsHandler();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, false));
        var session = new Mock<ISession>();
        byte[]? token = Encoding.UTF8.GetBytes("test-only-token");
        byte[]? roleBytes = Encoding.UTF8.GetBytes(role);
        session.Setup(s => s.TryGetValue("AccessToken", out token)).Returns(true);
        session.Setup(s => s.TryGetValue("Role", out roleBytes)).Returns(true);
        var controller = new BillingController(factory.Object, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { Session = session.Object } }
        };
        var result = Assert.IsType<ViewResult>(await controller.Meters());
        var model = Assert.IsType<BillingPageViewModel>(result.Model);
        Assert.Single(model.Rooms);
        Assert.Single(model.ActiveContracts);
        Assert.Equal(1, handler.RoomCalls);
        Assert.All(handler.Tokens, value => Assert.Equal("Bearer test-only-token", value));
        Assert.False(handler.SpoofedRole);
    }

    private sealed class OptionsHandler : HttpMessageHandler
    {
        public int RoomCalls;
        public bool SpoofedRole;
        public List<string?> Tokens { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tokens.Add(request.Headers.Authorization?.ToString());
            SpoofedRole |= request.Headers.Contains("X-User-Role");
            if (request.RequestUri!.AbsolutePath == "/api/rooms") RoomCalls++;
            if (request.Headers.Authorization?.Parameter != "test-only-token")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            object body = request.RequestUri.AbsolutePath switch
            {
                "/api/rooms" => new { success = true, data = new { rooms = new[] { new { id = 1, roomCode = "TEST" } } } },
                "/api/contracts" => new { success = true, data = new[] { new { id = 1, roomId = 1, status = "ACTIVE" } } },
                _ => new { success = true, data = Array.Empty<object>() }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
