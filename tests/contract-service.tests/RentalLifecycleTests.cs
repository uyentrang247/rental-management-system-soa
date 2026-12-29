using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

[Collection(MultiServiceCollection.Name)]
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
        string? authDatabase = null;
        try
        {
            async Task<ConfiguredService> Start(string folder, string assembly, Dictionary<string, string>? settings = null)
            {
                var host = new ConfiguredService(folder, assembly, settings ?? []) { AuthDatabase = authDatabase };
                services.Add(host);
                await host.InitializeAsync();
                if (folder == "auth-service") authDatabase = host.DatabasePath;
                return host;
            }
            // Auth cần gọi ngược contract-service để xác minh chủ trọ sở hữu HĐ khi LANDLORD khóa tài khoản khách lúc thanh lý
            var auth = await Start("auth-service", "Auth", new()
            {
                ["ServiceUrls:ContractService"] = contractUrl
            });
            var room = await Start("room-service", "Room", new()
            {
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString()
            });
            var billing = await Start("billing-service", "Billing", new()
            {
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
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
            var commerce = await Start("commerce-service", "Commerce", new()
            {
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
                ["ServiceUrls:BillingService"] = billing.Client.BaseAddress!.ToString(),
                ["ServiceUrls:ContractService"] = contractUrl
            });
            var rag = await Start("rag-service", "Rag", new()
            {
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
                ["ServiceUrls:ContractService"] = contractUrl,
                ["Ollama:BaseUrl"] = "http://127.0.0.1:1"
            });
            using var ragAlive = await rag.Client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, ragAlive.StatusCode);
            using var ragAliveJson = JsonDocument.Parse(await ragAlive.Content.ReadAsStringAsync());
            Assert.Equal("Alive", ragAliveJson.RootElement.GetProperty("status").GetString());
            var token = contracts.Token();
            if (Environment.GetEnvironmentVariable("RENTAL_UI_PLAYWRIGHT_MODULE") is not null)
            {
                var frontend = await Start("frontend", "Frontend", new()
                {
                    ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
                    ["ServiceUrls:RoomService"] = room.Client.BaseAddress!.ToString(),
                    ["ServiceUrls:ContractService"] = contractUrl,
                    ["ServiceUrls:BillingService"] = billing.Client.BaseAddress!.ToString()
                    , ["ServiceUrls:CommerceService"] = commerce.Client.BaseAddress!.ToString()
                    , ["ServiceUrls:RagService"] = rag.Client.BaseAddress!.ToString()
                });
                var repository = new DirectoryInfo(AppContext.BaseDirectory);
                while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "RentalSystem.slnx"))) repository = repository.Parent;
                foreach (var scriptName in new[] { "ui-smoke.cjs", "pnl-smoke.cjs", "contract-details-smoke.cjs" })
                {
                    var script = Path.Combine(repository!.FullName, "tests", scriptName);
                    var start = new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    start.ArgumentList.Add(script);
                    start.Environment["RENTAL_UI_BASE_URL"] = frontend.Client.BaseAddress!.ToString();
                    start.WorkingDirectory = repository.FullName;
                    using var browserTest = System.Diagnostics.Process.Start(start)!;
                    var browserOutput = browserTest.StandardOutput.ReadToEndAsync();
                    var browserError = browserTest.StandardError.ReadToEndAsync();
                    using var browserTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    try { await browserTest.WaitForExitAsync(browserTimeout.Token); }
                    catch (OperationCanceledException) { browserTest.Kill(entireProcessTree: true); throw new TimeoutException("Browser smoke test exceeded two minutes."); }
                    Assert.True(browserTest.ExitCode == 0, await browserOutput + await browserError);
                }
            }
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
            // Chi nhánh 1 thuộc chủ trọ 2 (chutro): HĐ phải cùng chủ để chủ trọ thanh lý & Billing thấy hóa đơn
            var tenant = await Call(contracts, "/api/tenants", new { landlordId = 2, fullName = "Lifecycle test",
                identityCard = "998877665544", phoneNumber = "0909988776" });
            var draft = await Call(contracts, "/api/contracts", new { landlordId = 2, branchId = 1, roomId,
                tenantId = tenant.GetProperty("id").GetInt64(), startDate = DateTime.UtcNow.Date,
                endDate = DateTime.UtcNow.Date.AddMonths(6), monthlyRent = 2000000, depositAmount = 2000000 });
            var id = draft.GetProperty("id").GetInt64();
            await Call(contracts, $"/api/contracts/{id}/deposit-receipts", new { amount = 2000000, method = "CASH" });
            await Call(contracts, $"/api/contracts/{id}/activate", new { });
            Assert.Equal(id, (await Call(room, $"/api/rooms/{roomId}")).GetProperty("activeContractId").GetInt64());
            using var manualRelease = await room.SendAsync(HttpMethod.Patch, $"/api/rooms/{roomId}/status", token, new { status = "AVAILABLE" });
            Assert.Equal(HttpStatusCode.Conflict, manualRelease.StatusCode);
            var activeContract = await Call(contracts, $"/api/contracts/{id}");
            var tenantToken = room.Token("TENANT", activeContract.GetProperty("tenant").GetProperty("userId").GetInt64().ToString());
            using var activeAccess = await room.SendAsync(HttpMethod.Get, "/api/rooms", tenantToken);
            Assert.Equal(HttpStatusCode.OK, activeAccess.StatusCode);
            using var activeCommerce = await commerce.SendAsync(HttpMethod.Get, "/api/commerce/contracts", tenantToken);
            Assert.Equal(HttpStatusCode.OK, activeCommerce.StatusCode);
            using var activeRag = await rag.SendAsync(HttpMethod.Post, "/api/rag/ask", tenantToken, new { question = "xyzabc" });
            Assert.Equal(HttpStatusCode.OK, activeRag.StatusCode);
            var ragDuringContractOutage = await Start("rag-service", "Rag", new()
            {
                ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString(),
                ["ServiceUrls:ContractService"] = "http://127.0.0.1:1",
                ["Ollama:BaseUrl"] = "http://127.0.0.1:1"
            });
            using var outageReply = await ragDuringContractOutage.SendAsync(HttpMethod.Post,"/api/rag/ask",tenantToken,new {question="Tôi ở phòng nào?"});
            Assert.Equal(HttpStatusCode.ServiceUnavailable,outageReply.StatusCode);
            using var outageJson = JsonDocument.Parse(await outageReply.Content.ReadAsStringAsync());
            Assert.Contains("gián đoạn",outageJson.RootElement.GetProperty("message").GetString());
            Assert.DoesNotContain("chưa có hợp đồng",outageJson.RootElement.GetProperty("message").GetString());
            using var outageAlive = await ragDuringContractOutage.Client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK,outageAlive.StatusCode);
            using var outageReady = await ragDuringContractOutage.Client.GetAsync("/api/health/ready");
            Assert.Equal(HttpStatusCode.ServiceUnavailable,outageReady.StatusCode);
            using var readyJson = JsonDocument.Parse(await outageReady.Content.ReadAsStringAsync());
            Assert.False(readyJson.RootElement.GetProperty("ready").GetBoolean());
            Assert.Equal("Unavailable",readyJson.RootElement.GetProperty("checks").GetProperty("contract").GetString());

            Assert.Equal("ACTIVE", (await Call(contracts, $"/api/contracts/{id}")).GetProperty("status").GetString());
            await Call(billing, "/api/meter-readings", new { roomId, roomCode = "E2E-ROOM", billingMonth = 12,
                billingYear = 2026, electricityOld = 0, electricityNew = 10, waterOld = 0, waterNew = 2 });
            var invoice = await Call(billing, "/api/invoices/generate", new { roomId, billingMonth = 12, billingYear = 2026 });
            var landlordToken = contracts.Token("LANDLORD", "2");
            var finalPeriod = new { actualEndDate = DateTime.UtcNow, finalElectricReading = 10, finalWaterReading = 2,
                waiveEarlyPenalty = true }; // chủ trọ miễn khoản trừ trả phòng trước hạn
            // Sprint 2 - 3.2: chỉ LANDLORD sở hữu HĐ được thanh lý
            using var adminTerminate = await contracts.SendAsync(HttpMethod.Post, $"/api/contracts/{id}/terminate", token, finalPeriod);
            Assert.Equal(HttpStatusCode.Forbidden, adminTerminate.StatusCode);
            // Chỉ số cuối không khớp kỳ đã chốt -> chặn
            using var blocked = await contracts.SendAsync(HttpMethod.Post, $"/api/contracts/{id}/terminate", landlordToken, new { });
            Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
            // Công nợ được lấy tự động từ Billing (hóa đơn chưa thanh toán) để tạm tính hoàn cọc
            using (var unpaidPreview = await contracts.SendAsync(HttpMethod.Get, $"/api/contracts/{id}/settlement", landlordToken))
            {
                Assert.Equal(HttpStatusCode.OK, unpaidPreview.StatusCode);
                using var previewJson = JsonDocument.Parse(await unpaidPreview.Content.ReadAsStringAsync());
                var data = previewJson.RootElement.GetProperty("data");
                Assert.True(data.GetProperty("debtAvailable").GetBoolean());
                Assert.Equal(invoice.GetProperty("totalAmount").GetDecimal(), data.GetProperty("unpaidDebt").GetDecimal());
                Assert.Equal(2000000 - invoice.GetProperty("totalAmount").GetDecimal(), data.GetProperty("refundAmount").GetDecimal());
            }
            // Khách thuê xem được bảng hoàn cọc của chính mình
            using (var tenantPreview = await contracts.SendAsync(HttpMethod.Get, $"/api/contracts/{id}/settlement", tenantToken))
                Assert.Equal(HttpStatusCode.OK, tenantPreview.StatusCode);
            using var payment = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
            {
                Content = JsonContent.Create(new { invoiceId = invoice.GetProperty("id").GetInt64(),
                    amount = invoice.GetProperty("totalAmount").GetDecimal(), paymentMethod = "CASH" })
            };
            payment.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            payment.Headers.Add("IdempotencyKey", "lifecycle-payment");
            using var paid = await billing.Client.SendAsync(payment);
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            var reportDate = DateTime.UtcNow.AddHours(7);
            using var pnl = await commerce.SendAsync(HttpMethod.Get, $"/api/commerce/profit?year={reportDate.Year}&month={reportDate.Month}", commerce.Token("LANDLORD", "2"));
            Assert.Equal(HttpStatusCode.OK, pnl.StatusCode);
            using var pnlJson = JsonDocument.Parse(await pnl.Content.ReadAsStringAsync());
            Assert.Equal(invoice.GetProperty("roomCharge").GetDecimal() + invoice.GetProperty("electricityCharge").GetDecimal() + invoice.GetProperty("waterCharge").GetDecimal(),
                pnlJson.RootElement.GetProperty("data").GetProperty("selected").GetProperty("billingRevenue").GetDecimal());
            using var otherPnl = await commerce.SendAsync(HttpMethod.Get, $"/api/commerce/profit?year={reportDate.Year}&month={reportDate.Month}", commerce.Token("LANDLORD", "4"));
            Assert.Equal(HttpStatusCode.OK, otherPnl.StatusCode);
            using var otherJson = JsonDocument.Parse(await otherPnl.Content.ReadAsStringAsync());
            Assert.Equal(0, otherJson.RootElement.GetProperty("data").GetProperty("selected").GetProperty("billingRevenue").GetDecimal());
            using (var terminated = await contracts.SendAsync(HttpMethod.Post, $"/api/contracts/{id}/terminate", landlordToken, finalPeriod))
                Assert.Equal(HttpStatusCode.OK, terminated.StatusCode);
            Assert.Equal("ENDED", (await Call(contracts, $"/api/contracts/{id}")).GetProperty("status").GetString());
            var settled = await Call(contracts, $"/api/contracts/{id}/settlement");
            Assert.True(settled.GetProperty("isFinal").GetBoolean());
            Assert.Equal(0, settled.GetProperty("unpaidDebt").GetDecimal());
            Assert.Equal(2000000, settled.GetProperty("refundAmount").GetDecimal());
            Assert.Equal("AVAILABLE", (await Call(room, $"/api/rooms/{roomId}")).GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, (await Call(room, $"/api/rooms/{roomId}")).GetProperty("activeContractId").ValueKind);
            var accounts = await Call(auth, "/api/auth/users");
            var account = accounts.EnumerateArray().Single(user => user.GetProperty("phone").GetString() == "0909988776");
            Assert.False(account.GetProperty("isActive").GetBoolean());
            using var revokedAccess = await room.SendAsync(HttpMethod.Get, "/api/rooms", tenantToken);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAccess.StatusCode);
            using var revokedContract = await contracts.SendAsync(HttpMethod.Get, $"/api/contracts/{id}", tenantToken);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedContract.StatusCode);
            using var revokedBilling = await billing.SendAsync(HttpMethod.Get, "/api/invoices", tenantToken);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedBilling.StatusCode);
            using var revokedCommerce = await commerce.SendAsync(HttpMethod.Get, "/api/commerce/contracts", tenantToken);
            Assert.Equal(HttpStatusCode.Unauthorized, revokedCommerce.StatusCode);
            using var revokedRag = await rag.SendAsync(HttpMethod.Post, "/api/rag/ask", tenantToken, new { question = "xyzabc" });
            Assert.Equal(HttpStatusCode.Unauthorized, revokedRag.StatusCode);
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
        : ServiceApiFixture(folder, folder == "frontend" ? "RentalManagement.Frontend" : "RentalManagement.Services." + assembly)
    {
        protected override IReadOnlyDictionary<string, string> Settings => settings;
        public string? AuthDatabase { get; init; }
        public string DatabasePath => Path.Combine(directory, "service.db");
        protected override string? SecurityStampFor(string userId) => AuthStamps.Read(AuthDatabase, userId);
    }
}
