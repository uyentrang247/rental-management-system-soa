using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Moq;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.DTOs;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;
using Xunit;

namespace RentalManagement.Services.Contract.Tests;

// Ràng buộc nhập liệu và nghiệp vụ của khách thuê, hợp đồng, người ở ghép, bàn giao và trả phòng
public class TenancyConstraintTests
{
    private static int _seq;
    private static string Card() => (79_200_000_000 + ++_seq).ToString("D12");
    private static string Phone() => "09" + (10_000_000 + ++_seq);

    private static CreateTenantDto TenantDto(Action<CreateTenantDto>? edit = null)
    {
        var dto = new CreateTenantDto { FullName = "Nguyễn Thị Ánh", IdentityCard = Card(), PhoneNumber = Phone(), DateOfBirth = new DateTime(2000, 1, 1) };
        edit?.Invoke(dto);
        return dto;
    }

    private static bool IsValid(object dto) => Validator.TryValidateObject(dto, new ValidationContext(dto), new List<ValidationResult>(), true);

    private static async Task<TenantProfile> AddTenantAsync(ContractDbContext db) =>
        (await new TenantSubService(db).CreateAsync(TenantDto())).Data!;

    private static async Task<TenancyContract> AddContractAsync(ContractDbContext db, string status, long roomId = 1, int capacity = 3, TenantProfile? tenant = null)
    {
        tenant ??= await AddTenantAsync(db);
        var contract = new TenancyContract
        {
            ContractCode = $"HD-RB-{++_seq}", LandlordId = 1, RoomId = roomId, RoomCode = $"P{roomId}", RoomMaxOccupants = capacity,
            TenantId = tenant.Id, Status = status, StartDate = LeasePolicy.Today.AddMonths(-1), EndDate = LeasePolicy.Today.AddMonths(6),
            MonthlyRent = 2_000_000, DepositAmount = 2_000_000
        };
        contract.HandoverRecords.Add(new HandoverRecord { HandoverType = "CHECK_IN", HandoverDate = contract.StartDate, ElectricMeterReading = 100, WaterMeterReading = 10 });
        db.TenancyContracts.Add(contract);
        await db.SaveChangesAsync();
        return contract;
    }

    private static Mock<IExternalServiceClient> External()
    {
        var external = new Mock<IExternalServiceClient>();
        external.Setup(x => x.CheckRoomAvailabilityAsync(It.IsAny<long>())).ReturnsAsync((true, 3, "P.ROOM"));
        external.Setup(x => x.GetOutstandingDebtAsync(It.IsAny<long>())).ReturnsAsync(new BillingDebtSnapshot());
        external.Setup(x => x.IsFinalPeriodBilledAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<TerminateContractDto>())).ReturnsAsync(true);
        external.Setup(x => x.UpdateRoomStatusAsync(It.IsAny<long>(), It.IsAny<string>(), It.IsAny<long>())).ReturnsAsync(true);
        external.Setup(x => x.ProvisionTenantAccountAsync(It.IsAny<ProvisionTenantRequest>())).ReturnsAsync(new ProvisionTenantResponse { UserId = 7 });
        return external;
    }

    private static ContractOrchestrationService Service(ContractDbContext db) => new(db, External().Object);

    private static CreateContractDto Draft(long tenantId, Action<CreateContractDto>? edit = null)
    {
        var dto = new CreateContractDto { LandlordId = 1, RoomId = 1, TenantId = tenantId, StartDate = LeasePolicy.Today, TermMonths = 6, MonthlyRent = 2_000_000, DepositAmount = 2_000_000 };
        edit?.Invoke(dto);
        return dto;
    }

    private static AddContractMemberDto Member(string? card = null) => new() { FullName = "Lê Văn Ghép", IdentityCard = card ?? Card(), PhoneNumber = Phone() };

    [Theory]
    [InlineData("Nguyễn Văn An", true)]
    [InlineData("Y Moan Ê-ban", true)]
    [InlineData("  Lê Bình  ", true)]
    [InlineData("   ", false)]
    [InlineData("A", false)]
    [InlineData("Nguyễn Văn 1", false)]
    [InlineData("<b>An</b>", false)]
    public void PersonName_OnlyAcceptsLetters(string name, bool valid)
    {
        Assert.Equal(valid, IsValid(TenantDto(d => d.FullName = name)));
        var member = Member();
        member.FullName = name;
        Assert.Equal(valid, IsValid(member));
    }

    [Theory]
    [InlineData("07920000001")]
    [InlineData("07920000000a")]
    [InlineData("٠٧٩٢٠٠٠٠٠٠٠١")]
    public void IdentityCard_MustBeTwelveAsciiDigits(string card) => Assert.False(IsValid(TenantDto(d => d.IdentityCard = card)));

    [Fact]
    public async Task Tenant_BirthDate_MustBeAdultAndNotFuture()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new TenantSubService(db);
        foreach (var birth in new[] { LeasePolicy.Today.AddDays(1), LeasePolicy.Today.AddYears(-18).AddDays(1), new DateTime(1800, 1, 1) })
            Assert.Equal(400, (await service.CreateAsync(TenantDto(d => d.DateOfBirth = birth))).StatusCode);
        Assert.True((await service.CreateAsync(TenantDto(d => d.DateOfBirth = LeasePolicy.Today.AddYears(-18)))).Success);
    }

    [Fact]
    public async Task Tenant_PhoneIsUniquePerLandlord_OnCreateAndUpdate()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new TenantSubService(db);
        var first = await AddTenantAsync(db);
        var second = await AddTenantAsync(db);
        Assert.Equal(409, (await service.CreateAsync(TenantDto(d => d.PhoneNumber = first.PhoneNumber))).StatusCode);
        Assert.Equal(409, (await service.UpdateAsync(second.Id, TenantDto(d => { d.IdentityCard = second.IdentityCard; d.PhoneNumber = first.PhoneNumber; }))).StatusCode);
        Assert.True((await service.CreateAsync(TenantDto(d => { d.LandlordId = 2; d.PhoneNumber = first.PhoneNumber; }))).Success);
        Assert.True((await service.UpdateAsync(second.Id, TenantDto(d => { d.IdentityCard = second.IdentityCard; d.PhoneNumber = second.PhoneNumber; }))).Success);
    }

    [Fact]
    public async Task Tenant_WithContract_CannotChangeCardOrBeDeleted()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new TenantSubService(db);
        var signed = await AddTenantAsync(db);
        await AddContractAsync(db, "ENDED", tenant: signed);
        Assert.Equal(409, (await service.UpdateAsync(signed.Id, TenantDto(d => d.PhoneNumber = signed.PhoneNumber))).StatusCode);
        Assert.Equal(409, (await service.DeleteAsync(signed.Id)).StatusCode);

        var free = await AddTenantAsync(db);
        var card = free.IdentityCard;
        var newCard = Card();
        Assert.Equal(newCard, (await service.UpdateAsync(free.Id, TenantDto(d => d.IdentityCard = newCard))).Data!.IdentityCard);
        Assert.True((await service.DeleteAsync(free.Id)).Success);
        Assert.True((await service.CreateAsync(TenantDto(d => d.IdentityCard = card))).Success);
        Assert.Equal(404, (await service.DeleteAsync(999)).StatusCode);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(499_999, 499_999)]
    [InlineData(2_000_000.5, 3_000_000)]
    [InlineData(2_000_000, 2_000_000.5)]
    public async Task Draft_RejectsUnrealisticMoney(double rent, double deposit)
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = await AddTenantAsync(db);
        var result = await Service(db).CreateDraftAsync(Draft(tenant.Id, d => { d.MonthlyRent = (decimal)rent; d.DepositAmount = (decimal)deposit; }));
        Assert.Equal(400, result.StatusCode);
        Assert.Empty(db.TenancyContracts);
    }

    [Fact]
    public async Task Draft_AcceptsMinimumRent()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = await AddTenantAsync(db);
        var result = await Service(db).CreateDraftAsync(Draft(tenant.Id, d => { d.MonthlyRent = 500_000; d.DepositAmount = 500_000; }));
        Assert.True(result.Success, result.Message);
    }

    [Theory]
    [InlineData(-4, 12, 400)]
    [InlineData(4, 12, 400)]
    [InlineData(-3, 3, 400)] // hết hạn đúng hôm nay
    [InlineData(-3, 6, 200)]
    [InlineData(3, 6, 200)]
    public async Task Draft_StartDateMustBeNearToday(int offsetMonths, int term, int expected)
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = await AddTenantAsync(db);
        var result = await Service(db).CreateDraftAsync(Draft(tenant.Id, d => { d.StartDate = LeasePolicy.Today.AddMonths(offsetMonths); d.TermMonths = term; }));
        Assert.Equal(expected, result.StatusCode);
    }

    [Fact]
    public async Task Draft_TakesCapacityFromRoom_KeepsNotes_AndBlocksSecondDraft()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var first = await AddTenantAsync(db);
        var second = await AddTenantAsync(db);
        var created = await Service(db).CreateDraftAsync(Draft(first.Id, d => { d.RoomMaxOccupants = 99; d.RoomCode = "GIA"; d.Notes = " Không nuôi thú cưng "; }));
        Assert.Equal((3, "P.ROOM", "Không nuôi thú cưng"), (created.Data!.RoomMaxOccupants, created.Data.RoomCode, created.Data.Notes));

        Assert.Equal(409, (await Service(db).CreateDraftAsync(Draft(second.Id))).StatusCode);
        created.Data.Status = "CANCELLED";
        await db.SaveChangesAsync();
        Assert.True((await Service(db).CreateDraftAsync(Draft(second.Id))).Success);
    }

    [Fact]
    public async Task OnePerson_CannotLiveInTwoRooms()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var members = new ContractMemberSubService(db);
        var active = await AddContractAsync(db, "ACTIVE", roomId: 5);
        var roommate = (await members.AddMemberAsync(active.Id, Member())).Data!;

        Assert.Equal(409, (await Service(db).CreateDraftAsync(Draft(active.TenantId))).StatusCode);
        var draft = await AddContractAsync(db, "DRAFT", roomId: 6);
        Assert.Equal(409, (await members.AddMemberAsync(draft.Id, Member(roommate.IdentityCard))).StatusCode);
        Assert.Equal(409, (await members.AddMemberAsync(draft.Id, Member(active.Tenant!.IdentityCard))).StatusCode);

        Assert.True((await members.RemoveMemberAsync(active.Id, roommate.Id)).Success);
        Assert.True((await members.AddMemberAsync(draft.Id, Member(roommate.IdentityCard))).Success);
    }

    [Fact]
    public async Task Activation_RechecksExpiryCapacityAndResidency()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var tenant = await AddTenantAsync(db);
        var draft = await AddContractAsync(db, "DRAFT", tenant: tenant);
        db.DepositReceipts.Add(new DepositReceipt { ContractId = draft.Id, PayerName = "A", Amount = 2_000_000, PaidAt = DateTime.UtcNow });
        var other = await AddContractAsync(db, "ACTIVE", roomId: 8, tenant: tenant);
        Assert.Equal(409, (await Service(db).ActivateContractAsync(draft.Id)).StatusCode);
        other.Status = "ENDED";

        draft.EndDate = LeasePolicy.Today;
        await db.SaveChangesAsync();
        Assert.Equal(400, (await Service(db).ActivateContractAsync(draft.Id)).StatusCode);
        draft.EndDate = LeasePolicy.Today.AddMonths(3);

        draft.RoomMaxOccupants = 1;
        db.ContractMembers.Add(new ContractMember { ContractId = draft.Id, FullName = "B", IdentityCard = Card(), PhoneNumber = Phone() });
        await db.SaveChangesAsync();
        Assert.Equal(400, (await Service(db).ActivateContractAsync(draft.Id)).StatusCode);
        draft.RoomMaxOccupants = 2;
        await db.SaveChangesAsync();

        var result = await Service(db).ActivateContractAsync(draft.Id);
        Assert.True(result.Success, result.Message);
    }

    [Theory]
    [InlineData("ENDED", 400)]
    [InlineData("CANCELLED", 400)]
    [InlineData("RECOVERY_REQUIRED", 409)]
    [InlineData("TERMINATING", 409)]
    public async Task Members_AreLockedUnlessDraftOrActive(string status, int addCode)
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new ContractMemberSubService(db);
        var contract = await AddContractAsync(db, "ACTIVE");
        var member = (await service.AddMemberAsync(contract.Id, Member())).Data!;
        contract.Status = status;
        await db.SaveChangesAsync();
        Assert.Equal(addCode, (await service.AddMemberAsync(contract.Id, Member())).StatusCode);
        Assert.Equal(409, (await service.RemoveMemberAsync(contract.Id, member.Id)).StatusCode);
        Assert.Single(db.ContractMembers);
    }

    [Fact]
    public async Task Member_WhoPaidDeposit_CannotBeRemovedFromDraft_UntilReceiptCancelled()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var members = new ContractMemberSubService(db);
        var deposits = new DepositSubService(db);
        var contract = await AddContractAsync(db, "DRAFT");
        var member = (await members.AddMemberAsync(contract.Id, Member())).Data!;
        var summary = await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1_000_000, MemberId = member.Id }, 1);
        Assert.Equal(409, (await members.RemoveMemberAsync(contract.Id, member.Id)).StatusCode);
        await deposits.RemoveReceiptAsync(contract.Id, summary.Data!.Receipts[0].Id);
        Assert.True((await members.RemoveMemberAsync(contract.Id, member.Id)).Success);
    }

    [Fact]
    public async Task Deposit_SmallAmountOnlyAllowedWhenItIsTheRemainder()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var deposits = new DepositSubService(db);
        var contract = await AddContractAsync(db, "DRAFT");
        Assert.Equal(400, (await deposits.AddReceiptAsync(contract.Id, new() { Amount = 999 }, 1)).StatusCode);
        Assert.Equal(400, (await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1_000.5m }, 1)).StatusCode);
        Assert.True((await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1_999_999 }, 1)).Success);
        Assert.True((await deposits.AddReceiptAsync(contract.Id, new() { Amount = 1 }, 1)).Data!.IsFullyCollected);
    }

    [Fact]
    public async Task Handover_DatesAndDamageNeedToMakeSense()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var service = new HandoverSubService(db);
        var contract = await AddContractAsync(db, "ACTIVE");
        var checkInId = contract.HandoverRecords.Single().Id;
        UpsertHandoverRecordDto Record(string type, DateTime date, decimal damage = 0, string? notes = null) =>
            new() { HandoverType = type, HandoverDate = date, ElectricMeterReading = 100, WaterMeterReading = 10, DamageCompensation = damage, Notes = notes };

        Assert.Equal(400, (await service.UpdateHandoverAsync(contract.Id, checkInId, Record("CHECK_IN", new DateTime(1990, 1, 1)))).StatusCode);
        Assert.Equal(400, (await service.UpdateHandoverAsync(contract.Id, checkInId, Record("CHECK_IN", LeasePolicy.Today.AddDays(1)))).StatusCode);
        Assert.Equal(400, (await service.CreateHandoverAsync(contract.Id, Record("CHECK_OUT", LeasePolicy.Today.AddDays(1)))).StatusCode);
        Assert.Equal(400, (await service.CreateHandoverAsync(contract.Id, Record("CHECK_OUT", LeasePolicy.Today, 500_000))).StatusCode);
        Assert.True((await service.CreateHandoverAsync(contract.Id, Record("CHECK_OUT", LeasePolicy.Today.AddDays(-1), 500_000, "Vỡ kính"))).Success);
        Assert.Equal(400, (await service.UpdateHandoverAsync(contract.Id, checkInId, Record("CHECK_IN", LeasePolicy.Today))).StatusCode);
    }

    [Fact]
    public async Task Renewal_RejectsUnrealisticRentAndDates()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var contract = await AddContractAsync(db, "ACTIVE");
        Assert.Equal(400, (await Service(db).RenewContractAsync(contract.Id, new() { ExtendMonths = 6, NewMonthlyRent = 1 })).StatusCode);
        Assert.Equal(400, (await Service(db).RenewContractAsync(contract.Id, new() { NewEndDate = contract.EndDate.AddMonths(61) })).StatusCode);
        contract.EndDate = LeasePolicy.Today.AddMonths(-2);
        await db.SaveChangesAsync();
        Assert.Equal(400, (await Service(db).RenewContractAsync(contract.Id, new() { ExtendMonths = 1 })).StatusCode);
        Assert.Empty(db.ContractRenewals);
        Assert.True((await Service(db).RenewContractAsync(contract.Id, new() { ExtendMonths = 3 })).Success);
    }

    [Fact]
    public async Task Termination_RejectsFutureDateLowMetersAndUnexplainedDamage()
    {
        using var db = TestDbContextFactory.CreateSqliteInMemoryDb();
        var contract = await AddContractAsync(db, "ACTIVE");
        TerminateContractDto End(DateTime date, int electric = 120, decimal damage = 0, string? note = null) =>
            new() { ActualEndDate = date, FinalElectricReading = electric, FinalWaterReading = 12, DamageCompensation = damage, TerminationNote = note };

        Assert.Equal(400, (await Service(db).TerminateContractAsync(contract.Id, End(LeasePolicy.Today.AddDays(1)))).StatusCode);
        Assert.Equal(400, (await Service(db).TerminateContractAsync(contract.Id, End(LeasePolicy.Today, electric: 99))).StatusCode);
        Assert.Equal(400, (await Service(db).TerminateContractAsync(contract.Id, End(LeasePolicy.Today, damage: 100_000))).StatusCode);
        Assert.Equal("ACTIVE", (await db.TenancyContracts.AsNoTracking().SingleAsync()).Status);
        Assert.True((await Service(db).TerminateContractAsync(contract.Id, End(LeasePolicy.Today, damage: 100_000, note: "Vỡ bồn rửa"))).Success);
    }
}
