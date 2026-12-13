using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class ServiceReadinessTests
{
    [Fact]
    public async Task FixtureWaitsForAuthenticatedDependencyBeforeStartingTests()
    {
        var fixture = new ReadyFixture();
        try
        {
            await fixture.InitializeAsync();
            Assert.True(fixture.VerificationCalls > 0, "Readiness must verify the authenticated path, not just public health.");
        }
        finally { await fixture.DisposeAsync(); }
    }

    private sealed class ReadyFixture() : ServiceApiFixture("commerce-service", "RentalManagement.Services.Commerce")
    {
        private WebApplication? peer;
        public int VerificationCalls;
        protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string> { ["ServiceUrls:AuthService"] = peer!.Urls.Single() };
        protected override async Task SeedAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
            peer = builder.Build();
            peer.MapGet("/api/auth/verify", () => { Interlocked.Increment(ref VerificationCalls); return new { success = true, data = new { valid = true } }; });
            await peer.StartAsync();
        }
        public override async Task DisposeAsync()
        {
            await base.DisposeAsync();
            if (peer is not null) { await peer.DisposeAsync(); peer = null; }
        }
    }
}
