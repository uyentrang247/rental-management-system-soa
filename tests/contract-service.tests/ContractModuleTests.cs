using System;
using System.Threading.Tasks;
using Moq;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;
using Xunit;

namespace RentalManagement.Services.Contract.Tests;

public class ContractModuleTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public async Task Termination_RemoteFailureKeepsPersistedContractActive(bool roomUpdated, bool accountUpdated, bool compensationSucceeds)
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Test", IdentityCard = "123456789012", PhoneNumber = "0900000001", UserId = 77 };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();
        var contract = new TenancyContract
        {
            ContractCode = "FAILURE-TEST", LandlordId = 1, RoomId = 104, TenantId = tenant.Id,
            Status = "ACTIVE", MonthlyRent = 2000000, DepositAmount = 2000000,
            StartDate = DateTime.UtcNow.AddMonths(-1), EndDate = DateTime.UtcNow.AddMonths(1)
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        var external = new Mock<IExternalServiceClient>();
        external.Setup(x => x.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        external.Setup(x => x.IsFinalPeriodBilledAsync(It.IsAny<long>(), 104, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        external.Setup(x => x.UpdateRoomStatusAsync(104, "AVAILABLE", It.IsAny<long>())).ReturnsAsync(roomUpdated);
        external.Setup(x => x.UpdateRoomStatusAsync(104, "OCCUPIED", It.IsAny<long>())).ReturnsAsync(compensationSucceeds);
        external.Setup(x => x.DeactivateTenantAccountAsync(77)).ReturnsAsync(accountUpdated);
        var result = await new ContractOrchestrationService(db, external.Object)
            .TerminateContractAsync(contract.Id, new TerminateContractDto());
        Assert.False(result.Success);
        db.ChangeTracker.Clear();
        Assert.Equal(compensationSucceeds ? "ACTIVE" : "RECOVERY_REQUIRED", (await db.TenancyContracts.FindAsync(contract.Id))!.Status);
        Assert.Empty(db.HandoverRecords);
        if (roomUpdated) external.Verify(x => x.UpdateRoomStatusAsync(104, "OCCUPIED", It.IsAny<long>()), Times.Once);
        else external.Verify(x => x.DeactivateTenantAccountAsync(77), Times.Never);
    }
    // --- TEST SUITE 1: QUẢN LÝ KHÁCH THUÊ ---

    [Fact]
    public async Task CreateTenant_ValidData_ReturnsSuccess()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new TenantSubService(db);

        var result = await service.CreateAsync(new CreateTenantDto
        {
            LandlordId = 1,
            FullName = "Nguyễn Văn An",
            IdentityCard = "052200001234",
            PhoneNumber = "0905123456"
        });

        Assert.True(result.Success);
        Assert.Equal("Nguyễn Văn An", result.Data!.FullName);
    }

    [Fact]
    public async Task CreateTenant_DuplicateIdentityCard_Returns409Conflict()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new TenantSubService(db);

        var dto = new CreateTenantDto
        {
            LandlordId = 1,
            FullName = "Nguyễn Văn An",
            IdentityCard = "052200001234",
            PhoneNumber = "0905123456"
        };
        await service.CreateAsync(dto);

        var duplicateResult = await service.CreateAsync(dto);

        Assert.False(duplicateResult.Success);
        Assert.Equal(409, duplicateResult.StatusCode);
    }

    // --- TEST SUITE 2: NGƯỜI Ở GHÉP & GIỚI HẠN SỨC CHỨA ---

    [Fact]
    public async Task AddMember_ExceedsMaxOccupants_Returns400BadRequest()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Chủ hộ", IdentityCard = "111111111111", PhoneNumber = "0901111111" };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();

        // Phòng tối đa 2 người (1 chủ hộ + tối đa 1 người ở ghép)
        var contract = new TenancyContract
        {
            ContractCode = "HD-202611-001",
            LandlordId = 1,
            RoomId = 101,
            RoomCode = "P101",
            RoomMaxOccupants = 2,
            TenantId = tenant.Id,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddMonths(6),
            MonthlyRent = 3000000,
            DepositAmount = 3000000,
            Status = "ACTIVE"
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();

        var memberService = new ContractMemberSubService(db);

        // Thêm người thứ 2 (1 + 1 = 2 người -> Thành công)
        var firstAdd = await memberService.AddMemberAsync(contract.Id, new AddContractMemberDto
        {
            FullName = "Người ở ghép 1",
            IdentityCard = "222222222222",
            PhoneNumber = "0902222222",
            Relationship = "Bạn cùng phòng"
        });
        Assert.True(firstAdd.Success);

        // Thêm người thứ 3 (vượt giới hạn 2 người -> Bị chặn)
        var secondAdd = await memberService.AddMemberAsync(contract.Id, new AddContractMemberDto
        {
            FullName = "Người ở ghép 2",
            IdentityCard = "333333333333",
            PhoneNumber = "0903333333",
            Relationship = "Bạn cùng phòng"
        });
        Assert.False(secondAdd.Success);
        Assert.Equal(400, secondAdd.StatusCode);
    }

    // --- TEST SUITE 3: LUỒNG NGHIỆP VỤ HỢP ĐỒNG (UC-01 -> UC-04) ---

    [Fact]
    public async Task CreateDraft_DurationLessThan30Days_Returns400BadRequest()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var mockExternal = new Mock<IExternalServiceClient>();
        var service = new ContractOrchestrationService(db, mockExternal.Object);

        var result = await service.CreateDraftAsync(new CreateContractDto
        {
            LandlordId = 1,
            RoomId = 101,
            TenantId = 1,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddDays(15), // Chỉ 15 ngày < 3 tháng
            MonthlyRent = 2500000
        });

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task ActivateContract_ValidDraft_ProvisionsAccountAndUpdatesRoomOccupied()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Trần Thị Bình", IdentityCard = "052200009999", PhoneNumber = "0909888777" };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();

        var contract = new TenancyContract
        {
            ContractCode = "HD-202611-002",
            LandlordId = 1,
            RoomId = 102,
            RoomCode = "P102",
            RoomMaxOccupants = 2,
            TenantId = tenant.Id,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddMonths(12),
            MonthlyRent = 3500000,
            DepositAmount = 3500000,
            Status = "DRAFT"
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();

        var mockExternal = new Mock<IExternalServiceClient>();
        db.DepositReceipts.Add(new DepositReceipt { ContractId = contract.Id, PayerName = tenant.FullName, Amount = 3500000 });
        await db.SaveChangesAsync();
        mockExternal.Setup(x => x.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>()))
            .ReturnsAsync(new ProvisionTenantResponse { UserId = 88, Username = "0909888777" });
        mockExternal.Setup(x => x.UpdateRoomStatusAsync(102, "OCCUPIED", It.IsAny<long>()))
            .ReturnsAsync(true);

        var service = new ContractOrchestrationService(db, mockExternal.Object);
        var result = await service.ActivateContractAsync(contract.Id);

        Assert.True(result.Success);
        var updatedContract = await db.TenancyContracts.FindAsync(contract.Id);
        Assert.Equal("ACTIVE", updatedContract!.Status);
        Assert.Equal(88, tenant.UserId);
    }

    [Fact]
    public async Task TerminateContract_FinalPeriodNotBilled_BlocksTerminationAC05()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Lê Văn Cường", IdentityCard = "052200008888", PhoneNumber = "0908777666", UserId = 99 };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();

        var contract = new TenancyContract
        {
            ContractCode = "HD-202611-003",
            LandlordId = 1,
            RoomId = 103,
            RoomCode = "P103",
            TenantId = tenant.Id,
            StartDate = DateTime.UtcNow.AddMonths(-6),
            EndDate = DateTime.UtcNow.AddMonths(6),
            MonthlyRent = 3000000,
            DepositAmount = 3000000,
            Status = "ACTIVE"
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();

        var mockExternal = new Mock<IExternalServiceClient>();
        mockExternal.Setup(x => x.IsFinalPeriodBilledAsync(contract.Id, 103, It.IsAny<TerminateContractDto>())).ReturnsAsync(false);

        var service = new ContractOrchestrationService(db, mockExternal.Object);
        var result = await service.TerminateContractAsync(contract.Id, new TerminateContractDto
        {
            ActualEndDate = DateTime.UtcNow
        });

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("ACTIVE", (await db.TenancyContracts.FindAsync(contract.Id))!.Status);
        mockExternal.Verify(x => x.UpdateRoomStatusAsync(It.IsAny<long>(), It.IsAny<string>(), It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task TerminateContract_AllPaid_SettlesDepositReleasesRoomAndDeactivatesUser()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = new TenantProfile { LandlordId = 1, FullName = "Phạm Minh Đức", IdentityCard = "052200007777", PhoneNumber = "0907666555", UserId = 77 };
        db.TenantProfiles.Add(tenant);
        await db.SaveChangesAsync();

        var contract = new TenancyContract
        {
            ContractCode = "HD-202611-004",
            LandlordId = 1,
            RoomId = 104,
            RoomCode = "P104",
            TenantId = tenant.Id,
            StartDate = DateTime.UtcNow.AddMonths(-6),
            EndDate = DateTime.UtcNow, // trả phòng đúng hạn
            MonthlyRent = 3000000,
            DepositAmount = 3000000,
            Status = "ACTIVE"
        };
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();

        var mockExternal = new Mock<IExternalServiceClient>();
        mockExternal.Setup(x => x.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        mockExternal.Setup(x => x.IsFinalPeriodBilledAsync(It.IsAny<long>(), 104, It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        mockExternal.Setup(x => x.UpdateRoomStatusAsync(104, "AVAILABLE", It.IsAny<long>())).ReturnsAsync(true);
        mockExternal.Setup(x => x.DeactivateTenantAccountAsync(77)).ReturnsAsync(true);

        var service = new ContractOrchestrationService(db, mockExternal.Object);
        var result = await service.TerminateContractAsync(contract.Id, new TerminateContractDto
        {
            ActualEndDate = DateTime.UtcNow,
            DamageCompensation = 500000, // Khấu trừ hư hỏng 500k
            UnpaidInvoiceAmount = 0,
            TerminationNote = "Hết hạn hợp đồng, khấu trừ làm vỡ kính"
        });

        Assert.True(result.Success);
        var endedContract = await db.TenancyContracts.FindAsync(contract.Id);
        Assert.Equal("ENDED", endedContract!.Status);
        Assert.Equal(2500000, endedContract.DepositRefundAmount); // Cọc 3tr - 500k = Hoàn 2.5tr
        mockExternal.Verify(x => x.UpdateRoomStatusAsync(104, "AVAILABLE", It.IsAny<long>()), Times.Once);
        mockExternal.Verify(x => x.DeactivateTenantAccountAsync(77), Times.Once);
    }
}
