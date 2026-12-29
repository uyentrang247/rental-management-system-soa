using System.Net.Http.Headers;
using System.Text.Json;

namespace RentalManagement.Services.Auth.Services;

public class TenantOwnershipClient(HttpClient client, IHttpContextAccessor context, IConfiguration? configuration, IHttpClientFactory? httpClientFactory)
{
    public virtual async Task<bool?> HasLandlordDataAsync(long landlordId)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header.Scheme != "Bearer") return null;
        try
        {
            using var contractRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/contracts?landlordId={landlordId}");
            contractRequest.Headers.Authorization = header;
            using var contracts = await client.SendAsync(contractRequest);
            if (!contracts.IsSuccessStatusCode) return null;
            var contractsJson = await contracts.Content.ReadFromJsonAsync<JsonElement>();
            if (!contractsJson.GetProperty("success").GetBoolean()) return null;
            if (contractsJson.GetProperty("data").GetArrayLength() > 0) return true;

            if (httpClientFactory is null) return null;
            using var roomClient = httpClientFactory.CreateClient();
            using var branchRequest = new HttpRequestMessage(HttpMethod.Get,
                (configuration?["ServiceUrls:RoomService"] ?? "http://localhost:5002").TrimEnd('/') + "/api/branches");
            branchRequest.Headers.Authorization = header;
            using var branches = await roomClient.SendAsync(branchRequest);
            if (!branches.IsSuccessStatusCode) return null;
            var branchesJson = await branches.Content.ReadFromJsonAsync<JsonElement>();
            if (!branchesJson.GetProperty("success").GetBoolean()) return null;
            return branchesJson.GetProperty("data").EnumerateArray().Any(branch =>
                branch.GetProperty("landlordId").GetInt64() == landlordId);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        {
            return null;
        }
    }

    public virtual async Task<bool?> HasBlockingContractsAsync(long tenantUserId)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header.Scheme != "Bearer") return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/contracts?tenantUserId={tenantUserId}");
        request.Headers.Authorization = header;
        try
        {
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (!json.GetProperty("success").GetBoolean()) return null;
            return json.GetProperty("data").EnumerateArray().Any(contract =>
                contract.GetProperty("status").GetString() is not ("CANCELLED" or "ENDED" or "TERMINATED"));
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        {
            return null;
        }
    }

    public virtual async Task<bool> CanManageAsync(long landlordId, long tenantUserId)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header.Scheme != "Bearer") return false;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/contracts?tenantUserId={tenantUserId}");
        request.Headers.Authorization = header;
        try
        {
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) return false;
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            return json.GetProperty("success").GetBoolean() && json.GetProperty("data").EnumerateArray().Any(contract =>
                contract.GetProperty("landlordId").GetInt64() == landlordId &&
                contract.GetProperty("tenant").GetProperty("userId").GetInt64() == tenantUserId &&
                contract.GetProperty("status").GetString() is "ACTIVE" or "TERMINATING" or "ACTIVATING");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        {
            return false;
        }
    }
}
