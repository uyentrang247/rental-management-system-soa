using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Commerce.Models.Entities;

namespace RentalManagement.Services.Commerce.Data;

public class CommerceDbContext(DbContextOptions<CommerceDbContext> options) : DbContext(options)
{
    public DbSet<UtilityProduct> UtilityProducts => Set<UtilityProduct>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UtilityProduct>().HasIndex(product => product.LandlordId);
        modelBuilder.Entity<ServiceOrder>().HasOne<UtilityProduct>().WithMany()
            .HasForeignKey(order => order.UtilityProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
