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
    public long ContractId { get; set; }
    public long RoomId { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public long? TenantUserId { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal ElectricityUnitPrice { get; set; }
    public decimal WaterUnitPrice { get; set; }
}

internal class ExternalContractDto
{
    public long Id { get; set; }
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
}

internal class ExternalRoomDto
{
    public long Id { get; set; }
    public string RoomCode { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
}

public interface IExternalServiceClient
{
    Task<RoomContractSnapshot> GetRoomContractSnapshotAsync(GenerateInvoiceRequest request, string fallbackRoomCode);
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
            using var reqMsg = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{request.RoomId}");
            var res = await roomClient.SendAsync(reqMsg);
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
            TenantUserId = request.TenantUserId ?? activeContract?.Tenant?.UserId,
            MonthlyRent = request.MonthlyRent
                ?? activeContract?.MonthlyRent
                ?? roomInfo?.BasePrice
                ?? 2500000m,
            ElectricityUnitPrice = request.ElectricityUnitPrice ?? 3500m,
            WaterUnitPrice = request.WaterUnitPrice ?? 15000m
        };
    }
}
