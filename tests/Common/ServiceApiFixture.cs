using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace RentalManagement.Tests;

public class ServiceApiFixture(string serviceDirectory, string assemblyName) : IAsyncLifetime
{
    private const string Key = "room-authorization-test-key-at-least-32-bytes";
    protected readonly string directory = Path.Combine(Path.GetTempPath(), "rental-api-auth-" + Guid.NewGuid().ToString("N"));
    private Process? process;
    private WebApplication? verificationStub;
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        await SeedAsync();
        if (serviceDirectory != "auth-service" && !Settings.ContainsKey("ServiceUrls:AuthService"))
        {
            var stubBuilder = WebApplication.CreateSlimBuilder();
            stubBuilder.Logging.ClearProviders();
            stubBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            verificationStub = stubBuilder.Build();
            verificationStub.MapGet("/api/auth/verify", () => new { success = true, data = new { valid = true } });
            await verificationStub.StartAsync();
        }
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RentalSystem.slnx")))
            root = root.Parent;
        if (root is null) throw new InvalidOperationException("Repository root not found.");
        var configuration = GetType().Assembly.GetCustomAttributes(false)
            .OfType<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration;
        var projectDirectory = serviceDirectory == "frontend" ? Path.Combine(root.FullName, "frontend") : Path.Combine(root.FullName, "services", serviceDirectory);
        var dll = Path.Combine(projectDirectory, "bin", configuration, "net8.0", assemblyName + ".dll");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { dll, "--urls", $"http://127.0.0.1:{port}",
                     "--ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(directory, "service.db")}",
                     "--Jwt:Key", Key, "--Jwt:Issuer", "room-tests", "--Jwt:Audience", "room-tests" })
            start.ArgumentList.Add(argument);
        if (serviceDirectory == "frontend")
        {
            start.ArgumentList.Add("--contentRoot");
            start.ArgumentList.Add(projectDirectory);
        }
        foreach (var setting in Settings)
        {
            start.ArgumentList.Add("--" + setting.Key);
            start.ArgumentList.Add(setting.Value);
        }
        if (verificationStub is not null)
        {
            start.ArgumentList.Add("--ServiceUrls:AuthService");
            start.ArgumentList.Add(verificationStub.Urls.Single());
        }
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        process = Process.Start(start)!;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        Client = new HttpClient { BaseAddress = new Uri(Settings.TryGetValue("urls", out var url) ? url : $"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            var deadline = Stopwatch.StartNew();
            int? lastStatus = null;
            while (deadline.Elapsed < TimeSpan.FromSeconds(60))
            {
                if (process.HasExited) throw new InvalidOperationException("Service test host exited during startup.");
                try
                {
                    using var readiness = new HttpRequestMessage(HttpMethod.Get,
                        serviceDirectory == "frontend" ? "/Auth/Login" : "/api/health");
                    // Public health can succeed before JWT/Auth verification is ready.
                    if (serviceDirectory != "frontend") readiness.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
                    using var probeTimeout = new CancellationTokenSource(ReadinessProbeTimeout);
                    using var response = await Client.SendAsync(readiness, probeTimeout.Token);
                    lastStatus = (int)response.StatusCode;
                    if (response.IsSuccessStatusCode) return;
                }
                catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { }
                await Task.Delay(100);
            }
            throw new TimeoutException($"{serviceDirectory} did not become ready within 60s (last HTTP status: {lastStatus?.ToString() ?? "none"}).");
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    protected virtual TimeSpan ReadinessProbeTimeout => TimeSpan.FromSeconds(3);

    // Auth thật kiểm tra securityStamp của tài khoản; test nhiều dịch vụ cung cấp stamp từ auth.db tạm
    protected virtual string? SecurityStampFor(string userId) => null;

    protected virtual Task SeedAsync() => Task.CompletedTask;
    protected virtual IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>();

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await Client.SendAsync(request);
    }

    public string Token(string role = "ADMIN", string id = "1", string? kind = null)
    {
        static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new Dictionary<string, object>
        {
            ["iss"] = kind == "issuer" ? "wrong" : "room-tests",
            ["aud"] = kind == "audience" ? "wrong" : "room-tests",
            ["exp"] = now + (kind == "expired" ? -60 : 300),
            ["role"] = role
        };
        if (SecurityStampFor(id) is { } stamp) payload["securityStamp"] = stamp;
        if (kind != "missing-id") payload["sub"] = kind == "zero-id" ? "0" : kind == "negative-id" ? "-1" : id;
        var unsigned = Encode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}")) + "." + Encode(JsonSerializer.SerializeToUtf8Bytes(payload));
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(kind == "signature" ? Key + "wrong" : Key), Encoding.UTF8.GetBytes(unsigned));
        return unsigned + "." + Encode(signature);
    }

    public virtual async Task DisposeAsync()
    {
        Client?.Dispose();
        if (process is not null)
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            process.Dispose();
            process = null;
        }
        if (verificationStub is not null) { await verificationStub.DisposeAsync(); verificationStub = null; }
        // Windows có thể giữ handle WAL/SHM ngắn hạn sau khi tiến trình SQLite thoát.
        for (var attempt = 0; Directory.Exists(directory); attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                break;
            }
            catch (IOException ex) when (attempt < 6 && (ex.HResult & 0xffff) is 32 or 33)
            {
                await Task.Delay(50 * (1 << attempt));
            }
        }
    }
}
