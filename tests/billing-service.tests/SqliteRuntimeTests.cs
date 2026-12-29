using Microsoft.Data.Sqlite;

namespace RentalManagement.Services.Billing.Tests;

public class SqliteRuntimeTests
{
    [Fact]
    public async Task NativeSqlite_IsAtLeastSecurityFix3502()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version()";
        var version = Version.Parse((string)(await command.ExecuteScalarAsync())!);
        Assert.True(version >= new Version(3, 50, 2), $"Loaded SQLite {version}, requires >= 3.50.2.");
    }
}
