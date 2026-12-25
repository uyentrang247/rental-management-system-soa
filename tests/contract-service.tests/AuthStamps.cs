using Microsoft.Data.Sqlite;

namespace RentalManagement.Services.Contract.Tests;

// Đọc securityStamp trong auth.db tạm để token test được auth-service thật chấp nhận
internal static class AuthStamps
{
    public static string? Read(string? authDatabase, string userId)
    {
        if (authDatabase is null) return null;
        using var connection = new SqliteConnection($"Data Source={authDatabase};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SecurityStamp FROM Users WHERE Id = $id";
        command.Parameters.AddWithValue("$id", userId);
        return command.ExecuteScalar() as string;
    }
}
