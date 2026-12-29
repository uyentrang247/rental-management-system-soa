using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

// Sprint 2 - 3.2 (BR-03): Tiền hoàn cọc = Tiền cọc gốc - Công nợ (tự lấy từ Billing) - Bồi thường
public class SettlementDeductionTests
{
    private const long RoomId = 105;
    private const long TenantUserId = 88;

    private static async Task<(ContractDbContext Db, TenancyContract Contract)> SeedAsync(string status = "ACTIVE", decimal deposit = 3_000_000)
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, UserId = TenantUserId, FullName = "Khách quyết toán", IdentityCard = "052200009999", PhoneNumber = "0909000999" };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract
        {
            ContractCode = "SETTLE-1", LandlordId = 1, RoomId = RoomId, TenantId = tenant.Id, Status = status,
            MonthlyRent = 2_500_000, DepositAmount = deposit,
            StartDate = DateTime.UtcNow.Date.AddMonths(-6), EndDate = DateTime.UtcNow.Date.AddMonths(6),
            MoveOutNoticeAt = DateTime.UtcNow.AddDays(-40) // đã báo trước đủ 30 ngày, không bị trừ trả phòng sớm
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        return (db, contract);
    }

    private static BillingDebtSnapshot Debt(params decimal[] remaining) => new()
    {
        TotalOutstanding = remaining.Sum(),
        Invoices = remaining.Select((amount, index) => new SettlementInvoiceDto
        {
            Id = index + 1, InvoiceCode = $"INV-2026{index + 10}-001", BillingMonth = index + 10, BillingYear = 2026,
            TotalAmount = amount, RemainingAmount = amount, Status = "ISSUED"
        }).ToList()
    };

    private static Mock<IExternalServiceClient> Remote(long contractId, BillingDebtSnapshot? debt)
    {
        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.IsFinalPeriodBilledAsync(contractId, RoomId, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        remote.Setup(x => x.GetOutstandingDebtAsync(contractId)).ReturnsAsync(debt);
        remote.Setup(x => x.UpdateRoomStatusAsync(RoomId, "AVAILABLE", contractId)).ReturnsAsync(true);
        remote.Setup(x => x.DeactivateTenantAccountAsync(TenantUserId)).ReturnsAsync(true);
        return remote;
    }

    [Fact]
    public async Task Terminate_DeductsBillingDebtAndDamageFromDeposit()
    {
        var (db, contract) = await SeedAsync();
        var remote = Remote(contract.Id, Debt(500_000, 300_000));

        var result = await new ContractOrchestrationService(db, remote.Object).TerminateContractAsync(contract.Id, new TerminateContractDto
        {
            ActualEndDate = DateTime.UtcNow, DamageCompensation = 500_000, TerminationNote = "Hỏng máy lạnh",
            UnpaidInvoiceAmount = 1 // giá trị nhập tay bị bỏ qua, hệ thống tự lấy từ Billing
        });

        Assert.True(result.Success, result.Message);
        db.ChangeTracker.Clear();
        var ended = await db.TenancyContracts.SingleAsync();
        Assert.Equal("ENDED", ended.Status);
        Assert.Equal(1_300_000, ended.DeductionAmount);      // 800k nợ + 500k bồi thường
        Assert.Equal(1_700_000, ended.DepositRefundAmount);  // 3tr - 1.3tr
        Assert.Contains("1,700,000", result.Message.Replace('.', ','));
        remote.Verify(x => x.UpdateRoomStatusAsync(RoomId, "AVAILABLE", contract.Id), Times.Once);
        remote.Verify(x => x.DeactivateTenantAccountAsync(TenantUserId), Times.Once);
    }

    [Fact]
    public async Task Terminate_DebtAboveDeposit_TenantOwesTheDifference()
    {
        var (db, contract) = await SeedAsync(deposit: 1_000_000);
        var result = await new ContractOrchestrationService(db, Remote(contract.Id, Debt(1_200_000)).Object)
            .TerminateContractAsync(contract.Id, new TerminateContractDto { ActualEndDate = DateTime.UtcNow, DamageCompensation = 100_000, TerminationNote = "Vỡ bồn rửa" });

        Assert.True(result.Success, result.Message);
        Assert.Contains("đóng thêm", result.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(-300_000, (await db.TenancyContracts.SingleAsync()).DepositRefundAmount);
    }

    [Fact]
    public async Task Terminate_BillingUnavailable_DoesNotTouchRoomOrAccount()
    {
        var (db, contract) = await SeedAsync();
        var remote = Remote(contract.Id, null);

        var result = await new ContractOrchestrationService(db, remote.Object)
            .TerminateContractAsync(contract.Id, new TerminateContractDto { ActualEndDate = DateTime.UtcNow });

        Assert.Equal(503, result.StatusCode);
        db.ChangeTracker.Clear();
        Assert.Equal("ACTIVE", (await db.TenancyContracts.SingleAsync()).Status);
        remote.Verify(x => x.UpdateRoomStatusAsync(It.IsAny<long>(), It.IsAny<string>(), It.IsAny<long>()), Times.Never);
        remote.Verify(x => x.DeactivateTenantAccountAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task Preview_ActiveContract_UsesLiveDebtAndCheckOutDamage()
    {
        var (db, contract) = await SeedAsync();
        db.HandoverRecords.Add(new HandoverRecord
        {
            ContractId = contract.Id, HandoverType = "CHECK_OUT", HandoverDate = DateTime.UtcNow.Date,
            ElectricMeterReading = 300, WaterMeterReading = 30, DamageCompensation = 200_000
        });
        await db.SaveChangesAsync();

        var preview = await new ContractOrchestrationService(db, Remote(contract.Id, Debt(450_000)).Object)
            .GetSettlementPreviewAsync(contract.Id);

        Assert.True(preview.Success);
        var data = preview.Data!;
        Assert.False(data.IsFinal);
        Assert.True(data.DebtAvailable);
        Assert.Equal(450_000, data.UnpaidDebt);
        Assert.Equal(200_000, data.DamageCompensation);
        Assert.Equal(2_350_000, data.RefundAmount);
        Assert.Single(data.UnpaidInvoices);
        Assert.Equal(300, data.FinalElectricReading);
    }

    [Fact]
    public async Task Preview_BillingUnavailable_IsFlagged()
    {
        var (db, contract) = await SeedAsync();
        var preview = await new ContractOrchestrationService(db, Remote(contract.Id, null).Object).GetSettlementPreviewAsync(contract.Id);
        Assert.True(preview.Success);
        Assert.False(preview.Data!.DebtAvailable);
    }

    [Fact]
    public async Task Preview_EndedContract_ReturnsFrozenFiguresWithoutCallingBilling()
    {
        var (db, contract) = await SeedAsync("ENDED");
        contract.DeductionAmount = 900_000;
        contract.DepositRefundAmount = 2_100_000;
        contract.ActualEndDate = DateTime.UtcNow.Date;
        db.HandoverRecords.Add(new HandoverRecord
        {
            ContractId = contract.Id, HandoverType = "CHECK_OUT", HandoverDate = DateTime.UtcNow.Date, DamageCompensation = 400_000
        });
        await db.SaveChangesAsync();
        var remote = Remote(contract.Id, Debt(9_999_999));

        var data = (await new ContractOrchestrationService(db, remote.Object).GetSettlementPreviewAsync(contract.Id)).Data!;

        Assert.True(data.IsFinal);
        Assert.Equal(500_000, data.UnpaidDebt);
        Assert.Equal(400_000, data.DamageCompensation);
        Assert.Equal(2_100_000, data.RefundAmount);
        remote.Verify(x => x.GetOutstandingDebtAsync(It.IsAny<long>()), Times.Never);
    }
}

// Đọc công nợ từ phản hồi thật của billing-service (GET /api/invoices)
public class OutstandingDebtLookupTests
{
    [Fact]
    public async Task SumsOnlyUnpaidRemainingOfTheContract()
    {
        var body = new
        {
            success = true,
            data = new object[]
            {
                Invoice(1, 7, "ISSUED", 1_000_000, 0, 11),
                Invoice(2, 7, "PARTIALLY_PAID", 800_000, 300_000, 12),
                Invoice(3, 7, "PAID", 900_000, 900_000, 10),
                Invoice(4, 7, "CANCELLED", 500_000, 0, 9),
                Invoice(5, 8, "ISSUED", 2_000_000, 0, 12) // HĐ khác
            }
        };
        var service = new ExternalServiceClient(new Factory(new HttpClient(new Handler(HttpStatusCode.OK, body)) { BaseAddress = new Uri("http://billing.test") }));

        var debt = await service.GetOutstandingDebtAsync(7);

        Assert.NotNull(debt);
        Assert.Equal(1_500_000, debt!.TotalOutstanding);
        Assert.Equal(new[] { "INV-1", "INV-2" }, debt.Invoices.Select(i => i.InvoiceCode));
        Assert.Equal(500_000, debt.Invoices[1].RemainingAmount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedLookup_ReturnsNullInsteadOfZeroDebt(HttpStatusCode status)
    {
        var service = new ExternalServiceClient(new Factory(new HttpClient(new Handler(status, new { success = false })) { BaseAddress = new Uri("http://billing.test") }));
        Assert.Null(await service.GetOutstandingDebtAsync(7));
    }

    [Fact]
    public async Task MalformedPayload_ReturnsNull()
    {
        var service = new ExternalServiceClient(new Factory(new HttpClient(new Handler(HttpStatusCode.OK, new { success = true, data = new[] { new { id = 1 } } })) { BaseAddress = new Uri("http://billing.test") }));
        Assert.Null(await service.GetOutstandingDebtAsync(7));
    }

    private static object Invoice(long id, long contractId, string status, decimal total, decimal paid, int month) => new
    {
        id, invoiceCode = $"INV-{id}", contractId, roomId = 1, billingMonth = month, billingYear = 2026,
        status, totalAmount = total, paidAmount = paid
    };

    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class Handler(HttpStatusCode status, object body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(body) });
    }
}

// Phân quyền: chỉ LANDLORD sở hữu HĐ được thanh lý; bảng hoàn cọc theo phạm vi HĐ
public class SettlementAuthorizationTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    [Fact]
    public async Task AdminCannotTerminate()
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/terminate", api.Token("ADMIN", "9"),
            new { actualEndDate = DateTime.UtcNow, finalElectricReading = 0, finalWaterReading = 0 });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("LANDLORD", "1", 200)]
    [InlineData("TENANT", "101", 200)]
    [InlineData("ADMIN", "9", 200)]
    [InlineData("LANDLORD", "2", 403)]
    [InlineData("TENANT", "202", 403)]
    public async Task SettlementPreview_IsScopedToContract(string role, string id, int status)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts/1/settlement", api.Token(role, id));
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task AnonymousCannotReadSettlement()
    {
        using var response = await api.Client.GetAsync("/api/contracts/1/settlement");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SettlementPreview_FlagsMissingBillingInsteadOfFailing()
    {
        // Fixture không chạy billing-service: bảng tạm tính vẫn hiển thị nhưng đánh dấu chưa có công nợ
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts/1/settlement", api.Token("LANDLORD", "1"));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("data").GetProperty("debtAvailable").GetBoolean());
    }
}

// Cổng web: màn hình thanh lý chỉ dành cho LANDLORD
public class TerminatePortalTests
{
    [Theory]
    [InlineData("ADMIN")]
    [InlineData("TENANT")]
    public async Task NonLandlordIsRedirectedToAccessDenied(string role)
    {
        var session = new Mock<ISession>();
        byte[]? roleBytes = Encoding.UTF8.GetBytes(role);
        session.Setup(s => s.TryGetValue("Role", out roleBytes)).Returns(true);
        var controller = new RentalManagement.Frontend.Controllers.ContractsController(null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { Session = session.Object } }
        };

        var view = await controller.Terminate(1);
        var post = await controller.Terminate(1, new RentalManagement.Frontend.Models.TerminateContractRequest());

        Assert.Equal("AccessDenied", Assert.IsType<RedirectToActionResult>(view).ActionName);
        Assert.Equal("AccessDenied", Assert.IsType<RedirectToActionResult>(post).ActionName);
    }
}
