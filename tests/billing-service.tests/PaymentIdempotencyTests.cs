using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;
using RentalManagement.Services.Billing.Services;
using Xunit;

namespace RentalManagement.Services.Billing.Tests;

public class PaymentIdempotencyTests : IAsyncLifetime
{
    private readonly string path=Path.Combine(Path.GetTempPath(),"payment-key-"+Guid.NewGuid().ToString("N")+".db");
    private BillingDbContext Db()=>new(new DbContextOptionsBuilder<BillingDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options);
    public async Task InitializeAsync()
    {
        await using var db=Db();await db.Database.EnsureCreatedAsync();
        db.Invoices.AddRange(new Invoice{Id=1,InvoiceCode="INV-1",RoomId=1,BillingMonth=1,BillingYear=2026,TotalAmount=1000},
            new Invoice{Id=2,InvoiceCode="INV-2",RoomId=2,BillingMonth=1,BillingYear=2026,TotalAmount=1000});
        await db.SaveChangesAsync();
    }
    public Task DisposeAsync(){File.Delete(path);return Task.CompletedTask;}
    private static CreatePaymentRequest Request(long invoice=1,decimal amount=100,string method="CASH",string? notes=null)=>new(){InvoiceId=invoice,Amount=amount,PaymentMethod=method,Notes=notes};
    [Theory]
    [InlineData(2,100,"CASH",7,"note")]
    [InlineData(1,200,"CASH",7,"note")]
    [InlineData(1,100,"VIETQR",7,"note")]
    [InlineData(1,100,"CASH",8,"note")]
    [InlineData(1,100,"CASH",7,"different")]
    public async Task ReusedKeyForDifferentPayloadOrActorIsConflict(long invoice,decimal amount,string method,long actor,string notes)
    {
        await using var db=Db();var service=new PaymentService(db);
        Assert.True((await service.ProcessPaymentAsync(Request(notes:"note"),"same",7)).Success);
        var response=await service.ProcessPaymentAsync(Request(invoice,amount,method,notes),"same",actor);
        Assert.False(response.Success);Assert.Equal(409,response.StatusCode);Assert.Null(response.Data);
        Assert.Equal(1,await db.Payments.CountAsync());Assert.Equal(100,(await db.Invoices.FindAsync(1L))!.PaidAmount);
        Assert.Equal(0,(await db.Invoices.FindAsync(2L))!.PaidAmount);
    }
    [Fact]
    public async Task ExactRetryPreservesReceiptAndNormalizesKeyAndMethod()
    {
        await using var db=Db();var service=new PaymentService(db);
        var first=await service.ProcessPaymentAsync(Request(method:" cash ")," same ",7);
        var retry=await service.ProcessPaymentAsync(Request(),"same",7);
        Assert.True(first.Success);Assert.True(retry.Success);
        Assert.Equal(first.Data!.Id,retry.Data!.Id);Assert.Equal(first.Data.PaidAt,retry.Data.PaidAt);
        Assert.Equal("CASH",retry.Data.PaymentMethod);Assert.Single(await db.Payments.ToListAsync());
    }
    [Fact]
    public async Task ConcurrentIdenticalRetryCreatesOneReceipt()
    {
        async Task<RentalManagement.Common.ApiResponse<PaymentDto>> Pay(){await using var db=Db();return await new PaymentService(db).ProcessPaymentAsync(Request(),"same",7);}
        var results=await Task.WhenAll(Task.Run(Pay),Task.Run(Pay));
        Assert.All(results,r=>Assert.True(r.Success,r.Message));Assert.Equal(results[0].Data!.Id,results[1].Data!.Id);
        await using var db=Db();Assert.Equal(1,await db.Payments.CountAsync());Assert.Equal(100,(await db.Invoices.FindAsync(1L))!.PaidAmount);
    }

    [Fact]
    public async Task ManualBankTransferNeedsReferenceAndCannotBeConfirmedTwice()
    {
        await using var db = Db();
        var service = new PaymentService(db);
        var missing = await service.ProcessPaymentAsync(Request(method: "VIETQR"), "first", 7);
        Assert.False(missing.Success);
        Assert.Equal(400, missing.StatusCode);
        Assert.Empty(await db.Payments.ToListAsync());

        var transfer = new CreatePaymentRequest
        {
            InvoiceId = 1, Amount = 100, PaymentMethod = "VIETQR",
            BankTransactionReference = "FT123456",
            BankTransferredAt = new DateTime(2026, 1, 2, 10, 30, 0, DateTimeKind.Utc)
        };
        var first = await service.ProcessPaymentAsync(transfer, "first", 7);
        Assert.True(first.Success, first.Message);
        Assert.Equal("PARTIALLY_PAID", first.Data!.InvoiceStatus);
        Assert.Equal("FT123456", first.Data.BankTransactionReference);

        transfer.InvoiceId = 2;
        var duplicate = await service.ProcessPaymentAsync(transfer, "second", 7);
        Assert.False(duplicate.Success);
        Assert.Equal(409, duplicate.StatusCode);
        Assert.Single(await db.Payments.ToListAsync());
    }
}
