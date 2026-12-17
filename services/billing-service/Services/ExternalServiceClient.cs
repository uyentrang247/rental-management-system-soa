using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Models.DTOs;

namespace RentalManagement.Services.Billing.Services;

public class RoomContractSnapshot
{
    public bool ContractServiceReachable { get; set; }
    public bool HasActiveContract { get; set; }
    public long LandlordId { get; set; }
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public long? TenantUserId { get; set; }
    public string? TenantEmail { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal ElectricityUnitPrice { get; set; }
    public decimal WaterUnitPrice { get; set; }
}

internal class ExternalContractDto
{
    public long Id { get; set; }
    public long LandlordId { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public decimal MonthlyRent { get; set; }
    public string Status { get; set; } = string.Empty;
    public ExternalTenantDto? Tenant { get; set; }
}

internal class ExternalTenantDto
{
    public string FullName { get; set; } = string.Empty;
    public long? UserId { get; set; }
    public string? Email { get; set; }
}

internal class ExternalRoomDto
{
    public long Id { get; set; }
    public long LandlordId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
}

public interface IExternalServiceClient
{
    Task<RoomContractSnapshot> GetRoomContractSnapshotAsync(GenerateInvoiceRequest request, string fallbackRoomCode);

    Task<(bool Reachable, List<UnbilledMaintenanceChargeDto> Items)> GetUnbilledMaintenanceChargesAsync(long contractId)
        => Task.FromResult((true, new List<UnbilledMaintenanceChargeDto>()));

    Task<bool> MarkMaintenanceTicketBilledAsync(long ticketId, long invoiceId)
        => Task.FromResult(true);

    Task<string?> GetTenantEmailByContractAsync(long contractId)
        => Task.FromResult<string?>(null);
}

public class ExternalServiceClient : IExternalServiceClient
{
    private readonly IHttpClientFactory _httpClientFactory;

    public ExternalServiceClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<RoomContractSnapshot> GetRoomContractSnapshotAsync(GenerateInvoiceRequest request, string fallbackRoomCode)
    {
        ExternalContractDto? activeContract = null;
        ExternalRoomDto? roomInfo = null;
        var contractServiceReachable = false;

        try
        {
            var contractClient = _httpClientFactory.CreateClient("ContractService");
            var res = await contractClient.GetAsync("/api/contracts?status=ACTIVE");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<List<ExternalContractDto>>>();
                if (wrapper is { Success: true, Data: not null })
                {
                    contractServiceReachable = true;
                    activeContract = wrapper.Data.FirstOrDefault(c => c.RoomId == request.RoomId && c.Status == "ACTIVE");
                }
            }
        }
        catch { }

        try
        {
            var roomClient = _httpClientFactory.CreateClient("RoomService");
            var res = await roomClient.GetAsync($"/api/rooms/{request.RoomId}");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<ExternalRoomDto>>();
                roomInfo = wrapper?.Data;
            }
        }
        catch { }

        return new RoomContractSnapshot
        {
            ContractServiceReachable = contractServiceReachable,
            HasActiveContract = activeContract != null,
            LandlordId = activeContract?.LandlordId ?? roomInfo?.LandlordId ?? 0,
            ContractId = activeContract?.Id ?? request.ContractId ?? request.RoomId,
            RoomId = request.RoomId,
            RoomCode = !string.IsNullOrWhiteSpace(request.RoomCode)
                ? request.RoomCode.Trim()
                : (!string.IsNullOrWhiteSpace(activeContract?.RoomCode)
                    ? activeContract.RoomCode
                    : (!string.IsNullOrWhiteSpace(roomInfo?.RoomCode) ? roomInfo.RoomCode : fallbackRoomCode)),
            TenantName = !string.IsNullOrWhiteSpace(request.TenantName)
                ? request.TenantName.Trim()
                : (!string.IsNullOrWhiteSpace(activeContract?.Tenant?.FullName) ? activeContract.Tenant.FullName : $"Khách phòng {fallbackRoomCode}"),
            TenantUserId = activeContract?.Tenant?.UserId ?? request.TenantUserId,
            TenantEmail = activeContract?.Tenant?.Email,
            MonthlyRent = request.MonthlyRent
                ?? activeContract?.MonthlyRent
                ?? roomInfo?.BasePrice
                ?? 2500000m,
            ElectricityUnitPrice = request.ElectricityUnitPrice ?? 3500m,
            WaterUnitPrice = request.WaterUnitPrice ?? 15000m
        };
    }

    public async Task<(bool Reachable, List<UnbilledMaintenanceChargeDto> Items)> GetUnbilledMaintenanceChargesAsync(long contractId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("CommerceService");
            using var res = await client.GetAsync($"/api/commerce/maintenance-tickets/unbilled-charges?contractId={contractId}");
            if (!res.IsSuccessStatusCode)
                return (false, new());

            var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<List<UnbilledMaintenanceChargeDto>>>();
            if (wrapper is { Success: true, Data: not null })
                return (true, wrapper.Data.Where(x => x.TenantCharge > 0).ToList());
        }
        catch { }

        return (false, new());
    }

    public async Task<bool> MarkMaintenanceTicketBilledAsync(long ticketId, long invoiceId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("CommerceService");
            using var res = await client.PatchAsJsonAsync(
                $"/api/commerce/maintenance-tickets/{ticketId}/mark-billed",
                new { invoiceId });
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string?> GetTenantEmailByContractAsync(long contractId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("ContractService");
            using var res = await client.GetAsync($"/api/contracts/{contractId}");
            if (!res.IsSuccessStatusCode) return null;
            var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<ExternalContractDto>>();
            return wrapper?.Data?.Tenant?.Email;
        }
        catch
        {
            return null;
        }
    }
}