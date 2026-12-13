using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Data;

namespace RentalManagement.Services.Contract.Monitoring;

[ApiController, Authorize(Roles = "ADMIN")]
[Route("api/soa/operations")]
public class SoaOperationsController(SoaJournalDb journal, ContractDbContext contracts, ContractOperationGate gate) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? status, [Range(1, long.MaxValue)] long? contractId,
        [Range(1, 100000)] int page = 1, [Range(1, 50)] int pageSize = 20)
    {
        if (status is not (null or "" or "RUNNING" or "SUCCEEDED" or "FAILED")) return BadRequest();
        var query = journal.Operations.AsNoTracking();
        if (!string.IsNullOrEmpty(status)) query = query.Where(o => o.Status == status);
        if (contractId.HasValue) query = query.Where(o => o.ContractId == contractId);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(o => o.StartedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(o => new
            { o.Id, o.ContractId, o.ActorId, o.Kind, o.Status, o.StartedAt, o.FinishedAt, o.DurationMs, o.HttpStatus,
                StepCount = o.Steps.Count, FailedSteps = o.Steps.Count(s => s.Status == "FAILED" || s.Status == "UNKNOWN") }).ToListAsync();
        return Ok(ApiResponse<object>.Ok(new { items, total, page, pageSize }));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Details(string id)
    {
        var operation = await journal.Operations.AsNoTracking().Include(o => o.Steps).FirstOrDefaultAsync(o => o.Id == id);
        if (operation is null) return NotFound(ApiResponse<object>.Fail("Không tìm thấy giao dịch.", 404));
        operation.Steps = operation.Steps.OrderBy(s => s.Id).ToList();
        var contract = await contracts.TenancyContracts.AsNoTracking().Where(c => c.Id == operation.ContractId)
            .Select(c => new { c.ContractCode, c.Status, c.TerminationNote }).FirstOrDefaultAsync();
        return Ok(ApiResponse<object>.Ok(new
        {
            operation, contractStatus = contract?.Status, contractCode = contract?.ContractCode,
            canRecover = contract is not null && (contract.Status is "ACTIVATING" or "TERMINATING" or "RECOVERY_REQUIRED") && !gate.IsActive(operation.ContractId)
        }));
    }
}
