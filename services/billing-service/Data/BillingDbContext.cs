using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Data;

public class BillingDbContext : DbContext
{
    public BillingDbContext(DbContextOptions<BillingDbContext> options) : base(options)
    {
    }

    public DbSet<MeterReading> MeterReadings => Set<MeterReading>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<LandlordBankAccount> LandlordBankAccounts => Set<LandlordBankAccount>();
    public DbSet<LandlordBillingSettings> LandlordBillingSettings => Set<LandlordBillingSettings>();
    public DbSet<InvoiceReminderLog> InvoiceReminderLogs => Set<InvoiceReminderLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Chống ghi trùng chỉ số điện nước cùng phòng, cùng tháng/năm (BR-03)
        modelBuilder.Entity<MeterReading>()
            .HasIndex(m => new { m.RoomId, m.BillingMonth, m.BillingYear })
            .IsUnique();

        // Mã hóa đơn là duy nhất + chống lập trùng hóa đơn cùng kỳ (BR-04)
        modelBuilder.Entity<Invoice>()
            .HasIndex(i => i.InvoiceCode)
            .IsUnique();

        modelBuilder.Entity<Invoice>()
            .HasIndex(i => new { i.RoomId, i.BillingMonth, i.BillingYear })
            .IsUnique();

        modelBuilder.Entity<Invoice>()
            .HasIndex(i => i.LandlordId);

        // Chống thanh toán trùng lặp bằng IdempotencyKey (AC-05)
        modelBuilder.Entity<Payment>()
            .HasIndex(p => p.IdempotencyKey)
            .IsUnique();

        modelBuilder.Entity<Payment>()
            .HasIndex(p => p.BankTransactionReference)
            .IsUnique();

        modelBuilder.Entity<Payment>()
            .HasOne(p => p.Invoice)
            .WithMany(i => i.Payments)
            .HasForeignKey(p => p.InvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Mỗi chủ trọ có 1 cấu hình STK VietQR và 1 cấu hình biểu giá điện/nước/dịch vụ
        modelBuilder.Entity<LandlordBankAccount>()
            .HasIndex(b => b.LandlordId)
            .IsUnique();

        modelBuilder.Entity<LandlordBillingSettings>()
            .HasIndex(s => s.LandlordId)
            .IsUnique();

        modelBuilder.Entity<InvoiceReminderLog>()
            .HasIndex(r => new { r.LandlordId, r.InvoiceId });
    }
}
