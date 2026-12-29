using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Controllers;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Models.Entities;
using RentalManagement.Services.Room.Services;
using Xunit;

namespace RentalManagement.Services.Room.Tests;

public class MapAndReservationTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"room-map-res-{Guid.NewGuid():N}.db");

    private RoomDbContext OpenDb() =>
        new(new DbContextOptionsBuilder<RoomDbContext>()
            .UseSqlite($"Data Source={_dbFile};Pooling=False")
            .Options);

    private static readonly UserContext Landlord1 = new() { UserId = 2, Role = UserRoles.Landlord, IsAuthenticated = true };
    private static readonly UserContext Landlord2 = new() { UserId = 4, Role = UserRoles.Landlord, IsAuthenticated = true };
    private static readonly UserContext Tenant1 = new() { UserId = 99, Role = UserRoles.Tenant, IsAuthenticated = true };

    public void Dispose()
    {
        if (File.Exists(_dbFile))
        {
            File.Delete(_dbFile);
        }
    }

    private async Task SeedSampleMapDataAsync()
    {
        await using var db = OpenDb();
        await db.Database.EnsureCreatedAsync();

        var b1 = new Branch
        {
            Id = 1,
            Name = "Ánh Dương ADV",
            Address = "170 An Dương Vương",
            District = "Quy Nhơn",
            Latitude = 13.7589,
            Longitude = 109.2186,
            Landmark = "Cách ĐH Quy Nhơn 200m",
            LandlordId = 2,
            IsActive = true
        };
        var b2 = new Branch
        {
            Id = 2,
            Name = "Ánh Dương Ngô Mây",
            Address = "45 Ngô Mây",
            District = "Quy Nhơn",
            Latitude = 13.7634,
            Longitude = 109.2162,
            LandlordId = 2,
            IsActive = true
        };
        var b3 = new Branch
        {
            Id = 3,
            Name = "Hoa Sen Xuân Diệu",
            Address = "120 Xuân Diệu",
            District = "Quy Nhơn",
            Latitude = 13.7705,
            Longitude = 109.2351,
            LandlordId = 7,
            IsActive = true
        };
        var bInactive = new Branch
        {
            Id = 4,
            Name = "Ngừng hoạt động",
            Address = "99 Test",
            District = "Quy Nhơn",
            Latitude = 13.7588,
            Longitude = 109.2185,
            LandlordId = 2,
            IsActive = false
        };

        db.Branches.AddRange(b1, b2, b3, bInactive);
        db.Rooms.AddRange(
            new RoomEntity { Id = 1, BranchId = 1, RoomCode = "P101", BasePrice = 2200000, Area = 20, Status = RoomStatuses.Available },
            new RoomEntity { Id = 2, BranchId = 1, RoomCode = "P102", BasePrice = 2800000, Area = 25, Status = RoomStatuses.Available },
            new RoomEntity { Id = 3, BranchId = 1, RoomCode = "P103", BasePrice = 2600000, Area = 24, Status = RoomStatuses.Occupied, ActiveContractId = 1001 },
            new RoomEntity { Id = 4, BranchId = 1, RoomCode = "P104", BasePrice = 2500000, Area = 22, Status = RoomStatuses.Available, ReservedUntil = DateTime.UtcNow.AddHours(12), ReservedByName = "Ẩn danh" },
            new RoomEntity { Id = 5, BranchId = 2, RoomCode = "B101", BasePrice = 2500000, Area = 22, Status = RoomStatuses.Available },
            new RoomEntity { Id = 6, BranchId = 3, RoomCode = "HS301", BasePrice = 4000000, Area = 30, Status = RoomStatuses.Available },
            new RoomEntity { Id = 7, BranchId = 4, RoomCode = "X101", BasePrice = 1500000, Area = 15, Status = RoomStatuses.Available }
        );
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetMapBranches_ReturnsOnlyActiveBranchesAndUnreservedAvailableRooms()
    {
        await SeedSampleMapDataAsync();
        await using var db = OpenDb();
        var service = new BranchService(db);

        var res = await service.GetMapBranchesAsync();

        Assert.True(res.Success);
        Assert.NotNull(res.Data);
        Assert.Equal(3, res.Data!.Count);

        var adv = res.Data.First(b => b.Id == 1);
        Assert.Equal(2, adv.AvailableRoomsCount);
        Assert.Equal(2200000m, adv.MinPrice);
        Assert.Equal(2800000m, adv.MaxPrice);
        Assert.Equal(new[] { "P101", "P102" }, adv.AvailableRooms.Where(r => !r.IsReserved).Select(r => r.RoomCode).Order().ToArray());
        Assert.Contains(adv.AvailableRooms, r => r.RoomCode == "P104" && r.IsReserved);
    }

    [Fact]
    public async Task GetNearbyBranches_QnuRadius1And3Km_SortedNearestToFarthest()
    {
        await SeedSampleMapDataAsync();
        await using var db = OpenDb();
        var service = new BranchService(db);

        const double qnuLat = 13.7587;
        const double qnuLng = 109.2185;

        var within1Km = await service.GetNearbyBranchesAsync(qnuLat, qnuLng, 1.0);
        Assert.True(within1Km.Success);
        Assert.Equal(new[] { 1L, 2L }, within1Km.Data!.Select(b => b.Id).ToArray());
        Assert.True(within1Km.Data![0].DistanceKm <= within1Km.Data![1].DistanceKm);

        var within3Km = await service.GetNearbyBranchesAsync(qnuLat, qnuLng, 3.0);
        Assert.True(within3Km.Success);
        Assert.Equal(new[] { 1L, 2L, 3L }, within3Km.Data!.Select(b => b.Id).ToArray());
        Assert.True(within3Km.Data![1].DistanceKm <= within3Km.Data![2].DistanceKm);
    }

    [Fact]
    public async Task GetNearbyBranches_InvalidInput_Returns400()
    {
        await SeedSampleMapDataAsync();
        await using var db = OpenDb();
        var service = new BranchService(db);

        var badLat = await service.GetNearbyBranchesAsync(95, 109, 3);
        Assert.False(badLat.Success);
        Assert.Equal(400, badLat.StatusCode);

        var badRadius = await service.GetNearbyBranchesAsync(13.75, 109.21, 0);
        Assert.False(badRadius.Success);
        Assert.Equal(400, badRadius.StatusCode);
    }

    [Fact]
    public async Task AnonymousGuestCanReserveOneRoomPerPhone()
    {
        await SeedSampleMapDataAsync();await using var db=OpenDb();var service=new RoomService(db);
        var first=await service.ReserveRoomAsync(1,new ReserveRoomDto{FullName="Khách Vãng Lai",PhoneNumber="0911111111"},new UserContext());
        Assert.Equal(200,first.StatusCode);Assert.NotNull((await db.Rooms.FindAsync(1L))!.ReservedUntil);
        var second=await service.ReserveRoomAsync(2,new ReserveRoomDto{FullName="Khách Vãng Lai",PhoneNumber="+84911111111"},new UserContext());
        Assert.Equal(409,second.StatusCode);
    }
    [Fact]
    public async Task LandlordCannotReserveAnotherOwnersRoom()
    {
        await SeedSampleMapDataAsync();await using var db=OpenDb();
        var result=await new RoomService(db).ReserveRoomAsync(1,new ReserveRoomDto{FullName="Test",PhoneNumber="0911111111"},Landlord2);
        Assert.Equal(403,result.StatusCode);
    }
    [Fact]
    public async Task OneAuthenticatedTenantCannotHoldTwoRooms()
    {
        await SeedSampleMapDataAsync();await using var db=OpenDb();var service=new RoomService(db);
        var user=new UserContext{UserId=31,Role=UserRoles.Tenant,IsAuthenticated=true};
        var request=new ReserveRoomDto{FullName="Test",PhoneNumber="0911111111"};
        Assert.True((await service.ReserveRoomAsync(1,request,user)).Success);
        Assert.Equal(409,(await service.ReserveRoomAsync(2,request,user)).StatusCode);
    }

    [Fact]
    public async Task ConcurrentReservationsByOneUserCannotLockTwoRooms()
    {
        await SeedSampleMapDataAsync();
        async Task<int> Reserve(long roomId)
        {
            await using var db=OpenDb();return (await new RoomService(db).ReserveRoomAsync(roomId,
                new ReserveRoomDto{FullName="Test",PhoneNumber="0911111111"},
                new UserContext{UserId=31,Role=UserRoles.Tenant,IsAuthenticated=true})).StatusCode;
        }
        var statuses=await Task.WhenAll(Task.Run(()=>Reserve(1)),Task.Run(()=>Reserve(2)));
        Assert.Equal(new[]{200,409},statuses.Order().ToArray());
        await using var check=OpenDb();Assert.Equal(1,await check.Rooms.CountAsync(r=>r.ReservedByUserId==31));
    }
    [Fact]
    public async Task ExpiryAndManualReleaseFreeAccountForAnotherReservation()
    {
        await SeedSampleMapDataAsync();await using var db=OpenDb();var service=new RoomService(db);
        var user=new UserContext{UserId=31,Role=UserRoles.Tenant,IsAuthenticated=true};
        var request=new ReserveRoomDto{FullName="Test",PhoneNumber="0911111111"};
        Assert.True((await service.ReserveRoomAsync(1,request,user)).Success);
        await db.Rooms.Where(r=>r.Id==1).ExecuteUpdateAsync(s=>s.SetProperty(r=>r.ReservedUntil,DateTime.UtcNow.AddMinutes(-1)));
        Assert.True((await service.ReserveRoomAsync(2,request,user)).Success);
        Assert.True((await service.ReleaseReservationAsync(2,Landlord1)).Success);
        Assert.True((await service.ReserveRoomAsync(1,request,user)).Success);
    }

    [Fact]
    public async Task ReserveRoom_ConcurrentRequests_OnlyOneSucceedsAndOtherGets409()
    {
        await SeedSampleMapDataAsync();

        async Task<int> TryReserve(string name, string phone)
        {
            await using var db = OpenDb();
            var service = new RoomService(db);
            var res = await service.ReserveRoomAsync(1, new ReserveRoomDto
            {
                FullName = name,
                PhoneNumber = phone
            }, new UserContext {UserId=phone=="0911111111"?31:32,Role=UserRoles.Tenant,IsAuthenticated=true});
            return res.StatusCode;
        }

        var results = await Task.WhenAll(
            Task.Run(() => TryReserve("Sinh viên A", "0911111111")),
            Task.Run(() => TryReserve("Sinh viên B", "0922222222")));

        Assert.Equal(new[] { 200, 409 }, results.Order().ToArray());
    }

    [Fact]
    public async Task ExpiredReservation_AutoReleasesToAvailableAndPrioritizesFirstWaitlistFifo()
    {
        await SeedSampleMapDataAsync();
        await using var db = OpenDb();
        var roomService = new RoomService(db);

        // Đăng ký 2 khách vào Waitlist cho phòng P104 (đang giữ chỗ)
        var w1 = await roomService.RegisterWaitlistAsync(4, new CreateWaitlistDto
        {
            FullName = "Khách Chờ #1",
            PhoneNumber = "0933333331"
        });
        var w2 = await roomService.RegisterWaitlistAsync(4, new CreateWaitlistDto
        {
            FullName = "Khách Chờ #2",
            PhoneNumber = "0933333332"
        });
        Assert.Equal(201, w1.StatusCode);
        Assert.Equal(201, w2.StatusCode);

        // Giả lập giữ chỗ 24h đã hết hạn
        await db.Rooms
            .Where(r => r.Id == 4)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReservedUntil, DateTime.UtcNow.AddMinutes(-5)));

        var released = await roomService.ReleaseExpiredReservationsAsync();
        Assert.Equal(1, released);

        var room = await db.Rooms.AsNoTracking().FirstAsync(r => r.Id == 4);
        Assert.Equal(RoomStatuses.Available, room.Status);
        Assert.Null(room.ReservedUntil);

        var firstWl = await db.RoomWaitlists.AsNoTracking().FirstAsync(w => w.Id == w1.Data!.Id);
        var secondWl = await db.RoomWaitlists.AsNoTracking().FirstAsync(w => w.Id == w2.Data!.Id);
        Assert.Equal(WaitlistStatuses.Contacted, firstWl.Status);
        Assert.Contains("Ưu tiên #1", firstWl.Note);
        Assert.Equal(WaitlistStatuses.Waiting, secondWl.Status);
    }

    [Fact]
    public async Task ReleaseReservation_RbacChecks_Enforced()
    {
        await SeedSampleMapDataAsync();
        await using var db = OpenDb();
        var service = new RoomService(db);

        var tenantTry = await service.ReleaseReservationAsync(4, Tenant1);
        Assert.Equal(403, tenantTry.StatusCode);

        var otherLandlordTry = await service.ReleaseReservationAsync(4, Landlord2);
        Assert.Equal(403, otherLandlordTry.StatusCode);

        var ownerTry = await service.ReleaseReservationAsync(4, Landlord1);
        Assert.Equal(200, ownerTry.StatusCode);
        Assert.False(ownerTry.Data!.IsReserved);
    }

    [Fact]
    public void PublicMapWaitlistAndGuestReservationRemainPublic()
    {
        Assert.NotNull(typeof(BranchesController).GetMethod(nameof(BranchesController.GetMapBranches))!.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(BranchesController).GetMethod(nameof(BranchesController.GetNearbyBranches))!.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(RoomsController).GetMethod(nameof(RoomsController.ReserveRoom))!.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(RoomsController).GetMethod(nameof(RoomsController.RegisterWaitlist))!.GetCustomAttribute<AllowAnonymousAttribute>());

        var getWaitlistsAuth = typeof(RoomsController).GetMethod(nameof(RoomsController.GetWaitlists))!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(getWaitlistsAuth);
        Assert.Equal("ADMIN,LANDLORD", getWaitlistsAuth!.Roles);
    }

    [Fact]
    public async Task RoomDbSeeder_SeedsIdempotentMapTestData_AndNearbyQueriesMatchLocations()
    {
        await using var db = OpenDb();
        await db.Database.EnsureCreatedAsync();

        RoomDbSeeder.Seed(db);
        var countAfterFirstSeed = await db.Branches.CountAsync();
        RoomDbSeeder.Seed(db);
        var countAfterSecondSeed = await db.Branches.CountAsync();

        Assert.Equal(7, countAfterFirstSeed);
        Assert.Equal(countAfterFirstSeed, countAfterSecondSeed);

        var service = new BranchService(db);

        // Quanh ĐH FPT Quy Nhơn (13.8041, 109.2192) bán kính 1 km
        var nearFpt = await service.GetNearbyBranchesAsync(13.8041, 109.2192, 1.0);
        Assert.True(nearFpt.Success);
        Assert.Contains(nearFpt.Data!, b => b.Name.Contains("ĐH FPT") && b.AvailableRoomsCount >= 2);

        // Quanh BV Đa khoa Bình Định (13.7735, 109.2312) bán kính 1 km
        var nearHospital = await service.GetNearbyBranchesAsync(13.7735, 109.2312, 1.0);
        Assert.True(nearHospital.Success);
        Assert.Contains(nearHospital.Data!, b => b.Name.Contains("Nguyễn Huệ") && b.AvailableRoomsCount >= 2);

        // Quanh Siêu thị GO! Quy Nhơn (13.7536, 109.2088) bán kính 1 km
        var nearGo = await service.GetNearbyBranchesAsync(13.7536, 109.2088, 1.0);
        Assert.True(nearGo.Success);
        Assert.Contains(nearGo.Data!, b => b.Name.Contains("Vũng Chua") && b.AvailableRoomsCount >= 2);
    }
}
