using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

namespace RentalManagement.Services.Contract.Tests;

// Sprint 2 - 3.1: Nghiệp vụ biên bản bàn giao tài sản
public class HandoverRecordTests
{
    private static async Task<(ContractDbContext Db, TenancyContract Contract)> SeedAsync(string status = "ACTIVE")
    {
        var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, UserId = 77, FullName = "Khách test", IdentityCard = "123456789012", PhoneNumber = "0900000001" };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract
        {
            ContractCode = "HANDOVER-1", LandlordId = 1, RoomId = 1, TenantId = tenant.Id, Status = status,
            DepositAmount = 3_000_000, MonthlyRent = 2_500_000,
            StartDate = DateTime.UtcNow.Date.AddMonths(-3), EndDate = DateTime.UtcNow.Date.AddMonths(3)
        };
        contract.HandoverRecords.Add(new HandoverRecord
        {
            HandoverType = "CHECK_IN", HandoverDate = contract.StartDate,
            ElectricMeterReading = 100, WaterMeterReading = 10, AssetChecklistJson = "[]"
        });
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        return (db, contract);
    }

    private static UpsertHandoverRecordDto CheckOut(int electric = 250, int water = 25, decimal damage = 0) => new()
    {
        HandoverType = "CHECK_OUT",
        HandoverDate = DateTime.UtcNow.Date,
        ElectricMeterReading = electric,
        WaterMeterReading = water,
        DamageCompensation = damage,
        Assets =
        {
            new HandoverAssetItemDto { Name = "Máy lạnh", Condition = "DAMAGED", Note = "Hỏng remote" },
            new HandoverAssetItemDto { Name = "Giường", Condition = "good" }
        }
    };

    [Fact]
    public async Task CreateCheckOut_SavesChecklistAndShowsInHistory()
    {
        var (db, contract) = await SeedAsync();
        var service = new HandoverSubService(db);

        var created = await service.CreateHandoverAsync(contract.Id, CheckOut(damage: 200_000));
        Assert.True(created.Success, created.Message);

        var raw = await db.HandoverRecords.AsNoTracking().SingleAsync(h => h.HandoverType == "CHECK_OUT");
        Assert.Contains("Máy lạnh", raw.AssetChecklistJson); // tiếng Việt lưu nguyên dạng, không bị mã hóa \uXXXX
        Assert.Equal(200_000, raw.DamageCompensation);

        var history = await service.GetHandoversAsync(contract.Id);
        Assert.Equal(new[] { "CHECK_IN", "CHECK_OUT" }, history.Data!.Select(h => h.HandoverType));
        var assets = history.Data![1].Assets;
        Assert.Equal(2, assets.Count);
        Assert.Equal("DAMAGED", assets[0].Condition);
        Assert.Equal("GOOD", assets[1].Condition); // tình trạng được chuẩn hóa chữ hoa
    }

    [Fact]
    public async Task OnlyOneRecordPerType()
    {
        var (db, contract) = await SeedAsync();
        var result = await new HandoverSubService(db).CreateHandoverAsync(contract.Id, new UpsertHandoverRecordDto
        {
            HandoverType = "CHECK_IN", HandoverDate = contract.StartDate, ElectricMeterReading = 100, WaterMeterReading = 10
        });
        Assert.Equal(409, result.StatusCode);
    }

    [Fact]
    public async Task UpdateCheckIn_ReplacesChecklistAndKeepsType()
    {
        var (db, contract) = await SeedAsync();
        var checkIn = await db.HandoverRecords.SingleAsync();
        var service = new HandoverSubService(db);

        var updated = await service.UpdateHandoverAsync(contract.Id, checkIn.Id, new UpsertHandoverRecordDto
        {
            HandoverType = "CHECK_IN", HandoverDate = contract.StartDate, ElectricMeterReading = 120, WaterMeterReading = 12,
            Assets = { new HandoverAssetItemDto { Name = "Tủ quần áo", Condition = "GOOD" } }
        });
        Assert.True(updated.Success, updated.Message);
        Assert.Equal(120, updated.Data!.ElectricMeterReading);
        Assert.Single(updated.Data.Assets);
        Assert.NotNull(updated.Data.UpdatedAt);

        var changeType = await service.UpdateHandoverAsync(contract.Id, checkIn.Id, CheckOut());
        Assert.Equal(400, changeType.StatusCode);
    }

    [Theory]
    [InlineData(99, 25, 0)]     // điện trả phòng nhỏ hơn lúc nhận phòng
    [InlineData(250, 9, 0)]     // nước trả phòng nhỏ hơn lúc nhận phòng
    public async Task CheckOutReadings_CannotGoBelowCheckIn(int electric, int water, decimal damage)
    {
        var (db, contract) = await SeedAsync();
        var result = await new HandoverSubService(db).CreateHandoverAsync(contract.Id, CheckOut(electric, water, damage));
        Assert.Equal(400, result.StatusCode);
        Assert.False(await db.HandoverRecords.AnyAsync(h => h.HandoverType == "CHECK_OUT"));
    }

    [Fact]
    public async Task CheckIn_CannotCarryDamageCompensation()
    {
        var (db, contract) = await SeedAsync();
        var checkIn = await db.HandoverRecords.SingleAsync();
        var result = await new HandoverSubService(db).UpdateHandoverAsync(contract.Id, checkIn.Id, new UpsertHandoverRecordDto
        {
            HandoverType = "CHECK_IN", HandoverDate = contract.StartDate, DamageCompensation = 50_000
        });
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task DuplicateAssetNames_AreRejected()
    {
        var (db, contract) = await SeedAsync();
        var dto = CheckOut();
        dto.Assets.Add(new HandoverAssetItemDto { Name = "  máy lạnh ", Condition = "GOOD" });
        var result = await new HandoverSubService(db).CreateHandoverAsync(contract.Id, dto);
        Assert.Equal(400, result.StatusCode);
    }

    [Theory]
    [InlineData("DRAFT")]    // HĐ nháp chưa thể trả phòng
    [InlineData("ENDED")]    // HĐ đã thanh lý: biên bản bị khóa
    [InlineData("RECOVERY_REQUIRED")]
    public async Task CheckOut_RequiresActiveContract(string status)
    {
        var (db, contract) = await SeedAsync(status);
        var result = await new HandoverSubService(db).CreateHandoverAsync(contract.Id, CheckOut());
        Assert.False(result.Success);
        Assert.False(await db.HandoverRecords.AnyAsync(h => h.HandoverType == "CHECK_OUT"));
    }

    [Fact]
    public async Task EndedContract_LocksExistingRecords()
    {
        var (db, contract) = await SeedAsync("ENDED");
        var checkIn = await db.HandoverRecords.SingleAsync();
        var result = await new HandoverSubService(db).UpdateHandoverAsync(contract.Id, checkIn.Id, new UpsertHandoverRecordDto
        {
            HandoverType = "CHECK_IN", HandoverDate = contract.StartDate, ElectricMeterReading = 1
        });
        Assert.Equal(409, result.StatusCode);
    }

    [Fact]
    public async Task RecordOfAnotherContract_IsNotFound()
    {
        var (db, contract) = await SeedAsync();
        var other = new TenancyContract
        {
            ContractCode = "HANDOVER-2", LandlordId = 2, RoomId = 2, TenantId = contract.TenantId, Status = "ACTIVE",
            StartDate = contract.StartDate, EndDate = contract.EndDate
        };
        other.HandoverRecords.Add(new HandoverRecord { HandoverType = "CHECK_IN", HandoverDate = other.StartDate });
        db.TenancyContracts.Add(other);
        await db.SaveChangesAsync();
        var foreignRecord = other.HandoverRecords.Single();

        // Không được sửa biên bản của HĐ khác bằng cách ghép id HĐ của mình
        var result = await new HandoverSubService(db).UpdateHandoverAsync(contract.Id, foreignRecord.Id, new UpsertHandoverRecordDto
        {
            HandoverType = "CHECK_IN", HandoverDate = other.StartDate
        });
        Assert.Equal(404, result.StatusCode);
    }

    [Fact]
    public void LegacyChecklistJson_DoesNotBreakDetails()
    {
        Assert.Empty(HandoverSubService.ParseAssets(null));
        Assert.Empty(HandoverSubService.ParseAssets("[]"));
        Assert.Empty(HandoverSubService.ParseAssets("Giường, tủ (ghi chú cũ)"));
    }

    [Fact]
    public async Task Terminate_ReusesPreparedCheckOutRecord()
    {
        var (db, contract) = await SeedAsync();
        var service = new HandoverSubService(db);
        Assert.True((await service.CreateHandoverAsync(contract.Id, CheckOut(damage: 100_000))).Success);

        var remote = new Mock<IExternalServiceClient>();
        remote.Setup(x => x.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        remote.Setup(x => x.IsFinalPeriodBilledAsync(contract.Id, 1, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        remote.Setup(x => x.UpdateRoomStatusAsync(1, "AVAILABLE", contract.Id)).ReturnsAsync(true);
        remote.Setup(x => x.DeactivateTenantAccountAsync(77)).ReturnsAsync(true);

        var result = await new ContractOrchestrationService(db, remote.Object).TerminateContractAsync(contract.Id, new TerminateContractDto
        {
            ActualEndDate = DateTime.UtcNow.Date, FinalElectricReading = 260, FinalWaterReading = 26, DamageCompensation = 150_000
        });
        Assert.True(result.Success, result.Message);

        db.ChangeTracker.Clear();
        var checkOuts = await db.HandoverRecords.Where(h => h.ContractId == contract.Id && h.HandoverType == "CHECK_OUT").ToListAsync();
        var checkOut = Assert.Single(checkOuts); // không sinh biên bản trả phòng thứ hai
        Assert.Equal(260, checkOut.ElectricMeterReading);
        Assert.Equal(150_000, checkOut.DamageCompensation);
        Assert.Contains("Máy lạnh", checkOut.AssetChecklistJson); // giữ danh sách thiết bị đã kiểm kê
    }
}

// Phân quyền API biên bản bàn giao: LANDLORD sở hữu HĐ & ADMIN được lập/sửa, TENANT chỉ xem đúng HĐ mình.
// Dữ liệu mẫu (ContractApiFixture): HĐ 1, 3 của chủ trọ 1; HĐ 2, 4 của chủ trọ 2; khách 101 thuê HĐ 1, khách 202 thuê HĐ 2.
public class HandoverAuthorizationTests(ContractApiFixture api) : IClassFixture<ContractApiFixture>
{
    private static object CheckOutBody => new
    {
        handoverType = "CHECK_OUT", handoverDate = DateTime.UtcNow.Date, electricMeterReading = 10, waterMeterReading = 5,
        damageCompensation = 0, assets = new[] { new { name = "Giường", condition = "GOOD" } }
    };

    [Theory]
    [InlineData("LANDLORD", "1", 200)]
    [InlineData("TENANT", "101", 200)]
    [InlineData("ADMIN", "9", 200)]
    [InlineData("LANDLORD", "2", 403)]
    [InlineData("TENANT", "202", 403)]
    public async Task ReadHandovers_IsScopedToContractOwnerAndTenant(string role, string id, int status)
    {
        using var response = await api.SendAsync(HttpMethod.Get, "/api/contracts/1/handovers", api.Token(role, id));
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task AnonymousCannotReadHandovers()
    {
        using var response = await api.Client.GetAsync("/api/contracts/1/handovers");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("TENANT", "101")]   // khách thuê đúng HĐ vẫn không được lập
    [InlineData("LANDLORD", "2")]   // chủ trọ khác
    public async Task CreateHandover_RejectsTenantAndOtherLandlord(string role, string id)
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/handovers", api.Token(role, id), CheckOutBody);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task UpdateHandover_RejectsTenant()
    {
        using var response = await api.SendAsync(HttpMethod.Put, "/api/contracts/1/handovers/1", api.Token("TENANT", "101"), CheckOutBody);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OwnerCreatesCheckOut_AndTenantSeesIt()
    {
        using var created = await api.SendAsync(HttpMethod.Post, "/api/contracts/3/handovers", api.Token("LANDLORD", "1"), CheckOutBody);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        // Khách thuê HĐ 3 là user 303 (TenantId 3 * 101)
        using var read = await api.SendAsync(HttpMethod.Get, "/api/contracts/3/handovers", api.Token("TENANT", "303"));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var json = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        var record = Assert.Single(json.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal("CHECK_OUT", record.GetProperty("handoverType").GetString());
        Assert.Equal("Giường", record.GetProperty("assets")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task InvalidPayload_Returns400()
    {
        using var response = await api.SendAsync(HttpMethod.Post, "/api/contracts/1/handovers", api.Token("LANDLORD", "1"),
            new { handoverType = "MOVE", handoverDate = DateTime.UtcNow, electricMeterReading = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
