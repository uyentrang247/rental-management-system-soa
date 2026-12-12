using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public interface ITenantScopeResolver
{
    Task<TenantScope> ResolveAsync(long tenantUserId, string? bearerToken, long? requestedContractId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gọi contract-service (chuyển tiếp JWT của khách thuê) để xác định chính xác LandlordId và BranchId
/// mà khách đang thuê. Đảm bảo phân quyền tài liệu (Multi-Landlord / Multi-Branch) ngay ở tầng Retrieval.
/// </summary>
public class TenantScopeResolver(IHttpClientFactory httpClientFactory, ILogger<TenantScopeResolver> logger)
    : ITenantScopeResolver
{
    public async Task<TenantScope> ResolveAsync(
        long tenantUserId,
        string? bearerToken,
        long? requestedContractId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
            return new TenantScope(tenantUserId, null, null, null);

        try
        {
            var client = httpClientFactory.CreateClient("ContractService");
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/contracts?status=ACTIVE");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

            using var resp = await client.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new TenantScope(tenantUserId, null, null, null);

            var body = await resp.Content.ReadFromJsonAsync<ContractListEnvelope>(cancellationToken: cancellationToken);
            var contracts = body?.Data;
            if (contracts is null || contracts.Count == 0)
                return new TenantScope(tenantUserId, null, null, null);

            var selected = requestedContractId.HasValue
                ? contracts.FirstOrDefault(c => c.Id == requestedContractId.Value) ?? contracts[0]
                : contracts[0];

            return new TenantScope(tenantUserId, selected.LandlordId, selected.BranchId, selected.Id, selected.RoomCode, selected.ContractCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể lấy thông tin hợp đồng từ Contract Service; chỉ dùng tài liệu công khai.");
            return new TenantScope(tenantUserId, null, null, null);
        }
    }

    private sealed class ContractListEnvelope
    {
        [JsonPropertyName("data")]
        public List<ContractSummaryDto>? Data { get; set; }
    }

    private sealed class ContractSummaryDto
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }
        [JsonPropertyName("landlordId")]
        public long LandlordId { get; set; }
        [JsonPropertyName("branchId")]
        public long? BranchId { get; set; }
        [JsonPropertyName("roomCode")]
        public string? RoomCode { get; set; }
        [JsonPropertyName("contractCode")]
        public string? ContractCode { get; set; }
    }
}
