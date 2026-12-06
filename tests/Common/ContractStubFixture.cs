using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace RentalManagement.Tests;

public class ContractStubFixture(string serviceDirectory, string assemblyName) : ServiceApiFixture(serviceDirectory, assemblyName)
{
    private WebApplication? stub;
    public ConcurrentQueue<string> ForwardedTokens { get; } = new();

    protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    {
        ["ServiceUrls:ContractService"] = stub!.Urls.Single(),
        ["ServiceUrls:RoomService"] = stub.Urls.Single()
    };

    protected override async Task SeedAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        stub = builder.Build();
        stub.MapGet("/api/rooms", (HttpContext context) => Results.Json(new
        {
            success = true, data = new { rooms = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
                .ReadJwtToken(context.Request.Headers.Authorization.ToString()[7..]).Subject == "1"
                ? new[] { new { id = 1 } } : Array.Empty<object>() }
        }));
        stub.MapGet("/api/contracts", (HttpContext context) =>
        {
            var header = context.Request.Headers.Authorization.ToString();
            ForwardedTokens.Enqueue(header);
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return Results.Unauthorized();
            return Results.Json(new
            {
                success = true,
                data = new[] { new { id = 11, landlordId = 1, roomId = 1, roomCode = "TEST-1",
                    monthlyRent = 3456000, status = "ACTIVE",
                    startDate = DateTime.UtcNow.AddDays(-1), endDate = DateTime.UtcNow.AddMonths(6),
                    tenant = new { fullName = "Test tenant", userId = 101 } } }
            });
        });
        stub.MapGet("/api/rooms/{id:long}", () => Results.Json(new
        {
            success = true, data = new { id = 1, roomCode = "TEST-1", basePrice = 2345000 }
        }));
        await stub.StartAsync();
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (stub is not null)
        {
            await stub.DisposeAsync();
            stub = null;
        }
    }
}
