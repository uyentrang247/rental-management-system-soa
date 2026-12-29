using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Services;
using Xunit;

namespace RentalManagement.Services.Billing.Tests;

public class BillingServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly BillingDbContext _db;
    private readonly IVietQrService _vietQrService;

    public BillingServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new BillingDbContext(options);
        _db.Database.EnsureCreated();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["VietQr:BankId"] = "MB",
                ["VietQr:BankBin"] = "970422",
                ["VietQr:AccountNo"] = "0900000002",
                ["VietQr:AccountName"] = "CHU NHA TRO"
            })
            .Build();

        _vietQrService = new VietQrService(config);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Close();
        _connection.Dispose();
    }

    private sealed class FakeExternalServiceClient : IExternalServiceClient
    {
        public bool ContractServiceReachable { get; set; } = true;
        public bool HasActiveContract { get; set; } = true;
        public decimal ContractMonthlyRent { get; set; } = 2500000m;
        public string TenantName { get; set; } = "Nguyễn Văn An";
        public long? TenantUserId { get; set; } = 3;

        public Task<RoomContractSnapshot> GetRoomContractSnapshotAsync(GenerateInvoiceRequest request, string fallbackRoomCode)
        {
            return Task.FromResult(new RoomContractSnapshot
            {
                ContractServiceReachable = ContractServiceReachable,
                HasActiveContract = HasActiveContract,
                ContractId = 101,
                RoomId = request.RoomId,
                RoomCode = request.RoomCode ?? fallbackRoomCode,
                TenantName = request.TenantName ?? TenantName,
                TenantUserId = request.TenantUserId ?? TenantUserId,
                MonthlyRent = request.MonthlyRent ?? ContractMonthlyRent,
                ElectricityUnitPrice = request.ElectricityUnitPrice ?? 3500m,
                WaterUnitPrice = request.WaterUnitPrice ?? 15000m
            });
        }
    }

    [Fact]
    public async Task GenerateInvoice_WhenContractUnavailable_RejectsAndDoesNotPersist()
    {
        var meter = new MeterService(_db);
        await meter.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 99, RoomCode = "TEST-99", BillingMonth = 12, BillingYear = 2026,
            ElectricityNew = 10, WaterNew = 2
        }, 2);
        var service = new InvoiceService(_db, _vietQrService,
            new FakeExternalServiceClient { ContractServiceReachable = false, HasActiveContract = false });
        var result = await service.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest
        {
            RoomId = 99, BillingMonth = 12, BillingYear = 2026, MonthlyRent = 2000000,
            TenantName = "Unverified", TenantUserId = 99
        });
        Assert.False(result.Success);
        Assert.Equal(503, result.StatusCode);
        Assert.Empty(_db.Invoices);
    }

    [Fact]
    public async Task RecordMeterReading_WhenNewReadingLessThanOld_ShouldFail_AC03()
    {
        var meterService = new MeterService(_db);

        var result = await meterService.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P.101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 150,
            ElectricityNew = 120,
            WaterOld = 10,
            WaterNew = 15
        }, recordedByUserId: 2);

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task RecordMeterReading_WhenDuplicatePeriod_ShouldFail_BR03()
    {
        var meterService = new MeterService(_db);
        var request = new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P.101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 100,
            ElectricityNew = 150,
            WaterOld = 10,
            WaterNew = 15
        };

        var first = await meterService.RecordMeterReadingAsync(request, 2);
        var duplicate = await meterService.RecordMeterReadingAsync(request, 2);

        Assert.True(first.Success);
        Assert.False(duplicate.Success);
        Assert.Equal(409, duplicate.StatusCode);
    }

    [Fact]
    public async Task GenerateMonthlyInvoice_ShouldCalculateExactAmount_WithoutRoundingError()
    {
        var meterService = new MeterService(_db);
        var externalClient = new FakeExternalServiceClient
        {
            ContractMonthlyRent = 2500000m,
            TenantName = "Nguyễn Văn An"
        };
        var invoiceService = new InvoiceService(_db, _vietQrService, externalClient);

        await meterService.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P.101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 100,
            ElectricityNew = 185,
            WaterOld = 20,
            WaterNew = 32
        }, 2);

        // 2,500,000 + (85 * 3,500) + (12 * 15,000) + 100,000 = 3,077,500 đ
        var invResult = await invoiceService.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest
        {
            RoomId = 1,
            RoomCode = "P.101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityUnitPrice = 3500m,
            WaterUnitPrice = 15000m,
            ServiceCharge = 100000m
        });

        Assert.True(invResult.Success);
        Assert.NotNull(invResult.Data);
        Assert.Equal("INV-202611-001", invResult.Data!.InvoiceCode);
        Assert.Equal(3077500m, invResult.Data.TotalAmount);
        Assert.Equal("ISSUED", invResult.Data.Status);
    }

    [Fact]
    public async Task GenerateMonthlyInvoice_WhenRoomHasNoActiveContract_ShouldFail_UC02()
    {
        var meterService = new MeterService(_db);
        var externalClient = new FakeExternalServiceClient
        {
            ContractServiceReachable = true,
            HasActiveContract = false
        };
        var invoiceService = new InvoiceService(_db, _vietQrService, externalClient);

        await meterService.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 4,
            RoomCode = "P.202",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 50,
            ElectricityNew = 80,
            WaterOld = 5,
            WaterNew = 8
        }, 2);

        var result = await invoiceService.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest
        {
            RoomId = 4,
            RoomCode = "P.202",
            BillingMonth = 11,
            BillingYear = 2026
        });

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task ProcessPayment_PartialThenFull_ShouldUpdateStatusAndRemainingBalance_AC04_BR05()
    {
        var meterService = new MeterService(_db);
        var invoiceService = new InvoiceService(_db, _vietQrService, new FakeExternalServiceClient { ContractMonthlyRent = 2500000m });
        var paymentService = new PaymentService(_db);

        await meterService.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 1,
            RoomCode = "P.101",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 0,
            ElectricityNew = 100,
            WaterOld = 0,
            WaterNew = 10
        }, 2);

        var inv = await invoiceService.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest
        {
            RoomId = 1,
            BillingMonth = 11,
            BillingYear = 2026,
            ServiceCharge = 0m
        });
        var invoiceId = inv.Data!.Id;

        var pay1 = await paymentService.ProcessPaymentAsync(new CreatePaymentRequest
        {
            InvoiceId = invoiceId,
            Amount = 1200000m,
            PaymentMethod = "VIETQR",
            BankTransactionReference = "TEST-PART-1",
            BankTransferredAt = DateTime.UtcNow
        }, "idem-part-1", 2);

        Assert.True(pay1.Success);
        Assert.Equal("PARTIALLY_PAID", pay1.Data!.InvoiceStatus);
        Assert.Equal(1800000m, pay1.Data.RemainingBalance);

        var pay2 = await paymentService.ProcessPaymentAsync(new CreatePaymentRequest
        {
            InvoiceId = invoiceId,
            Amount = 1800000m,
            PaymentMethod = "CASH"
        }, "idem-part-2", 2);

        Assert.True(pay2.Success);
        Assert.Equal("PAID", pay2.Data!.InvoiceStatus);
        Assert.Equal(0m, pay2.Data.RemainingBalance);
    }

    [Fact]
    public async Task ProcessPayment_WithDuplicateIdempotencyKey_ShouldRecordOnlyOnce_AC05()
    {
        var meterService = new MeterService(_db);
        var invoiceService = new InvoiceService(_db, _vietQrService, new FakeExternalServiceClient { ContractMonthlyRent = 2500000m });
        var paymentService = new PaymentService(_db);

        await meterService.RecordMeterReadingAsync(new CreateMeterReadingRequest
        {
            RoomId = 2,
            RoomCode = "P.102",
            BillingMonth = 11,
            BillingYear = 2026,
            ElectricityOld = 0,
            ElectricityNew = 100,
            WaterOld = 0,
            WaterNew = 10
        }, 2);

        var inv = await invoiceService.GenerateMonthlyInvoiceAsync(new GenerateInvoiceRequest
        {
            RoomId = 2,
            BillingMonth = 11,
            BillingYear = 2026,
            ServiceCharge = 0m
        });
        var invoiceId = inv.Data!.Id;

        var req = new CreatePaymentRequest
        {
            InvoiceId = invoiceId,
            Amount = 1500000m,
            PaymentMethod = "VIETQR",
            BankTransactionReference = "TEST-DUP-1",
            BankTransferredAt = DateTime.UtcNow
        };

        var res1 = await paymentService.ProcessPaymentAsync(req, "same-key-999", 2);
        var res2 = await paymentService.ProcessPaymentAsync(req, "same-key-999", 2);

        Assert.True(res1.Success);
        Assert.True(res2.Success);
        Assert.Equal(res1.Data!.Id, res2.Data!.Id);

        var paymentCount = await _db.Payments.CountAsync(p => p.InvoiceId == invoiceId);
        var updatedInvoice = await _db.Invoices.FirstAsync(i => i.Id == invoiceId);

        Assert.Equal(1, paymentCount);
        Assert.Equal(1500000m, updatedInvoice.PaidAmount);
        Assert.Equal("PARTIALLY_PAID", updatedInvoice.Status);
    }
}
