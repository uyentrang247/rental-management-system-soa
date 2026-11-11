using System.Linq;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Backend.Models.Entities;

namespace RentalManagement.Backend.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // 1. Tài khoản, Xác thực & Nhật ký Email
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EmailLog> EmailLogs => Set<EmailLog>();

    // 2. Chi nhánh, Phòng trọ & Danh sách chờ
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomWaitlist> RoomWaitlists => Set<RoomWaitlist>();

    // 3. Khách thuê & Hợp đồng đa người ở
    public DbSet<TenantProfile> TenantProfiles => Set<TenantProfile>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractMember> ContractMembers => Set<ContractMember>();

    // 4. Điện nước, Hóa đơn VietQR & Thanh toán
    public DbSet<MeterReading> MeterReadings => Set<MeterReading>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();

    // 5. Thương mại dịch vụ nội khu, Chi phí nhà cung cấp & Bảo trì
    public DbSet<UtilityProduct> UtilityProducts => Set<UtilityProduct>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();
    public DbSet<ServiceOrderItem> ServiceOrderItems => Set<ServiceOrderItem>();
    public DbSet<SupplierExpense> SupplierExpenses => Set<SupplierExpense>();
    public DbSet<MaintenanceTicket> MaintenanceTickets => Set<MaintenanceTicket>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>()
            .HasIndex(u => u.Username)
            .IsUnique();

        modelBuilder.Entity<Room>()
            .HasIndex(r => new { r.BranchId, r.RoomCode })
            .IsUnique();

        modelBuilder.Entity<Contract>()
            .HasIndex(c => c.ContractCode)
            .IsUnique();

        modelBuilder.Entity<MeterReading>()
            .HasIndex(m => new { m.RoomId, m.BillingYear, m.BillingMonth })
            .IsUnique();

        modelBuilder.Entity<Invoice>()
            .HasIndex(i => i.InvoiceCode)
            .IsUnique();

        modelBuilder.Entity<Payment>()
            .HasIndex(p => p.IdempotencyKey)
            .IsUnique();

        modelBuilder.Entity<ServiceOrder>()
            .HasIndex(o => o.OrderCode)
            .IsUnique();

        // Tránh xóa dây chuyền gây lỗi vòng lặp quan hệ trên SQLite
        foreach (var fk in modelBuilder.Model.GetEntityTypes()
                     .SelectMany(e => e.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
