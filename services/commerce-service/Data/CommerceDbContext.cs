using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Models.Entities;

namespace RentalManagement.Services.Commerce.Data;

public class CommerceDbContext(DbContextOptions<CommerceDbContext> options) : DbContext(options)
{
    public DbSet<UtilityProduct> UtilityProducts => Set<UtilityProduct>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();

    public DbSet<MaintenanceTicket> MaintenanceTickets => Set<MaintenanceTicket>();

    public DbSet<SupplierExpense> SupplierExpenses => Set<SupplierExpense>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SupplierExpense>().HasIndex(expense => new { expense.LandlordId, expense.Year, expense.Month });
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(ticket => ticket.TenantUserId);
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(ticket => ticket.LandlordId);
        modelBuilder.Entity<MaintenanceTicket>().HasIndex(ticket => new { ticket.ContractId, ticket.LandlordId });
        modelBuilder.Entity<UtilityProduct>().HasIndex(product => product.LandlordId);
        modelBuilder.Entity<ServiceOrder>().Property(order => order.PaymentStatus).HasDefaultValue("UNPAID");
        modelBuilder.Entity<ServiceOrder>().HasOne<UtilityProduct>().WithMany()
            .HasForeignKey(order => order.UtilityProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
