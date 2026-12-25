using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

// Sprint 2 - 3.3: Integration test luồng bàn giao -> thanh lý cấn trừ cọc trên các dịch vụ thật
// (Auth, Room, Billing, Contract) với CSDL SQLite tạm, không dùng mock.
[Collection(MultiServiceCollection.Name)]
public class HandoverSettlementFlowTests
{
    [Fact]
    public async Task CheckIn_Invoice_CheckOut_Terminate_DeductsDebtAndDamageFromDeposit()
    {
        using var reserve = new TcpListener(IPAddress.Loopback, 0);
        reserve.Start();
        var contractUrl = $"http://127.0.0.1:{((IPEndPoint)reserve.LocalEndpoint).Port}";
        reserve.Stop();
        var services = new List<ServiceApiFixture>();
        string? authDatabase = null;
        try
        {
            async Task<ConfiguredService> Start(string folder, string assembly, Dictionary<string, string> settings)
            {
                var host = new ConfiguredService(folder, assembly, settings) { AuthDatabase = authDatabase };
                services.Add(host);
                await host.InitializeAsync();
                if (folder == "auth-service") authDatabase = host.DatabasePath;
                return host;
            }
            var auth = await Start("auth-service", "Auth", new() { ["ServiceUrls:ContractService"] = contractUrl });
            var room = await Start("room-service", "Room", new() { ["ServiceUrls:AuthService"] = auth.Client.BaseAddress!.ToString() });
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

            var admin = contracts.Token();
            var landlord = contracts.Token("LANDLORD", "2"); // chủ chi nhánh 1 trong dữ liệu mẫu room-service

            async Task<JsonElement> Send(ServiceApiFixture host, HttpMethod method, string path, string token, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
            {
                using var response = await host.SendAsync(method, path, token, body);
                var text = await response.Content.ReadAsStringAsync();
                var ok = response.StatusCode == expected || (expected == HttpStatusCode.OK && response.StatusCode == HttpStatusCode.Created);
                Assert.True(ok, $"{method} {path}: HTTP {(int)response.StatusCode} {text}");
                if (expected != HttpStatusCode.OK) return default;
                using var json = JsonDocument.Parse(text);
                return json.RootElement.GetProperty("data").Clone();
            }

            // 1. Chuẩn bị phòng, khách thuê, hợp đồng có tiền cọc 3.000.000 đ và kích hoạt
            var roomId = (await Send(room, HttpMethod.Post, "/api/rooms", admin, new { branchId = 1, roomCode = "E2E-HANDOVER",
                floor = 1, area = 20, basePrice = 2500000, depositAmount = 3000000, maxOccupants = 2 })).GetProperty("id").GetInt64();
            var tenantId = (await Send(contracts, HttpMethod.Post, "/api/tenants", admin, new { landlordId = 2,
                fullName = "Khách bàn giao", identityCard = "556677889900", phoneNumber = "0905566778" })).GetProperty("id").GetInt64();
            var id = (await Send(contracts, HttpMethod.Post, "/api/contracts", admin, new { landlordId = 2, branchId = 1, roomId, tenantId,
                startDate = DateTime.UtcNow.Date.AddMonths(-2), endDate = DateTime.UtcNow.Date.AddMonths(6),
                monthlyRent = 2500000, depositAmount = 3000000, initialElectricReading = 100, initialWaterReading = 10 })).GetProperty("id").GetInt64();
            // Chưa thu đủ cọc thì không được kích hoạt
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/deposit-receipts", landlord, new { amount = 1000000, method = "CASH" });
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/activate", admin, new { }, HttpStatusCode.BadRequest);
            var deposit = await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/deposit-receipts", landlord, new { amount = 2000000, method = "TRANSFER" });
            Assert.True(deposit.GetProperty("isFullyCollected").GetBoolean());
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/activate", admin, new { });
            var tenantUserId = (await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}", admin)).GetProperty("tenant").GetProperty("userId").GetInt64();
            var tenant = contracts.Token("TENANT", tenantUserId.ToString());

            // 2. Biên bản nhận phòng: tự tạo khi lập HĐ, chủ trọ cập nhật hiện trạng thiết bị
            var handovers = await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/handovers", landlord);
            var checkIn = Assert.Single(handovers.EnumerateArray());
            Assert.Equal("CHECK_IN", checkIn.GetProperty("handoverType").GetString());
            await Send(contracts, HttpMethod.Put, $"/api/contracts/{id}/handovers/{checkIn.GetProperty("id").GetInt64()}", landlord, new
            {
                handoverType = "CHECK_IN", handoverDate = DateTime.UtcNow.Date.AddMonths(-2), electricMeterReading = 100, waterMeterReading = 10,
                assets = new[] { new { name = "Máy lạnh", condition = "GOOD" }, new { name = "Giường", condition = "GOOD" } }
            });
            // Khách thuê chỉ được xem biên bản
            Assert.Single((await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/handovers", tenant)).EnumerateArray());
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/handovers", tenant, new { handoverType = "CHECK_OUT",
                handoverDate = DateTime.UtcNow }, HttpStatusCode.Forbidden);

            // 3. Chốt điện nước & phát hành hóa đơn kỳ trả phòng (khách CHƯA thanh toán)
            var now = DateTime.UtcNow;
            await Send(billing, HttpMethod.Post, "/api/meter-readings", admin, new { roomId, roomCode = "E2E-HANDOVER",
                billingMonth = now.Month, billingYear = now.Year, electricityOld = 100, electricityNew = 180, waterOld = 10, waterNew = 15 });
            var invoice = await Send(billing, HttpMethod.Post, "/api/invoices/generate", admin, new { roomId, billingMonth = now.Month, billingYear = now.Year });
            var debt = invoice.GetProperty("totalAmount").GetDecimal();
            Assert.Equal(id, invoice.GetProperty("contractId").GetInt64());
            Assert.True(debt > 0);

            // 4. Biên bản trả phòng: máy lạnh hư, bồi thường 300.000 đ
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/handovers", landlord, new
            {
                handoverType = "CHECK_OUT", handoverDate = now, electricMeterReading = 180, waterMeterReading = 15, damageCompensation = 300000,
                assets = new[] { new { name = "Máy lạnh", condition = "DAMAGED", note = "Gãy cánh quạt" }, new { name = "Giường", condition = "GOOD", note = "" } }
            });

            // 5. Bảng hoàn cọc tạm tính lấy công nợ thật từ Billing + bồi thường từ biên bản
            var preview = await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/settlement", landlord);
            Assert.True(preview.GetProperty("debtAvailable").GetBoolean());
            Assert.Equal(debt, preview.GetProperty("unpaidDebt").GetDecimal());
            Assert.Equal(300000, preview.GetProperty("damageCompensation").GetDecimal());
            // Trả trước hạn 6 tháng mà không báo trước: trừ thêm đúng 1 tháng tiền thuê
            Assert.Equal(2500000, preview.GetProperty("earlyTerminationPenalty").GetDecimal());
            Assert.Equal(3000000 - debt - 300000 - 2500000, preview.GetProperty("refundAmount").GetDecimal());
            await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/settlement", tenant);

            // 6. Thanh lý: ADMIN bị chặn, chủ trọ sở hữu thực hiện thành công
            var terminate = new { actualEndDate = now, finalElectricReading = 180, finalWaterReading = 15, damageCompensation = 300000,
                unpaidInvoiceAmount = 0, terminationNote = "Trả phòng trước hạn" };
            await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/terminate", admin, terminate, HttpStatusCode.Forbidden);
            var settled = await Send(contracts, HttpMethod.Post, $"/api/contracts/{id}/terminate", landlord, terminate);
            Assert.Equal(debt, settled.GetProperty("unpaidDebt").GetDecimal());
            Assert.Equal(3000000 - debt - 300000 - 2500000, settled.GetProperty("finalSettlement").GetDecimal());

            // 7. Kết quả liên dịch vụ & chứng từ sau thanh lý
            var ended = await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}", admin);
            Assert.Equal("ENDED", ended.GetProperty("status").GetString());
            Assert.Equal(debt + 300000 + 2500000, ended.GetProperty("deductionAmount").GetDecimal());
            var final = await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/settlement", landlord);
            Assert.True(final.GetProperty("isFinal").GetBoolean());
            Assert.Equal(debt, final.GetProperty("unpaidDebt").GetDecimal());
            Assert.Equal(3000000 - debt - 300000 - 2500000, final.GetProperty("refundAmount").GetDecimal());

            var records = (await Send(contracts, HttpMethod.Get, $"/api/contracts/{id}/handovers", landlord)).EnumerateArray().ToArray();
            Assert.Equal(new[] { "CHECK_IN", "CHECK_OUT" }, records.Select(r => r.GetProperty("handoverType").GetString()));
            Assert.Equal("DAMAGED", records[1].GetProperty("assets")[0].GetProperty("condition").GetString()); // giữ kiểm kê khi thanh lý
            await Send(contracts, HttpMethod.Put, $"/api/contracts/{id}/handovers/{records[1].GetProperty("id").GetInt64()}", landlord, new
            {
                handoverType = "CHECK_OUT", handoverDate = now, electricMeterReading = 180, waterMeterReading = 15
            }, HttpStatusCode.Conflict); // chứng từ bị khóa

            Assert.Equal("AVAILABLE", (await Send(room, HttpMethod.Get, $"/api/rooms/{roomId}", admin)).GetProperty("status").GetString());
            var account = (await Send(auth, HttpMethod.Get, "/api/auth/users", admin)).EnumerateArray()
                .Single(user => user.GetProperty("phone").GetString() == "0905566778");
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
        public string? AuthDatabase { get; init; }
        public string DatabasePath => Path.Combine(directory, "service.db");
        protected override string? SecurityStampFor(string userId) => AuthStamps.Read(AuthDatabase, userId);
    }
}
