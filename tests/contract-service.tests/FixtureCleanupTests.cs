using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class FixtureCleanupTests
{
    [Fact]
    public async Task Cleanup_WaitsForTransientWindowsFileLock()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fixture = new CleanupFixture();
        Directory.CreateDirectory(fixture.PathToDirectory);
        using var handle = new FileStream(Path.Combine(fixture.PathToDirectory, "service.db-shm"),
            FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var cleanup = fixture.DisposeAsync();
        try
        {
            Assert.False(cleanup.IsCompleted);
        }
        finally
        {
            handle.Dispose();
        }
        await cleanup;
        Assert.False(Directory.Exists(fixture.PathToDirectory));
    }

    private sealed class CleanupFixture() : ServiceApiFixture("unused", "unused")
    {
        public string PathToDirectory => directory;
    }
}
