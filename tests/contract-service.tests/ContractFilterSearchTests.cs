using System.Net;
using System.Text.Json;
using Moq;
using RentalManagement.Frontend.Models;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

// Sprint 2 - 3.3: Bộ lọc trạng thái chi tiết & tìm kiếm hợp đồng
public class ContractFilterSearchTests
{
    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("  ", new string[0])]
    [InlineData("active", new[] { "ACTIVE" })]
    [InlineData("TERMINATED", new[] { "ENDED" })]
    [InlineData("RECOVERY_REQUIRED, activating ,TERMINATING", new[] { "RECOVERY_REQUIRED", "ACTIVATING", "TERMINATING" })]
    [InlineData("ENDED,TERMINATED", new[] { "ENDED" })]
    public void StatusFilter_ParsesListsAndAliases(string? input, string[] expected)
    {
        Assert.Equal(expected, ContractStatusFilter.Parse(input));
    }

    [Theory]
    [InlineData("Nguyễn Văn Thuê", "nguyen van thue")]
    [InlineData("  ĐỖ   Hoàng  Nam ", "do hoang nam")]
    [InlineData("HD-202611-101", "hd-202611-101")]
    [InlineData(null, "")]
    public void Search_NormalizesVietnameseText(string? input, string expected)
    {
        Assert.Equal(expected, ContractSearch.Normalize(input));
    }

    private static async Task<IContractOrchestrationService> SeedAsync()
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenants = new[]
        {
            new TenantProfile { LandlordId = 1, UserId = 31, FullName = "Nguyễn Văn Thuê", IdentityCard = "052099001122", PhoneNumber = "0905111222" },
            new TenantProfile { LandlordId = 1, UserId = 32, FullName = "Lê Thị Minh Anh", IdentityCard = "052301003344", PhoneNumber = "0914222333" },
            new TenantProfile { LandlordId = 2, UserId = 33, FullName = "Nguyễn Văn Thuê", IdentityCard = "052098005566", PhoneNumber = "0988333444" }
        };
        db.TenantProfiles.AddRange(tenants);
        await db.SaveChangesAsync();
        var rows = new (string Code, string Room, int Tenant, long Landlord, string Status)[]
        {
            ("HD-202612-001", "P102", 0, 1, "ACTIVE"),
            ("HD-202612-002", "B102", 1, 1, "ENDED"),
            ("HD-202612-003", "P101", 1, 1, "DRAFT"),
            ("HD-202612-004", "P201", 0, 1, "RECOVERY_REQUIRED"),
            ("HD-202612-005", "P202", 0, 1, "TERMINATING"),
            ("HD-202612-006", "BM101", 2, 2, "ACTIVE")
        };
        var day = 0;
        foreach (var row in rows)
        {
            var contract = new TenancyContract
            {
                ContractCode = row.Code, RoomCode = row.Room, RoomId = 100 + day, TenantId = tenants[row.Tenant].Id,
                LandlordId = row.Landlord, Status = row.Status, MonthlyRent = 2_000_000,
                StartDate = DateTime.UtcNow.AddMonths(-1), EndDate = DateTime.UtcNow.AddMonths(6),
                CreatedAt = DateTime.UtcNow.AddDays(-10 + day++)
            };
            if (row.Code == "HD-202612-001")
                contract.Members.Add(new ContractMember { FullName = "Trần Bảo Ngọc", IdentityCard = "079200001111", PhoneNumber = "0900000000", IsActive = true });
            db.TenancyContracts.Add(contract);
        }
        await db.SaveChangesAsync();
        return new ContractOrchestrationService(db, Mock.Of<IExternalServiceClient>());
    }

    private static async Task<string[]> Codes(IContractOrchestrationService service, long? landlord, string? status, string? search, int? skip = null, int? take = null) =>
        (await service.GetContractsAsync(landlord, null, status, skip, take, search)).Data!.Select(c => c.ContractCode).ToArray();

    [Fact]
    public async Task FilterByGroupedStatuses()
    {
        var service = await SeedAsync();
        Assert.Equal(new[] { "HD-202612-002" }, await Codes(service, 1, "TERMINATED", null));
        Assert.Equal(new[] { "HD-202612-005", "HD-202612-004" }, await Codes(service, 1, "RECOVERY_REQUIRED,ACTIVATING,TERMINATING", null));
        Assert.Equal(new[] { "HD-202612-001" }, await Codes(service, 1, "ACTIVE", null)); // HĐ ACTIVE của chủ trọ 2 bị loại
    }

    [Theory]
    [InlineData("nguyen van thue", new[] { "HD-202612-005", "HD-202612-004", "HD-202612-001" })] // không dấu
    [InlineData("MINH ANH", new[] { "HD-202612-003", "HD-202612-002" })]                       // chữ hoa
    [InlineData("b102", new[] { "HD-202612-002" })]                                             // mã phòng
    [InlineData("202612-003", new[] { "HD-202612-003" })]                                       // một phần mã HĐ
    [InlineData("0914222333", new[] { "HD-202612-003", "HD-202612-002" })]                      // SĐT
    [InlineData("052099001122", new[] { "HD-202612-005", "HD-202612-004", "HD-202612-001" })]   // CCCD
    [InlineData("bao ngoc", new[] { "HD-202612-001" })]                                         // người ở ghép
    [InlineData("BM101", new string[0])]                                                        // HĐ của chủ trọ khác
    public async Task Search_IsAccentInsensitiveAndScoped(string keyword, string[] expected)
    {
        var service = await SeedAsync();
        Assert.Equal(expected, await Codes(service, 1, null, keyword));
    }

    [Fact]
    public async Task Search_CombinesWithStatusAndPaging()
    {
        var service = await SeedAsync();
        Assert.Equal(new[] { "HD-202612-001" }, await Codes(service, 1, "ACTIVE", "thue"));
        Assert.Equal(new[] { "HD-202612-004" }, await Codes(service, 1, null, "thue", skip: 1, take: 1));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("ENDED", "TERMINATED")]          // liên kết cũ vẫn hoạt động
    [InlineData("terminated", "TERMINATED")]
    [InlineData("RECOVERY_REQUIRED", "RECOVERY_REQUIRED")]
    [InlineData("DROP TABLE", null)]             // giá trị lạ -> "Tất cả"
    public void PortalTabs_OnlyAcceptKnownFilters(string? input, string? expected)
    {
        Assert.Equal(expected, ContractStatusTabs.Find(input)?.Value);
    }
}

// Tìm kiếm qua API giữ nguyên cô lập theo LandlordId / TenantUserId trích từ JWT
public class ContractSearchApiTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    private async Task<int[]> Ids(string query, string role, string id)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts?" + query, api.Token(role, id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).Order().ToArray();
    }

    [Fact]
    public async Task LandlordSearchNeverReturnsOtherLandlordsContracts()
    {
        Assert.Empty(await Ids("search=AUTH-2", "LANDLORD", "1"));               // HĐ 2 của chủ trọ 2
        Assert.Equal(new[] { 2 }, await Ids("search=AUTH-2", "LANDLORD", "2"));
        Assert.Equal(new[] { 3 }, await Ids("search=test%20tenant%203", "LANDLORD", "1"));
    }

    [Fact]
    public async Task TenantSearchIsLimitedToOwnContract()
    {
        Assert.Equal(new[] { 1 }, await Ids("search=auth", "TENANT", "101"));
        Assert.Empty(await Ids("search=AUTH-3", "TENANT", "101"));
    }

    [Fact]
    public async Task StatusListAndAlias_AreAccepted()
    {
        Assert.Equal(new[] { 1, 3 }, await Ids("status=ACTIVE,TERMINATED", "LANDLORD", "1"));
        Assert.Empty(await Ids("status=TERMINATED", "LANDLORD", "1"));
    }

    [Fact]
    public async Task TooLongSearch_Returns400()
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts?search=" + new string('a', 101), api.Token("LANDLORD", "1"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
