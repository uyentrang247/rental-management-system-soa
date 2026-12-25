using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Data;

// Service dùng EnsureCreated nên contract.db có sẵn không tự có cột/bảng mới.
// Bổ sung tại chỗ, không xóa dữ liệu, chạy lại nhiều lần vẫn an toàn.
public static class LeaseLifecycleSchema
{
    private static readonly (string Name, string Type)[] ContractColumns =
    {
        ("MoveOutNoticeAt", "TEXT NULL"), ("PlannedMoveOutDate", "TEXT NULL"),
        ("MoveOutNote", "TEXT NULL"), ("EarlyTerminationPenalty", "TEXT NULL"),
        ("Notes", "TEXT NULL")
    };

    public static async Task EnsureAsync(ContractDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync();
        try
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info('TenancyContracts');";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) existing.Add(reader.GetString(1));
            }
            var statements = ContractColumns.Where(c => !existing.Contains(c.Name))
                .Select(c => $"ALTER TABLE TenancyContracts ADD COLUMN {c.Name} {c.Type};").ToList();
            statements.Add("""
                CREATE TABLE IF NOT EXISTS DepositReceipts (
                    Id INTEGER NOT NULL CONSTRAINT PK_DepositReceipts PRIMARY KEY AUTOINCREMENT,
                    ContractId INTEGER NOT NULL, MemberId INTEGER NULL, PayerName TEXT NOT NULL,
                    Amount TEXT NOT NULL, Method TEXT NOT NULL, PaidAt TEXT NOT NULL, Note TEXT NULL,
                    RecordedByUserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsDeleted INTEGER NOT NULL,
                    CONSTRAINT FK_DepositReceipts_TenancyContracts_ContractId FOREIGN KEY (ContractId) REFERENCES TenancyContracts (Id) ON DELETE RESTRICT);
                """);
            statements.Add("CREATE INDEX IF NOT EXISTS IX_DepositReceipts_ContractId ON DepositReceipts (ContractId);");
            statements.Add("""
                CREATE TABLE IF NOT EXISTS ContractRenewals (
                    Id INTEGER NOT NULL CONSTRAINT PK_ContractRenewals PRIMARY KEY AUTOINCREMENT,
                    ContractId INTEGER NOT NULL, OldEndDate TEXT NOT NULL, NewEndDate TEXT NOT NULL,
                    OldMonthlyRent TEXT NOT NULL, NewMonthlyRent TEXT NOT NULL, Note TEXT NULL,
                    CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsDeleted INTEGER NOT NULL,
                    CONSTRAINT FK_ContractRenewals_TenancyContracts_ContractId FOREIGN KEY (ContractId) REFERENCES TenancyContracts (Id) ON DELETE RESTRICT);
                """);
            statements.Add("CREATE INDEX IF NOT EXISTS IX_ContractRenewals_ContractId ON ContractRenewals (ContractId);");
            statements.Add("""
                CREATE TABLE IF NOT EXISTS ContractRenewalRequests (
                    Id INTEGER NOT NULL CONSTRAINT PK_ContractRenewalRequests PRIMARY KEY AUTOINCREMENT,
                    ContractId INTEGER NOT NULL, ExtendMonths INTEGER NOT NULL, Note TEXT NULL, Status TEXT NOT NULL,
                    ResponseNote TEXT NULL, RespondedAt TEXT NULL,
                    OfferedMonthlyRent TEXT NULL, TenantSeenAt TEXT NULL,
                    CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL, IsDeleted INTEGER NOT NULL,
                    CONSTRAINT FK_ContractRenewalRequests_TenancyContracts_ContractId FOREIGN KEY (ContractId) REFERENCES TenancyContracts (Id) ON DELETE RESTRICT);
                """);
            statements.Add("CREATE INDEX IF NOT EXISTS IX_ContractRenewalRequests_ContractId ON ContractRenewalRequests (ContractId);");
            foreach (var sql in statements)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    // Hợp đồng đã kích hoạt trước khi có chức năng thu cọc (và dữ liệu mẫu) được coi là đã thu đủ cọc
    public static async Task BackfillReceiptsAsync(ContractDbContext db)
    {
        var contracts = await db.TenancyContracts.Include(c => c.Tenant)
            .Where(c => c.Status != "DRAFT" && c.Status != "CANCELLED" && c.Status != "ACTIVATING"
                        && !db.DepositReceipts.IgnoreQueryFilters().Any(r => r.ContractId == c.Id))
            .ToListAsync();
        foreach (var contract in contracts.Where(c => c.DepositAmount > 0))
            db.DepositReceipts.Add(new DepositReceipt
            {
                ContractId = contract.Id, PayerName = contract.Tenant?.FullName ?? "Người đại diện",
                Amount = contract.DepositAmount, Method = "CASH", PaidAt = contract.StartDate,
                Note = "Ghi nhận từ hợp đồng đã kích hoạt trước đó"
            });
        await db.SaveChangesAsync();
    }
}
