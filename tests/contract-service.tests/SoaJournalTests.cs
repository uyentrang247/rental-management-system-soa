using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Monitoring;

namespace RentalManagement.Services.Contract.Tests;

public class SoaJournalTests
{
    [Fact]
    public async Task JournalPersistsSuccessAndFailureAcrossReopenWithoutExceptionText()
    {
        var file = Path.Combine(Path.GetTempPath(), "soa-journal-test-" + Guid.NewGuid().ToString("N") + ".db");
        var options = new DbContextOptionsBuilder<SoaJournalDb>().UseSqlite($"Data Source={file};Pooling=False").Options;
        string id;
        try
        {
            await using (var db = new SoaJournalDb(options))
            {
                await db.Database.EnsureCreatedAsync();
                var journal = new SoaJournal(db);
                await journal.BeginAsync(1, 2, "ACTIVATE");
                id = journal.Current!.Id;
                await journal.StepAsync("Auth", "Cấp tài khoản", () => Task.FromResult(true), r => r);
                await Assert.ThrowsAsync<InvalidOperationException>(() => journal.StepAsync<bool>("Room", "Đổi trạng thái",
                    () => throw new InvalidOperationException("private-secret-not-for-journal"), r => r));
                await journal.FinishAsync(503);
            }
            await using var reopened = new SoaJournalDb(options);
            var op = await reopened.Operations.Include(o => o.Steps).SingleAsync(o => o.Id == id);
            Assert.Equal("FAILED", op.Status);
            Assert.NotNull(op.FinishedAt);
            Assert.Equal(new[] { "SUCCEEDED", "FAILED" }, op.Steps.OrderBy(s => s.Id).Select(s => s.Status));
            Assert.DoesNotContain("private-secret", System.Text.Json.JsonSerializer.Serialize(op));
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    [Fact]
    public void GateSerializesSameContractWithoutBlockingDifferentContract()
    {
        var gate = new ContractOperationGate();
        Assert.True(gate.Enter(1));
        Assert.False(gate.Enter(1));
        Assert.True(gate.Enter(2));
        gate.Exit(1);
        Assert.True(gate.Enter(1));
    }
}
