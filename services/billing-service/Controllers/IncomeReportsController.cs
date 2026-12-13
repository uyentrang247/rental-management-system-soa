using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Data;

namespace RentalManagement.Services.Billing.Controllers;

// Read contract for Commerce P&L. Keep invoice generation and payment flows separate.
[ApiController, Authorize(Roles = "LANDLORD")]
[Route("api/billing/income")]
public class IncomeReportsController(BillingDbContext db, IHttpClientFactory clients) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([Range(2020, 2100)] int year, CancellationToken cancellationToken)
    {
        HashSet<long> roomIds;
        try
        {
            using var client = clients.CreateClient("RoomService");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await client.GetAsync("/api/rooms", timeout.Token);
            response.EnsureSuccessStatusCode();
            var envelope = await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            if (!envelope.GetProperty("success").GetBoolean()) return Unavailable();
            roomIds = envelope.GetProperty("data").GetProperty("rooms").EnumerateArray()
                .Select(room => room.GetProperty("id").GetInt64()).ToHashSet();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        { return Unavailable(); }
        var start = new DateTime(year, 1, 1).AddHours(-7);
        var end = new DateTime(year + 1, 1, 1).AddHours(-7);
        var invoices = await db.Invoices.AsNoTracking().Where(i => !i.IsDeleted && roomIds.Contains(i.RoomId) &&
                i.Status == "PAID" && (i.PaidAt == null || i.PaidAt >= start && i.PaidAt < end))
            .Select(i => new { i.Id, i.Status, i.PaidAt, i.RoomCharge, i.ElectricityCharge, i.WaterCharge, i.TotalAmount, i.PaidAmount })
            .ToListAsync(cancellationToken);
        if (invoices.Any(i => i.PaidAt == null)) return Unavailable();
        return Ok(ApiResponse<object>.Ok(invoices.Where(i => i.PaidAmount >= i.TotalAmount)));
    }

    private ObjectResult Unavailable() => StatusCode(503, ApiResponse<object>.Fail("Chưa xác minh được doanh thu hoặc quyền sở hữu phòng. Vui lòng thử lại.", 503));
}
