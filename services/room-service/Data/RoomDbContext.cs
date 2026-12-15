using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Room.Models.Entities;

namespace RentalManagement.Services.Room.Data;

public class RoomDbContext : DbContext
{
    public RoomDbContext(DbContextOptions<RoomDbContext> options) : base(options)
    {
    }

    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<RoomEntity> Rooms => Set<RoomEntity>();
    public DbSet<RoomWaitlist> RoomWaitlists => Set<RoomWaitlist>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Branch>(entity =>
        {
            entity.ToTable("Branches");
            entity.HasKey(b => b.Id);
            entity.HasIndex(b => b.LandlordId);
            entity.HasQueryFilter(b => !b.IsDeleted);
        });

        modelBuilder.Entity<RoomEntity>(entity =>
        {
            entity.ToTable("Rooms");
            entity.HasKey(r => r.Id);

            // Ràng buộc nghiệp vụ: Mã phòng (RoomCode) là duy nhất trong cùng 1 chi nhánh
            entity.HasIndex(r => new { r.BranchId, r.RoomCode })
                .IsUnique()
                .HasFilter("IsDeleted = 0");

            entity.HasIndex(r => r.Status);
            entity.HasIndex(r => r.ReservedByUserId).IsUnique()
                .HasFilter("ReservedByUserId IS NOT NULL AND IsDeleted = 0");
            entity.HasQueryFilter(r => !r.IsDeleted);

            entity.HasOne(r => r.Branch)
                .WithMany(b => b.Rooms)
                .HasForeignKey(r => r.BranchId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RoomWaitlist>(entity =>
        {
            entity.ToTable("RoomWaitlists");
            entity.HasKey(w => w.Id);
            entity.HasIndex(w => new { w.RoomId, w.Status });
            entity.HasQueryFilter(w => !w.IsDeleted);

            entity.HasOne(w => w.Room)
                .WithMany(r => r.Waitlists)
                .HasForeignKey(w => w.RoomId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
