using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using RentalManagement.Security;
using Xunit;

namespace RentalManagement.Services.Room.Tests;

public class ActiveAccountTests
{
    [Theory]
    [InlineData(200, true, 200, true)]
    [InlineData(200, false, 401, false)]
    [InlineData(401, false, 401, false)]
    [InlineData(500, false, 503, false)]
    public async Task RequiresLiveAuthVerification(int authStatus, bool valid, int expectedStatus, bool expectedNext)
    {
        var nextCalled = false;
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "7")], "Bearer")) };
        context.Request.Headers.Authorization = "Bearer test-only";
        using var client = new HttpClient(new Handler(authStatus, valid)) { BaseAddress = new Uri("http://auth.test") };
        await new ActiveAccountMiddleware(_ => { nextCalled = true; return Task.CompletedTask; }).InvokeAsync(context, new Factory(client));
        Assert.Equal(expectedNext, nextCalled);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
    private sealed class Handler(int status, bool valid) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("Bearer test-only", request.Headers.Authorization!.ToString());
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = JsonContent.Create(new { success = true, data = new { valid } }) });
        }
    }
}
