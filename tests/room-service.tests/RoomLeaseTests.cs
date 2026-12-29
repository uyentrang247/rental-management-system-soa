using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.DTOs;
using RentalManagement.Services.Room.Models.Entities;
using RentalManagement.Services.Room.Services;
using Xunit;

namespace RentalManagement.Services.Room.Tests;

public class RoomLeaseTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), $"room-lease-{Guid.NewGuid():N}.db");
    private RoomDbContext Open() => new(new DbContextOptionsBuilder<RoomDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options);
    private readonly UserContext owner = new() { UserId = 1, Role = "LANDLORD", IsAuthenticated = true };

    private async Task Seed()
    {
        await using var db = Open(); await db.Database.EnsureCreatedAsync();
        db.Branches.Add(new Branch { Id = 1, Name = "Test", Address = "Test", LandlordId = 1 });
        db.Rooms.Add(new RoomEntity { Id = 1, BranchId = 1, RoomCode = "TEST", Status = "AVAILABLE" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ConcurrentClaimsHaveOneWinnerAndCannotReleaseAnotherContract()
    {
        await Seed();
        async Task<int> Claim(long contractId)
        {
            await using var db = Open();
            return (await new RoomService(db).UpdateRoomStatusAsync(1, new() { Status = "OCCUPIED", ActiveContractId = contractId }, owner)).StatusCode;
        }
        var results = await Task.WhenAll(Task.Run(() => Claim(101)), Task.Run(() => Claim(102)));
        Assert.Equal(new[] { 200, 409 }, results.Order());
        await using var check = Open(); var unit = await check.Rooms.SingleAsync();
        var winner = unit.ActiveContractId!.Value;
        var service = new RoomService(check);
        Assert.Equal(200, (await service.UpdateRoomStatusAsync(1, new() { Status = "OCCUPIED", ActiveContractId = winner }, owner)).StatusCode);
        Assert.Equal(409, (await service.UpdateRoomStatusAsync(1, new() { Status = "AVAILABLE", ReleaseActiveContract = true, ActiveContractId = winner + 1 }, owner)).StatusCode);
        Assert.Equal(409, (await service.UpdateRoomStatusAsync(1, new() { Status = "AVAILABLE" }, owner)).StatusCode);
        Assert.Equal(200, (await service.UpdateRoomStatusAsync(1, new() { Status = "AVAILABLE", ReleaseActiveContract = true, ActiveContractId = winner }, owner)).StatusCode);
        Assert.Equal(200, (await service.UpdateRoomStatusAsync(1, new() { Status = "AVAILABLE", ReleaseActiveContract = true, ActiveContractId = winner }, owner)).StatusCode);
        await check.Entry(unit).ReloadAsync(); Assert.Null(unit.ActiveContractId); Assert.Equal("AVAILABLE", unit.Status);
    }

    [Fact]
    public async Task ClaimRequiresContractAndReleaseCannotBypassOwnership()
    {
        await Seed(); await using var db = Open(); var service = new RoomService(db);
        Assert.Equal(400, (await service.UpdateRoomStatusAsync(1, new() { Status = "OCCUPIED" }, owner)).StatusCode);
        Assert.Equal(400, (await service.UpdateRoomStatusAsync(1, new() { Status = "AVAILABLE", ReleaseActiveContract = true }, owner)).StatusCode);
        Assert.Equal(403, (await service.UpdateRoomStatusAsync(1, new() { Status = "OCCUPIED", ActiveContractId = 101 }, new() { UserId = 2, Role = "LANDLORD", IsAuthenticated = true })).StatusCode);
    }
    public void Dispose() => File.Delete(file);
}
