using Microsoft.EntityFrameworkCore;

namespace RentalManagement.Services.Contract.Data;

public static class ContractRoomReservation
{
    public const string Filter = "\"IsDeleted\" = 0 AND \"Status\" IN ('ACTIVATING','ACTIVE','TERMINATING','RECOVERY_REQUIRED')";
    public static readonly string[] States = ["ACTIVATING", "ACTIVE", "TERMINATING", "RECOVERY_REQUIRED"];

    // Contract uses EnsureCreated; explicitly upgrade existing databases too.
    // Conflicting legacy rows must be reconciled; never delete them automatically.
    public static Task EnsureIndexAsync(ContractDbContext db) => db.Database.ExecuteSqlRawAsync(
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_TenancyContracts_ReservedRoom ON TenancyContracts(RoomId) WHERE " + Filter);
}
