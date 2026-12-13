using System.Diagnostics;

namespace RentalManagement.Services.Contract.Monitoring;

public class SoaJournal(SoaJournalDb db, IHttpContextAccessor? accessor = null)
{
    public SoaOperation? Current { get; private set; }
    private Stopwatch? timer;
    public async Task BeginAsync(long contractId, long actorId, string kind)
    {
        Current = new SoaOperation { ContractId = contractId, ActorId = actorId, Kind = kind };
        db.Operations.Add(Current);
        await db.SaveChangesAsync();
        timer = Stopwatch.StartNew();
    }
    public async Task<T> StepAsync<T>(string service, string name, Func<Task<T>> call, Func<T, bool> succeeded)
    {
        if (Current is null) return await call();
        var step = new SoaStep { OperationId = Current.Id, Service = service, Name = name };
        db.Steps.Add(step);
        await db.SaveChangesAsync();
        var watch = Stopwatch.StartNew();
        if (accessor?.HttpContext is { } context) context.Items["Soa.CurrentStep"] = step;
        try
        {
            var result = await call();
            step.Status = succeeded(result) ? "SUCCEEDED" : "FAILED";
            return result;
        }
        catch (RentalManagement.Services.Contract.Services.UnknownRemoteOutcomeException) { step.Status = "UNKNOWN"; throw; }
        catch { step.Status = "FAILED"; throw; }
        finally
        {
            accessor?.HttpContext?.Items.Remove("Soa.CurrentStep");
            step.DurationMs = watch.ElapsedMilliseconds;
            await db.SaveChangesAsync();
        }
    }
    public async Task FinishAsync(int status)
    {
        if (Current is null) return;
        Current.Status = status is >= 200 and < 300 ? "SUCCEEDED" : "FAILED";
        Current.HttpStatus = status;
        Current.FinishedAt = DateTime.UtcNow;
        Current.DurationMs = timer?.ElapsedMilliseconds ?? 0;
        await db.SaveChangesAsync();
    }
}
