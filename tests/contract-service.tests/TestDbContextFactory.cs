using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Data;

namespace RentalManagement.Services.Contract.Tests;

public static class TestDbContextFactory
{
    public static ContractDbContext CreateSqliteInMemoryDb()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<ContractDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new ContractDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }
}