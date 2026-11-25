using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Models.DTOs;
using RentalManagement.Services.Commerce.Services;

namespace RentalManagement.Services.Commerce.Controllers;

[ApiController]
[Authorize(Roles = "TENANT,LANDLORD")]
[Route("api/commerce/maintenance-tickets")]
public class MaintenanceTicketsController(MaintenanceService service) : ControllerBase
{
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool IsLandlord => User.IsInRole("LANDLORD");

    [HttpGet]
    public async Task<ApiResponse<List<MaintenanceTicketDto>>> List(CancellationToken cancellationToken) =>
        ApiResponse<List<MaintenanceTicketDto>>.Ok(await service.ListAsync(UserId, IsLandlord, cancellationToken));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        var ticket = await service.GetAsync(id, UserId, IsLandlord, cancellationToken);
        return ticket is null
            ? NotFound(ApiResponse<MaintenanceTicketDto>.Fail("Không tìm thấy phiếu báo hỏng.", 404))
            : Ok(ApiResponse<MaintenanceTicketDto>.Ok(ticket));
    }

    [HttpPost]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> Create(CreateMaintenanceTicket request, CancellationToken cancellationToken) =>
        Respond(await service.CreateAsync(UserId, request, cancellationToken));

    [HttpPost("{id:long}/cancel")]
    [Authorize(Roles = "TENANT")]
    public async Task<IActionResult> Cancel(long id, CancellationToken cancellationToken) =>
        Respond(await service.CancelAsync(id, UserId, cancellationToken));

    [HttpPost("{id:long}/accept")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> Accept(long id, CancellationToken cancellationToken) =>
        Respond(await service.AcceptAsync(id, UserId, cancellationToken));

    [HttpPost("{id:long}/resolve")]
    [Authorize(Roles = "LANDLORD")]
    public async Task<IActionResult> Resolve(long id, ResolveMaintenanceTicket request, CancellationToken cancellationToken) =>
        Respond(await service.ResolveAsync(id, UserId, request, cancellationToken));

    private IActionResult Respond<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}
