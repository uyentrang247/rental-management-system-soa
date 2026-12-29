using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RentalManagement.Services.Billing.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;
using RentalManagement.Services.Billing.Services;
using Xunit;

namespace RentalManagement.Services.Billing.Tests;

public class InvoiceBillingAndReminderTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly BillingDbContext _db;
    private readonly IConfiguration _config;
    private readonly IVietQrService _vietQrService;

    public InvoiceBillingAndReminderTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _db = new BillingDbContext(new DbContextOptionsBuilder<BillingDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["VietQr:BankId"] = "MB",
            ["VietQr:BankBin"] = "970422",
            ["VietQr:AccountNo"] = "0900000002",
            ["VietQr:AccountName"] = "CHU NHA TRO"
        }).Build();
        _vietQrService = new VietQrService(_config);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class StubExternalClient : IExternalServiceClient
    {
        public long LandlordId { get; set; } = 2;
        public long ContractId { get; set; } = 101;
        public long? TenantUserId { get; set; } = 3;
        public string? TenantEmail { get; set; } = "khach@rentalsystem.local";
        public List<UnbilledMaintenanceChargeDto> Charges { get; set; } = new();
        public bool MarkBilledSucceeds { get; set; } = true;
        public List<(long TicketId, long InvoiceId)> MarkedCalls { get; } = new();

        public Task<RoomContractSnapshot> GetRoomContractSnapshotAsync(GenerateInvoiceRequest request, string fallbackRoomCode) =>
            Task.FromResult(new RoomContractSnapshot
            {
                ContractServiceReachable = true,
                HasActiveContract = true,
                LandlordId = LandlordId,
                ContractId = ContractId,
                RoomId = request.RoomId,
                RoomCode = request.RoomCode ?? fallbackRoomCode,
                TenantName = request.TenantName ?? "Nguyễn Văn Thuê",
                TenantUserId = TenantUserId,
                TenantEmail = TenantEmail,
                MonthlyRent = request.MonthlyRent ?? 2500000m,
                ElectricityUnitPrice = request.ElectricityUnitPrice ?? 3500m,
                WaterUnitPrice = request.WaterUnitPrice ?? 15000m
            });

        public Task<(bool Reachable, List<UnbilledMaintenanceChargeDto> Items)> GetUnbilledMaintenanceChargesAsync(long contractId) =>
            Task.FromResult((true, Charges.Where(c => c.ContractId == contractId && c.TenantCharge > 0).ToList()));

        public Task<bool> MarkMaintenanceTicketBilledAsync(long ticketId, long invoiceId)
        {
            if (!MarkBilledSucceeds) return Task.FromResult(false);
            MarkedCalls.Add((ticketId, invoiceId));
            Charges.RemoveAll(c => c.TicketId == ticketId);
            return Task.FromResult(true);
        }

        public Task<string?> GetTenantEmailByContractAsync(long contractId) => Task.FromResult(TenantEmail);
    }

    [Fact]
    public async Task RecordMeter_OldLessThanPreviousMonthNew_Returns400_BR04()
    {
        var meter = new MeterService(_db);
        var m1 = await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P101",
            BillingMonth = 10,
            BillingYear = 2026,
            ElectricityOld = 100,
            ElectricityNew = 150,
            WaterOld = 10,
            WaterNew = 18
        }, 2);
        Assert.True(m1.Success);

        var badElec = await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 140,
            ElectricityNew = 180,
            WaterOld = 18,
            WaterNew = 22
        }, 2);
        Assert.False(badElec.Success);
        Assert.Equal(400, badElec.StatusCode);

        var badWater = await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 150,
            ElectricityNew = 180,
            WaterOld = 15,
            WaterNew = 22
        }, 2);
        Assert.False(badWater.Success);
        Assert.Equal(400, badWater.StatusCode);
    }

    [Fact]
    public async Task GenerateInvoice_PullsCommerceChargesMarksBilledAndDoesNotDoubleChargeNextMonth()
    {
        var meter = new MeterService(_db);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = 1, RoomCode = "P101", BillingMonth = 11, BillingYear = 2026, ElectricityOld = 0, ElectricityNew = 10, WaterOld = 0, WaterNew = 2 }, 2);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = 1, RoomCode = "P101", BillingMonth = 12, BillingYear = 2026, ElectricityOld = 10, ElectricityNew = 20, WaterOld = 2, WaterNew = 4 }, 2);

        var ext = new StubExternalClient
        {
            Charges =
            [
                new UnbilledMaintenanceChargeDto { TicketId = 11, ContractId = 101, RoomId = 1, TenantCharge = 120000m },
                new UnbilledMaintenanceChargeDto { TicketId = 12, ContractId = 101, RoomId = 1, TenantCharge = 80000m }
            ]
        };
        var service = new InvoiceService(_db, _vietQrService, ext);

        // 2,500,000 + 35,000 + 30,000 + 100,000 + 200,000 = 2,865,000
        var nov = await service.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 1, BillingMonth = 11, BillingYear = 2026, ServiceCharge = 100000m }, 2, UserRoles.Landlord);
        Assert.True(nov.Success);
        Assert.Equal(200000m, nov.Data!.MaintenanceCharge);
        Assert.Equal(2865000m, nov.Data.TotalAmount);
        Assert.Equal(2, ext.MarkedCalls.Count);

        // Kỳ sau không cộng trùng phiếu đã mark-billed
        var dec = await service.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 1, BillingMonth = 12, BillingYear = 2026, ServiceCharge = 100000m }, 2, UserRoles.Landlord);
        Assert.True(dec.Success);
        Assert.Equal(0m, dec.Data!.MaintenanceCharge);
        Assert.Equal(2665000m, dec.Data.TotalAmount);
    }

    [Fact]
    public async Task GenerateInvoice_WhenMarkBilledFails_RollsBackInvoice()
    {
        var meter = new MeterService(_db);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = 5, RoomCode = "P105", BillingMonth = 12, BillingYear = 2026, ElectricityOld = 0, ElectricityNew = 10, WaterOld = 0, WaterNew = 1 }, 2);

        var ext = new StubExternalClient
        {
            MarkBilledSucceeds = false,
            Charges = [new UnbilledMaintenanceChargeDto { TicketId = 99, ContractId = 101, RoomId = 5, TenantCharge = 50000m }]
        };
        var res = await new InvoiceService(_db, _vietQrService, ext).GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 5, BillingMonth = 12, BillingYear = 2026 }, 2, UserRoles.Landlord);

        Assert.False(res.Success);
        Assert.Equal(503, res.StatusCode);
        Assert.Empty(_db.Invoices);
    }

    [Fact]
    public async Task DeleteFirstInvoiceThenGenerateNew_ProducesUniqueNextCode()
    {
        var meter = new MeterService(_db);
        var svc = new InvoiceService(_db, _vietQrService, new StubExternalClient());
        foreach (var r in new[] { 1L, 2L, 3L })
            await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = r, RoomCode = $"P10{r}", BillingMonth = 12, BillingYear = 2026, ElectricityNew = 10, WaterNew = 1 }, 2);

        var inv1 = await svc.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 1, BillingMonth = 12, BillingYear = 2026 }, 2, UserRoles.Landlord);
        var inv2 = await svc.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 2, BillingMonth = 12, BillingYear = 2026 }, 2, UserRoles.Landlord);
        Assert.Equal("INV-202612-001", inv1.Data!.InvoiceCode);
        Assert.Equal("INV-202612-002", inv2.Data!.InvoiceCode);

        var del = await svc.DeleteInvoiceAsync(inv1.Data.Id, 2, UserRoles.Landlord);
        Assert.True(del.Success);

        var inv3 = await svc.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 3, BillingMonth = 12, BillingYear = 2026 }, 2, UserRoles.Landlord);
        Assert.True(inv3.Success);
        Assert.Equal("INV-202612-003", inv3.Data!.InvoiceCode);
    }

    [Fact]
    public async Task MultiLandlord_IsolationForUpdateDeleteFilterAndVietQrAndReminders()
    {
        _db.LandlordBankAccounts.AddRange(
            new LandlordBankAccount { LandlordId = 2, BankId = "MB", BankBin = "970422", AccountNo = "111111111", AccountName = "CHU TRO A" },
            new LandlordBankAccount { LandlordId = 4, BankId = "VCB", BankBin = "970436", AccountNo = "222222222", AccountName = "CHU TRO B" });
        await _db.SaveChangesAsync();

        var meter = new MeterService(_db);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = 10, RoomCode = "A10", BillingMonth = 12, BillingYear = 2026, ElectricityNew = 10, WaterNew = 1 }, 2);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest { RoomId = 20, RoomCode = "B20", BillingMonth = 12, BillingYear = 2026, ElectricityNew = 10, WaterNew = 1 }, 4);

        var extA = new StubExternalClient { LandlordId = 2, TenantUserId = 3, TenantEmail = "demo@gmail.com" };
        var extB = new StubExternalClient { LandlordId = 4, TenantUserId = 6 };
        var invSvcA = new InvoiceService(_db, _vietQrService, extA);
        var invSvcB = new InvoiceService(_db, _vietQrService, extB);

        var invA = (await invSvcA.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 10, BillingMonth = 12, BillingYear = 2026 }, 2, UserRoles.Landlord)).Data!;
        var invB = (await invSvcB.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest { RoomId = 20, BillingMonth = 12, BillingYear = 2026 }, 4, UserRoles.Landlord)).Data!;

        // Mỗi chủ trọ ra đúng STK VietQR riêng
        Assert.Equal("111111111", invA.BankAccountNo);
        Assert.Contains("MB-111111111", invA.VietQrImageUrl);
        Assert.Equal("222222222", invB.BankAccountNo);
        Assert.Contains("VCB-222222222", invB.VietQrImageUrl);

        // Chủ trọ B không được sửa/xóa hóa đơn Chủ trọ A (403)
        Assert.Equal(403, (await invSvcA.UpdateInvoiceAsync(invA.Id, new UpdateInvoiceRequest { ServiceCharge = 50000 }, 4, UserRoles.Landlord)).StatusCode);
        Assert.Equal(403, (await invSvcA.DeleteInvoiceAsync(invA.Id, 4, UserRoles.Landlord)).StatusCode);

        // Lọc theo roomId & cô lập Tenant
        var byRoom = await invSvcA.GetInvoicesAsync(2, UserRoles.Landlord, roomId: 10);
        Assert.Single(byRoom.Data!);
        var tenant3 = await invSvcA.GetInvoicesAsync(3, UserRoles.Tenant);
        Assert.Single(tenant3.Data!);
        Assert.Equal(invA.Id, tenant3.Data![0].Id);

        // Nhắc nợ: Chủ trọ B bị chặn 403 trên hóa đơn A; Chủ trọ A gửi thành công & chỉ thấy log của mình
        var remSvc = new BillingReminderService(_db, invSvcA, extA, _config, NullLogger<BillingReminderService>.Instance);
        Assert.Equal(403, (await remSvc.SendReminderAsync(invA.Id, null, 4, UserRoles.Landlord)).StatusCode);
        Assert.Equal(400, (await remSvc.SendReminderAsync(invA.Id, new SendInvoiceReminderRequest { RecipientEmail = "other@example.com" }, 2, UserRoles.Landlord)).StatusCode);
        var sent = await remSvc.SendReminderAsync(invA.Id, new SendInvoiceReminderRequest(), 2, UserRoles.Landlord);
        Assert.True(sent.Success);
        Assert.Equal("OUTBOX_LOG", sent.Data!.DeliveryMode);
        Assert.Equal("DRAFT", sent.Data.Status);
        Assert.Contains("img.vietqr.io", (await _db.InvoiceReminderLogs.SingleAsync()).Content);
        Assert.Single((await remSvc.GetReminderLogsAsync(2, UserRoles.Landlord)).Data!);
        Assert.Empty((await remSvc.GetReminderLogsAsync(4, UserRoles.Landlord)).Data!);
        Assert.Single((await remSvc.GetReminderLogsAsync(1, UserRoles.Admin)).Data!);
        var alternate = await remSvc.SendReminderAsync(invA.Id,
            new SendInvoiceReminderRequest { RecipientMode = "OTHER", RecipientEmail = "other@example.com" },
            2, UserRoles.Landlord);
        Assert.True(alternate.Success);
        Assert.Equal("other@example.com", alternate.Data!.RecipientEmail);
    }
}
