using System;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Models.Entities;
using RentalManagement.Services.Room.Services;
using Xunit;

namespace RentalManagement.Services.Room.Tests;

public class RoomServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly RoomDbContext _db;
    private readonly BranchService _branchService;
    private readonly RoomService _roomService;

    private static readonly UserContext Landlord1 = new() { UserId = 1, Role = UserRoles.Landlord, IsAuthenticated = true };
    private static readonly UserContext Landlord2 = new() { UserId = 2, Role = UserRoles.Landlord, IsAuthenticated = true };
    private static readonly UserContext TenantUser = new() { UserId = 99, Role = UserRoles.Tenant, IsAuthenticated = true };

    public RoomServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<RoomDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new RoomDbContext(options);
        _db.Database.EnsureCreated();

        _branchService = new BranchService(_db);
        _roomService = new RoomService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private async Task<long> CreateSampleBranchAsync(UserContext owner, string name = "Chi nhánh QNU")
    {
        var res = await _branchService.CreateBranchAsync(new CreateBranchDto
        {
            Name = name,
            Address = "170 An Dương Vương",
            District = "Quy Nhơn",
            City = "Bình Định",
            Latitude = 13.7589,
            Longitude = 109.2186,
            Landmark = "Gần ĐH Quy Nhơn"
        }, owner);

        Assert.True(res.Success);
        Assert.NotNull(res.Data);
        return res.Data!.Id;
    }

    [Fact]
    public async Task CreateRoom_DuplicateRoomCodeInSameBranch_Returns409Conflict()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);

        var first = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId,
            RoomCode = "P101",
            Floor = 1,
            Area = 20,
            BasePrice = 2200000,
            DepositAmount = 2200000,
            MaxOccupants = 2
        }, Landlord1);

        Assert.True(first.Success);
        Assert.Equal(201, first.StatusCode);

        var duplicate = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId,
            RoomCode = "p101", // Không phân biệt hoa thường
            Floor = 1,
            Area = 22,
            BasePrice = 2500000,
            DepositAmount = 2500000,
            MaxOccupants = 2
        }, Landlord1);

        Assert.False(duplicate.Success);
        Assert.Equal(409, duplicate.StatusCode);
    }

    [Fact]
    public async Task CreateRoom_SameRoomCodeInDifferentBranches_Succeeds()
    {
        var branch1 = await CreateSampleBranchAsync(Landlord1, "Cơ sở 1");
        var branch2 = await CreateSampleBranchAsync(Landlord1, "Cơ sở 2");

        var r1 = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branch1, RoomCode = "P101", Floor = 1, Area = 20, BasePrice = 2000000, DepositAmount = 2000000, MaxOccupants = 2
        }, Landlord1);

        var r2 = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branch2, RoomCode = "P101", Floor = 1, Area = 20, BasePrice = 2100000, DepositAmount = 2100000, MaxOccupants = 2
        }, Landlord1);

        Assert.True(r1.Success);
        Assert.True(r2.Success);
    }

    [Fact]
    public async Task GetRooms_FilterByAvailableStatusAndPrice_ReturnsOnlyMatchingRooms()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);

        var r1 = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P101", Floor = 1, Area = 20, BasePrice = 2000000, DepositAmount = 2000000, MaxOccupants = 2
        }, Landlord1);

        var r2 = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P102", Floor = 1, Area = 25, BasePrice = 3000000, DepositAmount = 3000000, MaxOccupants = 3
        }, Landlord1);

        var r3 = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P201", Floor = 2, Area = 22, BasePrice = 2400000, DepositAmount = 2400000, MaxOccupants = 2
        }, Landlord1);

        await _roomService.UpdateRoomStatusAsync(r2.Data!.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Occupied,
            ActiveContractId = 500
        }, Landlord1);

        await _roomService.UpdateRoomStatusAsync(r3.Data!.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Maintenance
        }, Landlord1);

        var availableResult = await _roomService.GetRoomsAsync(new RoomFilterDto
        {
            BranchId = branchId,
            Status = RoomStatuses.Available
        }, Landlord1);

        Assert.True(availableResult.Success);
        Assert.Single(availableResult.Data!.Rooms);
        Assert.Equal("P101", availableResult.Data.Rooms[0].RoomCode);
        Assert.Equal(1, availableResult.Data.AvailableCount);
    }

    [Fact]
    public async Task UpdateRoomStatus_WithActiveContract_CannotForceBackToAvailable()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);
        var room = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P105", Floor = 1, Area = 20, BasePrice = 2500000, DepositAmount = 2500000, MaxOccupants = 2
        }, Landlord1);

        // Kích hoạt hợp đồng -> OCCUPIED
        var occupied = await _roomService.UpdateRoomStatusAsync(room.Data!.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Occupied,
            ActiveContractId = 9001
        }, Landlord1);
        Assert.True(occupied.Success);

        // BR-01: Tự ý đổi về AVAILABLE khi chưa thanh lý hợp đồng -> bị chặn 409
        var blocked = await _roomService.UpdateRoomStatusAsync(room.Data.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Available
        }, Landlord1);
        Assert.False(blocked.Success);
        Assert.Equal(409, blocked.StatusCode);

        // Thanh lý hợp đồng (ReleaseActiveContract = true, ActiveContractId = 9001) -> thành công
        var released = await _roomService.UpdateRoomStatusAsync(room.Data.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Available,
            ReleaseActiveContract = true, ActiveContractId = 9001
        }, Landlord1);
        Assert.True(released.Success);
        Assert.Equal(RoomStatuses.Available, released.Data!.Status);
        Assert.False(released.Data.HasActiveContract);
    }

    [Fact]
    public async Task DeleteRoom_WhenOccupiedOrActiveContract_Returns409Conflict()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);
        var room = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P106", Floor = 1, Area = 20, BasePrice = 2200000, DepositAmount = 2200000, MaxOccupants = 2
        }, Landlord1);

        await _roomService.UpdateRoomStatusAsync(room.Data!.Id, new UpdateRoomStatusDto
        {
            Status = RoomStatuses.Occupied,
            ActiveContractId = 777
        }, Landlord1);

        var deleteOccupied = await _roomService.DeleteRoomAsync(room.Data.Id, Landlord1);
        Assert.False(deleteOccupied.Success);
        Assert.Equal(409, deleteOccupied.StatusCode);
    }

    [Fact]
    public async Task Rbac_OtherLandlordAndTenant_CannotModifyAnotherLandlordsBranchOrRoom()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1, "Dãy trọ Chủ 1");

        // Chủ trọ 2 cố cập nhật chi nhánh của Chủ trọ 1 -> 403
        var updateByOther = await _branchService.UpdateBranchAsync(branchId, new UpdateBranchDto
        {
            Name = "Đổi tên trái phép",
            Address = "Địa chỉ mới"
        }, Landlord2);
        Assert.False(updateByOther.Success);
        Assert.Equal(403, updateByOther.StatusCode);

        // Chủ trọ 2 cố thêm phòng vào chi nhánh của Chủ trọ 1 -> 403
        var createRoomByOther = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P999", Floor = 1, Area = 20, BasePrice = 2000000, DepositAmount = 0, MaxOccupants = 2
        }, Landlord2);
        Assert.False(createRoomByOther.Success);
        Assert.Equal(403, createRoomByOther.StatusCode);

        // Khách thuê cố tạo chi nhánh -> 403
        var createBranchByTenant = await _branchService.CreateBranchAsync(new CreateBranchDto
        {
            Name = "Chi nhánh khách tạo",
            Address = "123 Đường ABC"
        }, TenantUser);
        Assert.False(createBranchByTenant.Success);
        Assert.Equal(403, createBranchByTenant.StatusCode);
    }

    [Fact]
    public async Task Waitlist_RegisterAndPreventDuplicatePhoneForSameRoom()
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);
        var room = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId, RoomCode = "P201", Floor = 2, Area = 25, BasePrice = 2800000, DepositAmount = 2800000, MaxOccupants = 3
        }, Landlord1);

        var first = await _roomService.RegisterWaitlistAsync(room.Data!.Id, new CreateWaitlistDto
        {
            FullName = "Lê Minh Anh",
            PhoneNumber = "0912345678",
            Note = "Muốn thuê đầu tháng tới"
        });
        Assert.True(first.Success);
        Assert.Equal(1, first.Data!.PriorityOrder);

        // Trùng SĐT đang chờ cùng phòng -> 409
        var dup = await _roomService.RegisterWaitlistAsync(room.Data.Id, new CreateWaitlistDto
        {
            FullName = "Lê Minh Anh",
            PhoneNumber = "0912345678"
        });
        Assert.False(dup.Success);
        Assert.Equal(409, dup.StatusCode);

        // Khách thứ 2 -> PriorityOrder = 2
        var second = await _roomService.RegisterWaitlistAsync(room.Data.Id, new CreateWaitlistDto
        {
            FullName = "Phạm Gia Huy",
            PhoneNumber = "0987654321"
        });
        Assert.True(second.Success);
        Assert.Equal(2, second.Data!.PriorityOrder);

        var list = await _roomService.GetWaitlistsAsync(Landlord1, branchId);
        Assert.True(list.Success);
        Assert.Equal(2, list.Data!.Count);
    }

    [Theory]
    [InlineData(0, 1000000, 20, 2)]
    [InlineData(2000000, -1, 20, 2)]
    [InlineData(2000000, 1000000, 0, 2)]
    [InlineData(2000000, 1000000, 20, 0)]
    public async Task CreateRoom_InvalidNumericConstraints_Returns400BadRequest(
        decimal basePrice, decimal deposit, decimal area, int maxOccupants)
    {
        var branchId = await CreateSampleBranchAsync(Landlord1);

        var res = await _roomService.CreateRoomAsync(new CreateRoomDto
        {
            BranchId = branchId,
            RoomCode = "P301",
            Floor = 3,
            BasePrice = basePrice,
            DepositAmount = deposit,
            Area = area,
            MaxOccupants = maxOccupants
        }, Landlord1);

        Assert.False(res.Success);
        Assert.Equal(400, res.StatusCode);
    }
}
