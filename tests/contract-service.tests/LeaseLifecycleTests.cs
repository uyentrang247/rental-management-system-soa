using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

// Góp ý sau báo cáo: kỳ hạn thuê (1), tiền cọc (3), cảnh báo hết hạn / trả sớm / gia hạn (6)
public class LeaseLifecycleTests
{
    private static async Task<(ContractDbContext Db, TenancyContract Contract)> SeedAsync(string status = "ACTIVE", int endInDays = 180, long landlordId = 1)
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        return (db, await AddAsync(db, status, endInDays, landlordId, 1));
    }

    private static async Task<TenancyContract> AddAsync(ContractDbContext db, string status, int endInDays, long landlordId, int index)
    {
        var tenant = new TenantProfile { LandlordId = landlordId, FullName = $"Khách {index}", IdentityCard = index.ToString("D12"), PhoneNumber = $"09{index:D8}", UserId = 100 + index };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract
        {
            ContractCode = $"LEASE-{index}", LandlordId = landlordId, RoomId = index, RoomCode = $"P{index}", RoomMaxOccupants = 3, TenantId = tenant.Id,
            Status = status, StartDate = LeasePolicy.Today.AddMonths(-3), EndDate = LeasePolicy.Today.AddDays(endInDays),
            MonthlyRent = 3_000_000, DepositAmount = 3_000_000
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        return contract;
    }

    private static CreateContractDto Draft(long tenantId, DateTime start, int? months) => new()
    {
        LandlordId = 1, RoomId = 50, TenantId = tenantId, StartDate = start, TermMonths = months, MonthlyRent = 3_000_000, DepositAmount = 3_000_000
    };

    private static ContractOrchestrationService Service(ContractDbContext db)
    {
        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.CheckRoomAvailabilityAsync(50)).ReturnsAsync((true, 2, "P50"));
        return new ContractOrchestrationService(db, remote.Object);
    }

    [Theory]
    [InlineData("2026-11-30", 3, "2027-02-28")] // tháng 2 thiếu ngày
    [InlineData("2027-01-15", 3, "2027-04-15")]
    [InlineData("2027-08-31", 6, "2028-02-29")]
    [InlineData("2027-01-15", 12, "2028-01-15")]
    public void EndDate_HandlesShortMonths(string start, int months, string expected) =>
        Assert.Equal(DateTime.Parse(expected), LeasePolicy.EndDateFor(DateTime.Parse(start), months));

    [Fact]
    public async Task Create_ComputesEndDateFromTerm()
    {
        var (db, contract) = await SeedAsync("ENDED");
        var result = await Service(db).CreateDraftAsync(Draft(contract.TenantId, LeasePolicy.Today, 6));
        Assert.True(result.Success, result.Message);
        Assert.Equal(LeasePolicy.Today.AddMonths(6), result.Data!.EndDate);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Create_TermBelowThreeMonths_IsRejected(int months)
    {
        var (db, contract) = await SeedAsync();
        var byTerm = await Service(db).CreateDraftAsync(Draft(contract.TenantId, LeasePolicy.Today, months));
        Assert.Equal(400, byTerm.StatusCode);
        Assert.Contains("3 tháng", byTerm.Message);
        var byDate = Draft(contract.TenantId, LeasePolicy.Today, null); // API cũ gửi thẳng ngày kết thúc cũng bị chặn
        byDate.EndDate = LeasePolicy.Today.AddMonths(3).AddDays(-1);
        Assert.Equal(400, (await Service(db).CreateDraftAsync(byDate)).StatusCode);
    }

    [Theory]
    [InlineData(2_999_999, false)]
    [InlineData(3_000_000, true)]
    [InlineData(9_000_000, true)]
    [InlineData(9_000_001, false)]
    public async Task Create_DepositMustBeOneToThreeMonthsRent(int deposit, bool accepted)
    {
        var (db, contract) = await SeedAsync("ENDED");
        var dto = Draft(contract.TenantId, LeasePolicy.Today, 3);
        dto.DepositAmount = deposit;
        var result = await Service(db).CreateDraftAsync(dto);
        Assert.Equal(accepted, result.Success);
        if (!accepted) Assert.Contains("cọc", result.Message);
    }

    [Fact]
    public async Task Deposit_IsTrackedPerPersonAndGatesActivation()
    {
        var (db, contract) = await SeedAsync("DRAFT");
        var member = new ContractMember { ContractId = contract.Id, FullName = "Ở ghép", IdentityCard = "999999999999", PhoneNumber = "0911111111" };
        db.ContractMembers.Add(member);
        await db.SaveChangesAsync();
        var deposits = new DepositSubService(db);

        var first = await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1_500_000 }, 1);
        Assert.False(first.Data!.IsFullyCollected);
        Assert.All(first.Data.Shares, s => Assert.Equal(1_500_000, s.SuggestedAmount));
        Assert.Equal(400, (await Service(db).ActivateContractAsync(contract.Id)).StatusCode);
        Assert.Equal("DRAFT", (await db.TenancyContracts.AsNoTracking().SingleAsync()).Status);

        Assert.Equal(400, (await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1_500_001 }, 1)).StatusCode); // thu dư
        Assert.Equal(400, (await deposits.AddReceiptAsync(contract.Id, new() { MemberId = 999, Amount = 1000 }, 1)).StatusCode); // người lạ
        var second = await deposits.AddReceiptAsync(contract.Id, new() { MemberId = member.Id, Amount = 1_500_000, Method = "TRANSFER" }, 1);
        Assert.True(second.Data!.IsFullyCollected);
        Assert.Equal(1_500_000, second.Data.Shares.Single(s => s.MemberId == member.Id).PaidAmount);

        var removed = await deposits.RemoveReceiptAsync(contract.Id, second.Data.Receipts[0].Id);
        Assert.Equal(1_500_000, removed.Data!.RemainingAmount);
        contract.Status = "ACTIVE";
        await db.SaveChangesAsync();
        Assert.Equal(409, (await deposits.RemoveReceiptAsync(contract.Id, second.Data.Receipts[1].Id)).StatusCode);
    }

    [Theory]
    [InlineData(null, 180, 0, 30, 3_000_000)]  // bỏ đi không báo: trừ 1 tháng
    [InlineData(10, 180, 0, 20, 2_000_000)]    // báo trước 10 ngày: thiếu 20 ngày
    [InlineData(30, 180, 0, 0, 0)]             // báo đủ 30 ngày
    [InlineData(null, 5, 0, 5, 500_000)]       // chỉ còn 5 ngày là hết hạn
    [InlineData(null, 0, 0, 0, 0)]             // trả đúng hạn
    [InlineData(null, 0, 3, 0, 0)]             // trả sau hạn
    public async Task EarlyMoveOut_DeductsMissingNoticeDays(int? noticeDaysAgo, int endInDays, int leaveInDays, int missing, int penalty)
    {
        var (_, contract) = await SeedAsync(endInDays: endInDays);
        contract.MoveOutNoticeAt = noticeDaysAgo.HasValue ? DateTime.UtcNow.AddDays(-noticeDaysAgo.Value) : null;
        var result = LeasePolicy.Evaluate(contract, LeasePolicy.Today.AddDays(leaveInDays), contract.DepositAmount);
        Assert.Equal(missing, result.MissingNoticeDays);
        Assert.Equal(penalty, result.Penalty);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 3_000_000)]
    public async Task Terminate_EarlyPenaltyIsStoredUnlessWaived(bool waive, int refund)
    {
        var (db, contract) = await SeedAsync();
        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.IsFinalPeriodBilledAsync(contract.Id, 1, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        remote.Setup(x => x.GetOutstandingDebtAsync(contract.Id)).ReturnsAsync(new BillingDebtSnapshot());
        remote.Setup(x => x.UpdateRoomStatusAsync(1, "AVAILABLE", contract.Id)).ReturnsAsync(true);
        remote.Setup(x => x.DeactivateTenantAccountAsync(101)).ReturnsAsync(true);
        var service = new ContractOrchestrationService(db, remote.Object);

        var result = await service.TerminateContractAsync(contract.Id, new() { ActualEndDate = LeasePolicy.Today, WaiveEarlyPenalty = waive });
        Assert.True(result.Success, result.Message);
        var final = (await service.GetSettlementPreviewAsync(contract.Id)).Data!;
        Assert.Equal(refund, final.RefundAmount);
        Assert.Equal(3_000_000 - refund, final.EarlyTerminationPenalty);
        Assert.Equal(0, final.UnpaidDebt);
    }

    [Fact]
    public async Task Notice_MovingDateEarlierRestartsNoticePeriod()
    {
        var (db, contract) = await SeedAsync();
        var service = new MoveOutSubService(db);
        Assert.Equal(400, (await service.NotifyAsync(contract.Id, new() { PlannedMoveOutDate = LeasePolicy.Today.AddDays(-1) })).StatusCode);
        Assert.Equal(400, (await service.NotifyAsync(contract.Id, new() { PlannedMoveOutDate = contract.EndDate.AddDays(1) })).StatusCode);
        Assert.True((await service.NotifyAsync(contract.Id, new() { PlannedMoveOutDate = LeasePolicy.Today.AddDays(60) })).Success);

        var original = DateTime.UtcNow.AddDays(-20);
        contract.MoveOutNoticeAt = original;
        await db.SaveChangesAsync();
        await service.NotifyAsync(contract.Id, new() { PlannedMoveOutDate = LeasePolicy.Today.AddDays(70) });
        Assert.Equal(original, contract.MoveOutNoticeAt);
        await service.NotifyAsync(contract.Id, new() { PlannedMoveOutDate = LeasePolicy.Today.AddDays(2) });
        Assert.True(contract.MoveOutNoticeAt > original);
        Assert.Equal(28, LeasePolicy.Evaluate(contract, contract.PlannedMoveOutDate!.Value, contract.DepositAmount).MissingNoticeDays);
    }

    [Fact]
    public async Task Renew_ExtendsByMonthsKeepsHistoryAndClearsNotice()
    {
        var (db, contract) = await SeedAsync();
        var oldEnd = contract.EndDate;
        await new MoveOutSubService(db).NotifyAsync(contract.Id, new() { PlannedMoveOutDate = LeasePolicy.Today.AddDays(40) });
        var result = await Service(db).RenewContractAsync(contract.Id, new() { ExtendMonths = 6, NewMonthlyRent = 3_200_000 });
        Assert.True(result.Success, result.Message);
        Assert.Equal(oldEnd.AddMonths(6), contract.EndDate);
        Assert.Null(contract.MoveOutNoticeAt);
        var history = await db.ContractRenewals.SingleAsync();
        Assert.Equal((oldEnd, 3_000_000m, 3_200_000m), (history.OldEndDate, history.OldMonthlyRent, history.NewMonthlyRent));
    }

    [Theory]
    [InlineData(3_000_000, 3_000_000, 0)]      // giữ giá: không thu bù
    [InlineData(2_800_000, 3_000_000, 0)]      // giảm giá: giữ nguyên mức cọc
    [InlineData(3_500_000, 3_500_000, 500_000)] // tăng giá: thu bù phần thiếu
    public async Task Renew_RaisesDepositToOneMonthOfNewRent(int newRent, int expectedDeposit, int topUp)
    {
        var (db, contract) = await SeedAsync();
        await LeaseLifecycleSchema.BackfillReceiptsAsync(db);
        var result = await Service(db).RenewContractAsync(contract.Id, new() { ExtendMonths = 6, NewMonthlyRent = newRent });
        Assert.Equal(expectedDeposit, contract.DepositAmount);
        Assert.Equal(topUp > 0, result.Message.Contains("thu bù"));
        var deposits = new DepositSubService(db);
        Assert.Equal(topUp, (await deposits.GetSummaryAsync(contract.Id)).Data!.RemainingAmount);
        if (topUp > 0)
            Assert.True((await deposits.AddReceiptAsync(contract.Id, new() { Amount = topUp }, 1)).Data!.IsFullyCollected);
    }

    [Theory]
    [InlineData(false, 3_000_000)] // chưa đóng phần bù: chỉ hoàn số đã thu
    [InlineData(true, 3_500_000)]
    public async Task Terminate_RefundsOnlyDepositActuallyCollected(bool paidTopUp, int refund)
    {
        var (db, contract) = await SeedAsync();
        await LeaseLifecycleSchema.BackfillReceiptsAsync(db);
        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.IsFinalPeriodBilledAsync(contract.Id, 1, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        remote.Setup(x => x.GetOutstandingDebtAsync(contract.Id)).ReturnsAsync(new BillingDebtSnapshot());
        remote.Setup(x => x.UpdateRoomStatusAsync(1, "AVAILABLE", contract.Id)).ReturnsAsync(true);
        remote.Setup(x => x.DeactivateTenantAccountAsync(101)).ReturnsAsync(true);
        var service = new ContractOrchestrationService(db, remote.Object);
        await service.RenewContractAsync(contract.Id, new() { ExtendMonths = 6, NewMonthlyRent = 3_500_000 });
        if (paidTopUp) await new DepositSubService(db).AddReceiptAsync(contract.Id, new() { Amount = 500_000 }, 1);

        Assert.Equal(refund, (await service.GetSettlementPreviewAsync(contract.Id)).Data!.RefundAmount);
        var result = await service.TerminateContractAsync(contract.Id, new() { ActualEndDate = LeasePolicy.Today, WaiveEarlyPenalty = true });
        Assert.True(result.Success, result.Message);
        var final = (await service.GetSettlementPreviewAsync(contract.Id)).Data!;
        Assert.Equal((refund, refund), ((int)final.DepositAmount, (int)final.RefundAmount));
    }

    [Fact]
    public async Task Expiring_ListsOnlyOwnRoomsAboutToBeVacant()
    {
        var (db, soon) = await SeedAsync(endInDays: 45);
        var notified = await AddAsync(db, "ACTIVE", 300, 1, 2);
        notified.PlannedMoveOutDate = LeasePolicy.Today.AddDays(12);
        var overdue = await AddAsync(db, "ACTIVE", -2, 1, 3);
        await AddAsync(db, "ACTIVE", 46, 1, 4);  // còn xa
        await AddAsync(db, "ENDED", 5, 1, 5);    // đã thanh lý
        await AddAsync(db, "ACTIVE", 5, 2, 6);   // của chủ trọ khác
        await db.SaveChangesAsync();

        var items = (await new MoveOutSubService(db).GetExpiringAsync(1, LeasePolicy.DefaultWarningDays)).Data!;
        Assert.Equal([overdue.Id, notified.Id, soon.Id], items.Select(x => x.ContractId));
        Assert.Equal(["OVERDUE", "MOVE_OUT_NOTICE", "EXPIRING"], items.Select(x => x.Reason));
        Assert.Equal([-2, 12, 45], items.Select(x => x.DaysLeft));
    }

    [Fact]
    public async Task OldDatabase_IsUpgradedInPlaceAndActiveContractsCountAsCollected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE DepositReceipts; DROP TABLE ContractRenewals; ALTER TABLE TenancyContracts DROP COLUMN MoveOutNoticeAt; ALTER TABLE TenancyContracts DROP COLUMN PlannedMoveOutDate; ALTER TABLE TenancyContracts DROP COLUMN MoveOutNote; ALTER TABLE TenancyContracts DROP COLUMN EarlyTerminationPenalty;");
        await LeaseLifecycleSchema.EnsureAsync(db);
        await LeaseLifecycleSchema.EnsureAsync(db);
        var active = await AddAsync(db, "ACTIVE", 100, 1, 1);
        var draft = await AddAsync(db, "DRAFT", 100, 1, 2);
        await LeaseLifecycleSchema.BackfillReceiptsAsync(db);
        await LeaseLifecycleSchema.BackfillReceiptsAsync(db);
        Assert.Equal(3_000_000, await DepositSubService.CollectedAsync(db, active.Id));
        Assert.Equal(0, await DepositSubService.CollectedAsync(db, draft.Id));
    }
}

// Phân quyền HTTP trên contract-service thật
public class LeaseLifecycleAuthorizationTests(LeaseLifecycleFixture api) : IClassFixture<LeaseLifecycleFixture>
{
    [Theory]
    [InlineData("GET", "/api/contracts/expiring", "TENANT", "101", HttpStatusCode.Forbidden)]
    [InlineData("GET", "/api/contracts/expiring", "LANDLORD", "1", HttpStatusCode.OK)]
    [InlineData("GET", "/api/contracts/1/deposit", "TENANT", "101", HttpStatusCode.OK)]
    [InlineData("GET", "/api/contracts/1/deposit", "TENANT", "102", HttpStatusCode.Forbidden)]
    [InlineData("GET", "/api/contracts/1/deposit", "LANDLORD", "2", HttpStatusCode.Forbidden)]
    [InlineData("GET", "/api/contracts/1/renewals", "LANDLORD", "2", HttpStatusCode.Forbidden)]
    [InlineData("POST", "/api/contracts/1/deposit-receipts", "TENANT", "101", HttpStatusCode.Forbidden)]
    [InlineData("POST", "/api/contracts/1/deposit-receipts", "LANDLORD", "2", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "/api/contracts/1/deposit-receipts/1", "TENANT", "101", HttpStatusCode.Forbidden)]
    [InlineData("POST", "/api/contracts/1/move-out-notice", "TENANT", "102", HttpStatusCode.Forbidden)]
    [InlineData("POST", "/api/contracts/1/move-out-notice", "LANDLORD", "2", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "/api/contracts/1/move-out-notice", "LANDLORD", "2", HttpStatusCode.Forbidden)]
    public async Task Endpoints_EnforceOwnership(string method, string path, string role, string userId, HttpStatusCode expected)
    {
        object? body = method != "POST" ? null
            : path.EndsWith("notice") ? new { plannedMoveOutDate = LeasePolicy.Today.AddDays(40) } : new { amount = 1000, method = "CASH" };
        using var response = await api.SendAsync(new HttpMethod(method), path, api.Token(role, userId), body);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task TenantNotice_AppearsInLandlordWarning()
    {
        using var notice = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/move-out-notice", api.Token("TENANT", "101"),
            new { plannedMoveOutDate = LeasePolicy.Today.AddDays(35), note = "Chuyển chỗ làm" });
        Assert.Equal(HttpStatusCode.OK, notice.StatusCode);
        async Task<int> CountFor(string landlord)
        {
            using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts/expiring", api.Token("LANDLORD", landlord));
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("data").EnumerateArray().Count(x => x.GetProperty("contractId").GetInt64() == 1);
        }
        Assert.Equal(1, await CountFor("1"));
        Assert.Equal(0, await CountFor("2"));
    }
}

public sealed class LeaseLifecycleFixture() : ServiceApiFixture("contract-service", "RentalManagement.Services.Contract")
{
    protected override async Task SeedAsync()
    {
        await using var db = new ContractDbContext(new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "service.db")};Pooling=False").Options);
        await db.Database.EnsureCreatedAsync();
        for (var i = 1; i <= 5; i++)
        {
            db.TenantProfiles.Add(new TenantProfile { Id = i, LandlordId = i, UserId = 100 + i, FullName = $"T{i}", IdentityCard = i.ToString("D12"), PhoneNumber = $"090000000{i}" });
            db.TenancyContracts.Add(new TenancyContract { Id = i, ContractCode = $"AUTH-{i}", TenantId = i, LandlordId = i, RoomId = i, RoomCode = $"P{i}", Status = "ACTIVE",
                StartDate = LeasePolicy.Today.AddMonths(-1), EndDate = i == 3 ? LeasePolicy.Today.AddDays(60) : LeasePolicy.Today.AddMonths(8), MonthlyRent = 2_000_000, DepositAmount = 2_000_000 });
        }
        await db.SaveChangesAsync();
    }
}
