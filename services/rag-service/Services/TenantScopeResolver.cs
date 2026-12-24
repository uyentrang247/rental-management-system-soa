using System.Net;
using System.Text.Json;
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
        TenantScope Empty(ScopeResolution resolution) => new(tenantUserId, null, null, null, Resolution: resolution);
        if (string.IsNullOrWhiteSpace(bearerToken)) return Empty(ScopeResolution.Unauthorized);

        try
        {
            var client = httpClientFactory.CreateClient("ContractService");
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/contracts?status=ACTIVE");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

            using var resp = await client.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode) return Empty(resp.StatusCode switch
            {
                HttpStatusCode.Unauthorized => ScopeResolution.Unauthorized,
                HttpStatusCode.Forbidden => ScopeResolution.Forbidden,
                _ => ScopeResolution.Unavailable
            });

            var body = await resp.Content.ReadFromJsonAsync<ContractListEnvelope>(cancellationToken: cancellationToken);
            var contracts = body?.Data;
            if (body?.Success != true || contracts is null || contracts.Any(c => c.Id <= 0 || c.LandlordId <= 0)
                || contracts.Select(c => c.Id).Distinct().Count() != contracts.Count)
                return Empty(ScopeResolution.Unavailable);
            if (requestedContractId.HasValue && !contracts.Any(c => c.Id == requestedContractId.Value))
                return Empty(ScopeResolution.ContractNotFound);
            if (contracts.Count == 0) return Empty(ScopeResolution.NoActiveContract);
            if (!requestedContractId.HasValue && contracts.Count > 1) return Empty(ScopeResolution.Ambiguous);
            var selected = requestedContractId.HasValue ? contracts.Single(c => c.Id == requestedContractId.Value) : contracts[0];

            return new TenantScope(
                tenantUserId,
                selected.LandlordId,
                selected.BranchId > 0 ? selected.BranchId : null,
                selected.Id,
                selected.RoomCode,
                selected.ContractCode,
                ScopeResolution.Resolved,
                selected.StartDate,
                selected.EndDate);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Không thể xác minh hợp đồng từ Contract Service ({ErrorType}).", ex.GetType().Name);
            return Empty(ScopeResolution.Unavailable);
        }
    }

    private sealed class ContractListEnvelope
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }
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
        [JsonPropertyName("startDate")]
        public DateTime? StartDate { get; set; }
        [JsonPropertyName("endDate")]
        public DateTime? EndDate { get; set; }
    }
}
