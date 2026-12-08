using System.Net.Http.Headers;
using System.Text.Json;

namespace RentalManagement.Services.Auth.Services;

public class TenantOwnershipClient(HttpClient client, IHttpContextAccessor context)
{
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
