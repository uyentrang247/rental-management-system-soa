using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

// Khách gửi yêu cầu gia hạn, chủ trọ duyệt hoặc từ chối
public class RenewalRequestTests
{
    private static async Task<(ContractDbContext Db, TenancyContract Contract, RenewalRequestSubService Service)> SeedAsync(string status = "ACTIVE", int endInDays = 20)
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Khách", IdentityCard = "079200000001", PhoneNumber = "0900000001", UserId = 77 };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract
        {
            ContractCode = "RR-1", LandlordId = 1, RoomId = 1, RoomCode = "P1", TenantId = tenant.Id, Status = status,
            StartDate = LeasePolicy.Today.AddMonths(-6), EndDate = LeasePolicy.Today.AddDays(endInDays), MonthlyRent = 3_000_000, DepositAmount = 3_000_000
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        return (db, contract, new RenewalRequestSubService(db, new ContractOrchestrationService(db, new Mock<IExternalServiceClient>().Object)));
    }

    [Fact]
    public async Task Approve_WithHigherRent_NeedsTenantConsent()
    {
        var (db, contract, service) = await SeedAsync();
        var oldEnd = contract.EndDate;
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 6, Note = " Ở thêm " })).Data!;
        Assert.Equal(oldEnd, (await db.TenancyContracts.AsNoTracking().SingleAsync()).EndDate); // gửi yêu cầu chưa đổi hợp đồng
        Assert.Equal(("Ở thêm", 6), (Assert.Single((await service.GetPendingAsync(1)).Data!).Note, request.ExtendMonths));
        Assert.Empty((await service.GetPendingAsync(2)).Data!);

        var approved = await service.ApproveAsync(contract.Id, request.Id, new() { NewMonthlyRent = 3_200_000 });
        Assert.True(approved.Success, approved.Message);
        var unchanged = await db.TenancyContracts.AsNoTracking().SingleAsync();
        Assert.Equal((oldEnd, 3_000_000m), (unchanged.EndDate, unchanged.MonthlyRent)); // khách chưa đồng ý thì chưa đổi gì
        Assert.Equal(("OFFERED", 3_200_000m), (Assert.Single((await service.GetNoticesAsync(77)).Data!).Status, request.OfferedMonthlyRent!.Value));
        Assert.Equal(409, (await service.ApproveAsync(contract.Id, request.Id, new())).StatusCode);
        Assert.Equal(409, (await service.MarkSeenAsync(contract.Id, request.Id)).StatusCode); // giá mới phải trả lời, không bỏ qua được
        Assert.Equal(409, (await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).StatusCode);

        var accepted = await service.AcceptOfferAsync(contract.Id, request.Id);
        Assert.Contains("thu bù 200,000", accepted.Message.Replace('.', ','));
        Assert.Equal(409, (await service.AcceptOfferAsync(contract.Id, request.Id)).StatusCode);
        Assert.Empty((await service.GetNoticesAsync(77)).Data!);

        db.ChangeTracker.Clear();
        var saved = await db.TenancyContracts.SingleAsync();
        Assert.Equal((oldEnd.AddMonths(6), 3_200_000m, 3_200_000m), (saved.EndDate, saved.MonthlyRent, saved.DepositAmount));
        Assert.Equal("APPROVED", (await db.ContractRenewalRequests.SingleAsync()).Status);
        Assert.Single(db.ContractRenewals);
        Assert.Empty((await service.GetPendingAsync(1)).Data!);
    }

    [Fact]
    public async Task Approve_SameRent_RenewsAtOnce_AndNotifiesTenant()
    {
        var (db, contract, service) = await SeedAsync();
        var oldEnd = contract.EndDate;
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 6 })).Data!;
        Assert.Equal(409, (await service.AcceptOfferAsync(contract.Id, request.Id)).StatusCode); // chưa có giá mới để đồng ý
        Assert.Empty((await service.GetNoticesAsync(77)).Data!);
        Assert.True((await service.ApproveAsync(contract.Id, request.Id, new() { NewMonthlyRent = 3_000_000 })).Success);
        Assert.Equal(409, (await service.ApproveAsync(contract.Id, request.Id, new())).StatusCode);
        Assert.Equal(oldEnd.AddMonths(6), (await db.TenancyContracts.AsNoTracking().SingleAsync()).EndDate);
        Assert.Equal("APPROVED", Assert.Single((await service.GetNoticesAsync(77)).Data!).Status);
        Assert.Single(db.ContractRenewals);
    }

    [Fact]
    public async Task Tenant_CanDeclineOffer_ContractStaysTheSame()
    {
        var (db, contract, service) = await SeedAsync();
        var oldEnd = contract.EndDate;
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 6 })).Data!;
        await service.ApproveAsync(contract.Id, request.Id, new() { NewMonthlyRent = 5_000_000 });
        Assert.True((await service.CancelAsync(contract.Id, request.Id)).Success);
        Assert.Equal(409, (await service.AcceptOfferAsync(contract.Id, request.Id)).StatusCode);
        var saved = await db.TenancyContracts.AsNoTracking().SingleAsync();
        Assert.Equal((oldEnd, 3_000_000m), (saved.EndDate, saved.MonthlyRent));
        Assert.Empty((await service.GetPendingAsync(1)).Data!);
    }

    [Fact]
    public async Task Rejection_NotifiesOnlyThatTenant_UntilSeen()
    {
        var (_, contract, service) = await SeedAsync();
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 6 })).Data!;
        Assert.Equal(409, (await service.MarkSeenAsync(contract.Id, request.Id)).StatusCode);
        await service.RejectAsync(contract.Id, request.Id, new() { Reason = "Đã có khách mới" });
        var notice = Assert.Single((await service.GetNoticesAsync(77)).Data!);
        Assert.Equal(("REJECTED", "Đã có khách mới"), (notice.Status, notice.ResponseNote));
        Assert.Empty((await service.GetNoticesAsync(78)).Data!);
        Assert.True((await service.MarkSeenAsync(contract.Id, request.Id)).Success);
        Assert.Empty((await service.GetNoticesAsync(77)).Data!);
    }

    [Fact]
    public async Task Reject_KeepsContract_AndTenantCanAskAgain()
    {
        var (db, contract, service) = await SeedAsync();
        var oldEnd = contract.EndDate;
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).Data!;
        Assert.Equal(409, (await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).StatusCode); // chỉ một yêu cầu chờ
        Assert.True((await service.RejectAsync(contract.Id, request.Id, new() { Reason = "Sửa phòng" })).Success);
        Assert.Equal(409, (await service.ApproveAsync(contract.Id, request.Id, new())).StatusCode);
        Assert.Equal(409, (await service.CancelAsync(contract.Id, request.Id)).StatusCode);
        Assert.Equal(oldEnd, (await db.TenancyContracts.AsNoTracking().SingleAsync()).EndDate);
        var history = Assert.Single((await service.GetByContractAsync(contract.Id)).Data!);
        Assert.Equal(("REJECTED", "Sửa phòng"), (history.Status, history.ResponseNote));
        Assert.True((await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).Success);
    }

    [Theory]
    [InlineData("DRAFT", 20, 3, 400)]
    [InlineData("ENDED", 20, 3, 400)]
    [InlineData("ACTIVE", 91, 3, 400)] // còn hơn 90 ngày, chưa được xin
    [InlineData("ACTIVE", 90, 3, 200)]
    [InlineData("ACTIVE", -70, 1, 400)] // quá hạn lâu, gia hạn 1 tháng vẫn hết hạn
    [InlineData("ACTIVE", -70, 6, 200)]
    public async Task Create_OnlyForContractsThatCanBeExtended(string status, int endInDays, int months, int expected)
    {
        var (_, contract, service) = await SeedAsync(status, endInDays);
        Assert.Equal(expected, (await service.CreateAsync(contract.Id, new() { ExtendMonths = months })).StatusCode);
    }

    [Fact]
    public async Task RenewalRequestAndMoveOutNotice_CannotCoexist()
    {
        var (db, contract, service) = await SeedAsync();
        var moveOut = new MoveOutSubService(db);
        var notice = new MoveOutNoticeDto { PlannedMoveOutDate = LeasePolicy.Today.AddDays(10) };
        var request = (await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).Data!;
        Assert.Equal(409, (await moveOut.NotifyAsync(contract.Id, notice)).StatusCode);
        Assert.True((await service.CancelAsync(contract.Id, request.Id)).Success);
        Assert.True((await moveOut.NotifyAsync(contract.Id, notice)).Success);
        Assert.Equal(409, (await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).StatusCode);
    }

    [Fact]
    public async Task DirectRenewal_ClosesPendingRequest()
    {
        var (db, contract, service) = await SeedAsync();
        await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 });
        Assert.True((await new ContractOrchestrationService(db, new Mock<IExternalServiceClient>().Object).RenewContractAsync(contract.Id, new() { ExtendMonths = 12 })).Success);
        Assert.Equal("APPROVED", (await db.ContractRenewalRequests.SingleAsync()).Status);
    }

    [Fact]
    public async Task OldDatabase_GetsRequestTable_WithoutLosingData()
    {
        var (db, contract, service) = await SeedAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE ContractRenewalRequests; ALTER TABLE TenancyContracts DROP COLUMN Notes;");
        await LeaseLifecycleSchema.EnsureAsync(db);
        await LeaseLifecycleSchema.EnsureAsync(db);
        Assert.True((await service.CreateAsync(contract.Id, new() { ExtendMonths = 3 })).Success);
        Assert.Single(await db.TenancyContracts.AsNoTracking().ToListAsync());
    }
}

public class RenewalRequestAuthorizationTests(LeaseLifecycleFixture api) : IClassFixture<LeaseLifecycleFixture>
{
    [Fact]
    public async Task OnlyOwnTenantRequests_AndOnlyOwnLandlordDecides()
    {
        const string root = "/api/contracts/3/renewal-requests";
        async Task<JsonElement> Send(HttpMethod method, string path, string role, string user, HttpStatusCode expected, object? body = null)
        {
            using var response = await api.SendAsync(method, path, api.Token(role, user), body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"{method} {path} {role} {user}: {(int)response.StatusCode} {text}");
            return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        }
        var body = new { extendMonths = 6 };
        await Send(HttpMethod.Post, root, "TENANT", "101", HttpStatusCode.Forbidden, body);
        await Send(HttpMethod.Post, root, "LANDLORD", "3", HttpStatusCode.Forbidden, body);
        await Send(HttpMethod.Post, root, "TENANT", "103", HttpStatusCode.BadRequest, new { extendMonths = 0 });
        var id = (await Send(HttpMethod.Post, root, "TENANT", "103", HttpStatusCode.OK, body)).GetProperty("data").GetProperty("id").GetInt64();

        await Send(HttpMethod.Get, root, "TENANT", "101", HttpStatusCode.Forbidden);
        await Send(HttpMethod.Get, "/api/contracts/renewal-requests/pending", "TENANT", "103", HttpStatusCode.Forbidden);
        Assert.Equal(1, (await Send(HttpMethod.Get, "/api/contracts/renewal-requests/pending", "LANDLORD", "3", HttpStatusCode.OK)).GetProperty("data").GetArrayLength());
        Assert.Equal(0, (await Send(HttpMethod.Get, "/api/contracts/renewal-requests/pending", "LANDLORD", "2", HttpStatusCode.OK)).GetProperty("data").GetArrayLength());

        var approve = $"{root}/{id}/approve";
        await Send(HttpMethod.Post, approve, "TENANT", "103", HttpStatusCode.Forbidden, new { });
        await Send(HttpMethod.Post, approve, "LANDLORD", "2", HttpStatusCode.Forbidden, new { });
        await Send(HttpMethod.Post, approve, "LANDLORD", "3", HttpStatusCode.BadRequest, new { newMonthlyRent = 499_999 });
        await Send(HttpMethod.Post, $"{root}/{id}/reject", "LANDLORD", "3", HttpStatusCode.BadRequest, new { reason = "  " });
        await Send(HttpMethod.Post, approve, "LANDLORD", "3", HttpStatusCode.OK, new { newMonthlyRent = 2_100_000 });
        await Send(HttpMethod.Post, $"{root}/{id}/accept", "LANDLORD", "3", HttpStatusCode.Forbidden, new { });
        await Send(HttpMethod.Post, $"{root}/{id}/accept", "TENANT", "101", HttpStatusCode.Forbidden, new { });
        await Send(HttpMethod.Post, $"{root}/{id}/seen", "TENANT", "101", HttpStatusCode.Forbidden, new { });
        await Send(HttpMethod.Get, "/api/contracts/renewal-requests/notices", "LANDLORD", "3", HttpStatusCode.Forbidden);
        Assert.Equal(1, (await Send(HttpMethod.Get, "/api/contracts/renewal-requests/notices", "TENANT", "103", HttpStatusCode.OK)).GetProperty("data").GetArrayLength());
        await Send(HttpMethod.Post, $"{root}/{id}/accept", "TENANT", "103", HttpStatusCode.OK, new { });
        await Send(HttpMethod.Post, approve, "LANDLORD", "3", HttpStatusCode.Conflict, new { newMonthlyRent = 2_000_000 });
    }
}
