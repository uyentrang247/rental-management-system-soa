using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class RentalLifecycleTests
{
    [Fact]
    public async Task RealServices_CreateActivateInvoicePayAndTerminate_UsingTemporaryDatabases()
    {
        using var reserve = new TcpListener(IPAddress.Loopback, 0);
        reserve.Start();
        var contractUrl = $"http://127.0.0.1:{((IPEndPoint)reserve.LocalEndpoint).Port}";
        reserve.Stop();
        var services = new List<ServiceApiFixture>();
        try
        {
            async Task<ConfiguredService> Start(string folder, string assembly, Dictionary<string, string>? settings = null)
            {
                var host = new ConfiguredService(folder, assembly, settings ?? []);
                services.Add(host);
                await host.InitializeAsync();
                return host;
            }
            var room = await Start("room-service", "Room");
            var auth = await Start("auth-service", "Auth");
            var billing = await Start("billing-service", "Billing", new()
            {
                ["ServiceUrls:RoomService"] = room.Client.BaseAddress!.ToString(),
                ["ServiceUrls:ContractService"] = contractUrl
            });
            var contracts = await Start("contract-service", "Contract", new()
            {
                ["urls"] = contractUrl,
                ["ServiceUrls:RoomService"] = room.Client.BaseAddress!.ToString(),
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
                ["ServiceUrls:BillingService"] = billing.Client.BaseAddress!.ToString()
            });
            var token = contracts.Token();
            async Task<JsonElement> Call(ServiceApiFixture host, string path, object? body = null)
            {
                using var response = await host.SendAsync(body is null ? HttpMethod.Get : HttpMethod.Post, path, token, body);
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.IsSuccessStatusCode, $"{path}: HTTP {(int)response.StatusCode}");
                using var json = JsonDocument.Parse(text);
                Assert.True(json.RootElement.GetProperty("success").GetBoolean(), $"{path}: unsuccessful envelope");
                return json.RootElement.GetProperty("data").Clone();
            }
            var newRoom = await Call(room, "/api/rooms", new { branchId = 1, roomCode = "E2E-ROOM", floor = 1,
                area = 20, basePrice = 2000000, depositAmount = 2000000, maxOccupants = 2 });
            var roomId = newRoom.GetProperty("id").GetInt64();
            var tenant = await Call(contracts, "/api/tenants", new { landlordId = 1, fullName = "Lifecycle test",
                identityCard = "998877665544", phoneNumber = "0909988776" });
            var draft = await Call(contracts, "/api/contracts", new { landlordId = 1, branchId = 1, roomId,
                tenantId = tenant.GetProperty("id").GetInt64(), startDate = DateTime.UtcNow.Date,
                endDate = DateTime.UtcNow.Date.AddMonths(6), monthlyRent = 2000000, depositAmount = 2000000 });
            var id = draft.GetProperty("id").GetInt64();
            await Call(contracts, $"/api/contracts/{id}/activate", new { });
            Assert.Equal("ACTIVE", (await Call(contracts, $"/api/contracts/{id}")).GetProperty("status").GetString());
            await Call(billing, "/api/meter-readings", new { roomId, roomCode = "E2E-ROOM", billingMonth = 12,
                billingYear = 2026, electricityOld = 0, electricityNew = 10, waterOld = 0, waterNew = 2 });
            var invoice = await Call(billing, "/api/invoices/generate", new { roomId, billingMonth = 12, billingYear = 2026 });
            using var blocked = await contracts.SendAsync(HttpMethod.Post, $"/api/contracts/{id}/terminate", token, new { });
            Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
            using var payment = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
            {
                Content = JsonContent.Create(new { invoiceId = invoice.GetProperty("id").GetInt64(),
                    amount = invoice.GetProperty("totalAmount").GetDecimal(), paymentMethod = "CASH" })
            };
            payment.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            payment.Headers.Add("IdempotencyKey", "lifecycle-payment");
            using var paid = await billing.Client.SendAsync(payment);
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            await Call(contracts, $"/api/contracts/{id}/terminate", new { actualEndDate = DateTime.UtcNow,
                finalElectricReading = 10, finalWaterReading = 2 });
            Assert.Equal("ENDED", (await Call(contracts, $"/api/contracts/{id}")).GetProperty("status").GetString());
            Assert.Equal("AVAILABLE", (await Call(room, $"/api/rooms/{roomId}")).GetProperty("status").GetString());
            var accounts = await Call(auth, "/api/auth/users");
            var account = accounts.EnumerateArray().Single(user => user.GetProperty("phone").GetString() == "0909988776");
            Assert.False(account.GetProperty("isActive").GetBoolean());
        }
        finally
        {
            var cleanupErrors = new List<Exception>();
            foreach (var host in services.AsEnumerable().Reverse())
            {
                try { await host.DisposeAsync(); }
                catch (Exception error) { cleanupErrors.Add(error); }
            }
            if (cleanupErrors.Count > 0) throw new AggregateException("Không thể dọn toàn bộ dịch vụ test.", cleanupErrors);
        }
    }

    private sealed class ConfiguredService(string folder, string assembly, Dictionary<string, string> settings)
        : ServiceApiFixture(folder, "RentalManagement.Services." + assembly)
    {
        protected override IReadOnlyDictionary<string, string> Settings => settings;
    }
}
