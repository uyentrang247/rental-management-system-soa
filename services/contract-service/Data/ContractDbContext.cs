using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Data;

public class ContractDbContext : DbContext
{
    public ContractDbContext(DbContextOptions<ContractDbContext> options) : base(options)
    {
    }

    public DbSet<TenantProfile> TenantProfiles => Set<TenantProfile>();
    public DbSet<TenancyContract> TenancyContracts => Set<TenancyContract>();
    public DbSet<ContractMember> ContractMembers => Set<ContractMember>();
    public DbSet<HandoverRecord> HandoverRecords => Set<HandoverRecord>();
    public DbSet<DepositReceipt> DepositReceipts => Set<DepositReceipt>();
    public DbSet<ContractRenewal> ContractRenewals => Set<ContractRenewal>();
    public DbSet<ContractRenewalRequest> ContractRenewalRequests => Set<ContractRenewalRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Soft Delete Global Filter
        modelBuilder.Entity<TenantProfile>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<TenancyContract>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<ContractMember>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<HandoverRecord>().HasQueryFilter(x => !x.IsDeleted);

        modelBuilder.Entity<DepositReceipt>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<ContractRenewal>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<ContractRenewalRequest>().HasQueryFilter(x => !x.IsDeleted);
        modelBuilder.Entity<ContractRenewalRequest>().HasOne<TenancyContract>().WithMany()
            .HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DepositReceipt>().HasOne<TenancyContract>().WithMany()
            .HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ContractRenewal>().HasOne<TenancyContract>().WithMany()
            .HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);

        // Unique Indexes & Restrict Delete
        modelBuilder.Entity<TenantProfile>()
            .HasIndex(x => new { x.LandlordId, x.IdentityCard })
            .IsUnique();

        modelBuilder.Entity<TenancyContract>()
            .HasIndex(x => x.ContractCode)
            .IsUnique();

        modelBuilder.Entity<TenancyContract>()
            .HasIndex(x => x.RoomId).IsUnique()
            .HasDatabaseName("IX_TenancyContracts_ReservedRoom")
            .HasFilter(ContractRoomReservation.Filter);

        modelBuilder.Entity<TenancyContract>()
            .HasOne(c => c.Tenant)
            .WithMany(t => t.Contracts)
            .HasForeignKey(c => c.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ContractMember>()
            .HasOne(m => m.Contract)
            .WithMany(c => c.Members)
            .HasForeignKey(m => m.ContractId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<HandoverRecord>()
            .HasOne(h => h.Contract)
            .WithMany(c => c.HandoverRecords)
            .HasForeignKey(h => h.ContractId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
