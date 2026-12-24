using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using RentalManagement.Tests;
using Xunit;

namespace RentalManagement.Services.Billing.Tests;

public class VietQrWebhookAndBankAccountTests : IAsyncLifetime
{
    // Mỗi test dùng DB riêng: các test cùng ghi chỉ số phòng 1 nên không được phụ thuộc thứ tự chạy.
    private readonly VietQrWebhookFixture api = new();

    public Task InitializeAsync() => api.InitializeAsync();

    public Task DisposeAsync() => api.DisposeAsync();

    private async Task<(long Id, string Code, decimal Total)> SeedInvoiceAsync(int month)
    {
        var owner = api.Token("LANDLORD", "1");
        using var m = await api.SendAsync(HttpMethod.Post, "/api/meter-readings", owner, new
        {
            roomId = 1,
            roomCode = "TEST-1",
            billingMonth = month,
            billingYear = 2026,
            electricityOld = month * 10,
            electricityNew = month * 10 + 5,
            waterOld = month,
            waterNew = month + 1
        });
        Assert.True(m.IsSuccessStatusCode, await m.Content.ReadAsStringAsync());

        using var inv = await api.SendAsync(HttpMethod.Post, "/api/invoices/generate", owner, new
        {
            roomId = 1,
            billingMonth = month,
            billingYear = 2026,
            serviceCharge = 50000
        });
        Assert.Equal(HttpStatusCode.OK, inv.StatusCode);
        using var doc = JsonDocument.Parse(await inv.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (data.GetProperty("id").GetInt64(), data.GetProperty("invoiceCode").GetString()!, data.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task Webhook_SecretValidation_And_ConcurrentIdempotentAutoPaid()
    {
        var (invoiceId, code, total) = await SeedInvoiceAsync(month: 7);
        var payload = new { transactionId = "BANK-TX-777", amount = total, description = $"Khach CK Thanh toan {code}" };

        // 1. Thiếu hoặc sai X-Webhook-Secret -> 401
        using var noSecret = await api.Client.PostAsJsonAsync("/api/payments/webhook", payload);
        Assert.Equal(HttpStatusCode.Unauthorized, noSecret.StatusCode);

        using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = JsonContent.Create(payload) };
        badReq.Headers.Add("X-Webhook-Secret", "wrong-secret");
        using var badSecret = await api.Client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badSecret.StatusCode);

        // 2. Bắn trùng 2 webhook đồng thời cùng TransactionId -> cả 2 OK nhưng chỉ ghi 1 Payment & PAID (AC-05)
        Task<HttpResponseMessage> CallWebhook()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = JsonContent.Create(payload) };
            req.Headers.Add("X-Webhook-Secret", VietQrWebhookFixture.WebhookSecret);
            return api.Client.SendAsync(req);
        }

        var responses = await Task.WhenAll(CallWebhook(), CallWebhook());
        foreach (var r in responses) using (r) Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var owner = api.Token("LANDLORD", "1");
        using var history = await api.SendAsync(HttpMethod.Get, $"/api/payments/invoice/{invoiceId}", owner);
        using var hDoc = JsonDocument.Parse(await history.Content.ReadAsStringAsync());
        Assert.Single(hDoc.RootElement.GetProperty("data").EnumerateArray());

        using var invCheck = await api.SendAsync(HttpMethod.Get, $"/api/invoices/{invoiceId}", owner);
        using var iDoc = JsonDocument.Parse(await invCheck.Content.ReadAsStringAsync());
        Assert.Equal("PAID", iDoc.RootElement.GetProperty("data").GetProperty("status").GetString());

        // 3. Hóa đơn đã PAID -> không cho gửi nhắc nợ (400)
        using var remindPaid = await api.SendAsync(HttpMethod.Post, $"/api/invoices/{invoiceId}/remind", owner, new { recipientEmail = "a@b.com" });
        Assert.Equal(HttpStatusCode.BadRequest, remindPaid.StatusCode);
    }

    [Fact]
    public async Task Rbac_TenantAndOtherLandlordBlockedOnSimulateWebhookRemindDeleteAndBankAccount()
    {
        var (invoiceId, _, _) = await SeedInvoiceAsync(month: 8);
        var tenant = api.Token("TENANT", "101");
        var otherLandlord = api.Token("LANDLORD", "999");
        var owner = api.Token("LANDLORD", "1");

        // TENANT bị chặn 403 mọi thao tác quản trị Sprint 2
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Post, "/api/payments/simulate-webhook", tenant, new { invoiceId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Post, $"/api/invoices/{invoiceId}/remind", tenant, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Get, "/api/invoices/reminder-logs", tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Get, "/api/billing/bank-account", tenant)).StatusCode);

        // Chủ trọ khác (999) bị chặn 403 trên hóa đơn của Chủ trọ 1
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Post, "/api/payments/simulate-webhook", otherLandlord, new { invoiceId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Post, $"/api/invoices/{invoiceId}/remind", otherLandlord, new { recipientEmail = "a@b.com" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(HttpMethod.Delete, $"/api/invoices/{invoiceId}", otherLandlord)).StatusCode);

        // Lọc theo roomId
        using var byRoom1 = await api.SendAsync(HttpMethod.Get, "/api/invoices?roomId=1&month=8&year=2026", owner);
        using var r1Doc = JsonDocument.Parse(await byRoom1.Content.ReadAsStringAsync());
        Assert.Single(r1Doc.RootElement.GetProperty("data").EnumerateArray());
        using var byRoom999 = await api.SendAsync(HttpMethod.Get, "/api/invoices?roomId=999", owner);
        using var r999Doc = JsonDocument.Parse(await byRoom999.Content.ReadAsStringAsync());
        Assert.Empty(r999Doc.RootElement.GetProperty("data").EnumerateArray());

        // Chủ trọ 1 tự cấu hình STK VietQR -> lưu & đọc lại đúng
        using var putBank = await api.SendAsync(HttpMethod.Put, "/api/billing/bank-account", owner, new { bankId = "TCB", accountNo = "1903999888", accountName = "CHU TRO MOT" });
        Assert.Equal(HttpStatusCode.OK, putBank.StatusCode);
        using var getBank = await api.SendAsync(HttpMethod.Get, "/api/billing/bank-account", owner);
        using var bankDoc = JsonDocument.Parse(await getBank.Content.ReadAsStringAsync());
        Assert.Equal("1903999888", bankDoc.RootElement.GetProperty("data").GetProperty("accountNo").GetString());

        // Chủ trọ 1 mô phỏng báo có thành công -> PAID
        using var sim = await api.SendAsync(HttpMethod.Post, "/api/payments/simulate-webhook", owner, new { invoiceId });
        Assert.Equal(HttpStatusCode.OK, sim.StatusCode);
    }
}

public sealed class VietQrWebhookFixture() : ContractStubFixture("billing-service", "RentalManagement.Services.Billing")
{
    public const string WebhookSecret = "test-webhook-secret-999";

    protected override IReadOnlyDictionary<string, string> Settings =>
        new Dictionary<string, string>(base.Settings)
        {
            ["Webhook:Secret"] = WebhookSecret,
            ["Payments:EnableExternalWebhook"] = "true",
            ["Payments:EnableDemoWebhook"] = "true",
            ["ServiceUrls:CommerceService"] = "http://127.0.0.1:1"
        };
}
