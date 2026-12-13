using Microsoft.EntityFrameworkCore;

namespace RentalManagement.Services.Contract.Monitoring;

public class SoaOperation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public long ContractId { get; set; }
    public long ActorId { get; set; }
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "RUNNING";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public long DurationMs { get; set; }
    public int? HttpStatus { get; set; }
    public List<SoaStep> Steps { get; set; } = [];
}

public class SoaStep
{
    public long Id { get; set; }
    public string OperationId { get; set; } = "";
    public string Service { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "RUNNING";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public long DurationMs { get; set; }
    public int? HttpStatus { get; set; }
}

public class SoaJournalDb(DbContextOptions<SoaJournalDb> options) : DbContext(options)
{
    public DbSet<SoaOperation> Operations => Set<SoaOperation>();
    public DbSet<SoaStep> Steps => Set<SoaStep>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SoaOperation>().HasIndex(o => new { o.StartedAt, o.Id });
        model.Entity<SoaOperation>().HasIndex(o => o.ContractId);
        model.Entity<SoaOperation>().HasIndex(o => o.Status);
        model.Entity<SoaOperation>().HasMany(o => o.Steps).WithOne().HasForeignKey(s => s.OperationId);
    }
}
