using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RentalManagement.Services.Contract.Data;

namespace RentalManagement.Services.Contract.Tests;

public class SoaRecoveryScenarioTests(FaultedContractFixture api) : IClassFixture<FaultedContractFixture>
{
    [Fact]
    public async Task FaultRecoveryAndRetryKeepSeparateCorrelatedTimelines()
    {
        var admin = api.Token();
        using var failed = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/activate", admin, new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        var failedId = failed.Headers.GetValues("X-Soa-Operation-Id").Single();
        using var detail = await api.SendAsync(HttpMethod.Get, $"/api/soa/operations/{failedId}", admin);
        var raw = await detail.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-only-secret", raw);
        using var json = JsonDocument.Parse(raw);
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("RECOVERY_REQUIRED", data.GetProperty("contractStatus").GetString());
        Assert.True(data.GetProperty("canRecover").GetBoolean());
        var steps = data.GetProperty("operation").GetProperty("steps").EnumerateArray().ToArray();
        Assert.Equal(new[] { "Auth", "Room", "Auth" }, steps.Select(s => s.GetProperty("service").GetString()));
        Assert.Equal(new[] { "SUCCEEDED", "FAILED", "FAILED" }, steps.Select(s => s.GetProperty("status").GetString()));
        Assert.Equal(new[] { 200, 503, 503 }, steps.Select(s => s.GetProperty("httpStatus").GetInt32()));
        Assert.All(api.Correlations, correlation => Assert.Equal(failedId, correlation));
        api.FailRoom = false;
        api.FailAccountLock = false;
        string recoveryId;
        if (Environment.GetEnvironmentVariable("RENTAL_UI_PLAYWRIGHT_MODULE") is not null)
            recoveryId = await VerifyRecoveryInBrowser(failedId);
        else
        {
            using var recovery = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/recover?target=DRAFT", admin, new { });
            Assert.Equal(HttpStatusCode.OK, recovery.StatusCode);
            recoveryId = recovery.Headers.GetValues("X-Soa-Operation-Id").Single();
        }
        Assert.NotEqual(failedId, recoveryId);
        using var retry = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/activate", admin, new { });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        using var original = await api.SendAsync(HttpMethod.Get, $"/api/soa/operations/{failedId}", admin);
        using var originalJson = JsonDocument.Parse(await original.Content.ReadAsStringAsync());
        Assert.Equal("FAILED", originalJson.RootElement.GetProperty("data").GetProperty("operation").GetProperty("status").GetString());
        using var list = await api.SendAsync(HttpMethod.Get, "/api/soa/operations?contractId=1", admin);
        using var listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(3, listJson.RootElement.GetProperty("data").GetProperty("total").GetInt32());
    }

    private async Task<string> VerifyRecoveryInBrowser(string id)
    {
        var auth = new RentalManagement.Tests.ServiceApiFixture("auth-service", "RentalManagement.Services.Auth");
        MonitoringFrontendFixture? frontend = null;
        try
        {
            await auth.InitializeAsync();
            frontend = new MonitoringFrontendFixture(auth.Client.BaseAddress!.ToString(), api.Client.BaseAddress!.ToString());
            await frontend.InitializeAsync();
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "RentalSystem.slnx"))) root = root.Parent;
            var start = new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root!.FullName };
            start.ArgumentList.Add(Path.Combine(root.FullName, "tests", "soa-monitor-smoke.cjs"));
            start.Environment["RENTAL_UI_BASE_URL"] = frontend.Client.BaseAddress!.ToString();
            start.Environment["RENTAL_SOA_OPERATION_ID"] = id;
            using var process = System.Diagnostics.Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
            var output = await stdout;
            Assert.True(process.ExitCode == 0, output + await stderr);
            var match = System.Text.RegularExpressions.Regex.Match(output, "RECOVERY_ID=([a-f0-9]{32})");
            Assert.True(match.Success, output);
            return match.Groups[1].Value;
        }
        finally
        {
            if (frontend is not null) await frontend.DisposeAsync();
            await auth.DisposeAsync();
        }
    }
    private sealed class MonitoringFrontendFixture(string auth, string contracts) : RentalManagement.Tests.ServiceApiFixture("frontend", "RentalManagement.Frontend")
    {
        protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
        { ["ServiceUrls:AuthService"] = auth, ["ServiceUrls:ContractService"] = contracts };
    }
}

public sealed class FaultedContractFixture : ContractApiFixture
{
    private WebApplication? peer;
    public bool FailRoom = true;
    public bool FailAccountLock = true;
    public List<string> Correlations { get; } = [];
    protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    { ["ServiceUrls:AuthService"] = peer!.Urls.Single(), ["ServiceUrls:RoomService"] = peer.Urls.Single() };
    protected override async Task SeedAsync()
    {
        await base.SeedAsync();
        await using (var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "service.db")};Pooling=False").Options))
        {
            (await db.TenancyContracts.FindAsync(1L))!.Status = "DRAFT";
            await db.SaveChangesAsync();
        }
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        peer = builder.Build();
        peer.MapGet("/api/auth/verify", () => new { success = true, data = new { valid = true } });
        peer.MapPost("/api/auth/provision-tenant", (HttpContext context) =>
        {
            Correlations.Add(context.Request.Headers["X-Correlation-Id"].ToString());
            return Results.Json(new { success = true, data = new { user = new { id = 101, username = "test" }, initialPassword = "test-only-secret" } });
        });
        peer.MapMethods("/api/rooms/{id}/status", ["PATCH"], (HttpContext context) =>
        {
            Correlations.Add(context.Request.Headers["X-Correlation-Id"].ToString());
            return Results.StatusCode(FailRoom ? 503 : 200);
        });
        peer.MapMethods("/api/auth/users/{id}/status", ["PATCH"], (HttpContext context) =>
        {
            Correlations.Add(context.Request.Headers["X-Correlation-Id"].ToString());
            return Results.StatusCode(FailAccountLock ? 503 : 200);
        });
        await peer.StartAsync();
    }
    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (peer is not null) { await peer.DisposeAsync(); peer = null; }
    }
}
