using System.Text.Json;

namespace RentalManagement.Services.Billing.Services;

public class BillingRoomAccess(IHttpContextAccessor context, IHttpClientFactory clients)
{
    private Task<HashSet<long>?>? lookup;
    public Task<HashSet<long>?> RoomIdsAsync() => lookup ??= LoadAsync();

    private async Task<HashSet<long>?> LoadAsync()
    {
        if (context.HttpContext?.User.IsInRole("LANDLORD") != true) return null;
        try
        {
            using var response = await clients.CreateClient("RoomService").GetAsync("/api/rooms");
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (!json.GetProperty("success").GetBoolean()) return [];
            return json.GetProperty("data").GetProperty("rooms").EnumerateArray()
                .Select(room => room.GetProperty("id").GetInt64()).ToHashSet();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        {
            return [];
        }
    }
}
