using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace RentalManagement.Services.Contract.Monitoring;

public class ContractOperationGate
{
    private readonly HashSet<long> active = [];
    public bool Enter(long id) { lock (active) return active.Add(id); }
    public bool IsActive(long id) { lock (active) return active.Contains(id); }
    public void Exit(long id) { lock (active) active.Remove(id); }
}

public class SoaOperationFilter(SoaJournal journal, ContractOperationGate gate) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        context.ActionDescriptor.RouteValues.TryGetValue("action", out var action);
        context.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller);
        if (controller != "Contracts" ||
            action is not ("Activate" or "Terminate" or "Recover") ||
            !context.ActionArguments.TryGetValue("id", out var value) || value is not long id)
        { await next(); return; }
        if (!gate.Enter(id))
        {
            context.Result = new ConflictObjectResult(new { success = false, message = "Hợp đồng đang được xử lý. Vui lòng chờ thao tác hiện tại kết thúc." });
            return;
        }
        try
        {
            await journal.BeginAsync(id, long.Parse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!), action.ToUpperInvariant());
            context.HttpContext.Response.Headers["X-Soa-Operation-Id"] = journal.Current!.Id;
            context.HttpContext.Response.Headers["X-Correlation-Id"] = journal.Current.Id;
            try
            {
                var result = await next();
                var status = result.Result switch
                {
                    ForbidResult => 403,
                    ChallengeResult => 401,
                    _ => (result.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode
                };
                await journal.FinishAsync(result.Exception is not null && !result.ExceptionHandled ? 500 : status);
            }
            catch { await journal.FinishAsync(500); throw; }
        }
        finally { gate.Exit(id); }
    }
}
