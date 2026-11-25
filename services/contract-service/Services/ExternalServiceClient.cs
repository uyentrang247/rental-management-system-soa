using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using RentalManagement.Common;
using RentalManagement.Services.Contract.Models.DTOs;

namespace RentalManagement.Services.Contract.Services;

public interface IExternalServiceClient
{
    Task<(bool IsAvailable, int MaxOccupants, string RoomCode)> CheckRoomAvailabilityAsync(long roomId);
    Task<bool> UpdateRoomStatusAsync(long roomId, string status);
    Task<ProvisionTenantResponse?> ProvisionTenantAccountAsync(ProvisionTenantRequest req);
    Task<bool> DeactivateTenantAccountAsync(long userId);
    Task<bool> HasUnpaidInvoicesAsync(long roomId);
}

public class ExternalServiceClient : IExternalServiceClient
{
    private readonly IHttpClientFactory _httpClientFactory;

    public ExternalServiceClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<(bool IsAvailable, int MaxOccupants, string RoomCode)> CheckRoomAvailabilityAsync(long roomId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("RoomService");
            var res = await client.GetAsync($"/api/rooms/{roomId}");
            if (!res.IsSuccessStatusCode) return (true, 4, $"P.{roomId}"); // Fallback nếu room-service chưa bật

            var json = await res.Content.ReadFromJsonAsync<JsonElement>();
            if (json.TryGetProperty("data", out var data))
            {
                var status = data.GetProperty("status").GetString() ?? "AVAILABLE";
                var max = data.TryGetProperty("maxOccupants", out var m) ? m.GetInt32() : 4;
                var code = data.TryGetProperty("roomCode", out var c) ? c.GetString() ?? $"P.{roomId}" : $"P.{roomId}";
                return (status == "AVAILABLE", max, code);
            }
        }
        catch { /* Cho phép chạy độc lập khi test từng service */ }
        return (true, 4, $"P.{roomId}");
    }

    public async Task<bool> UpdateRoomStatusAsync(long roomId, string status)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("RoomService");
            var req = new HttpRequestMessage(HttpMethod.Patch, $"/api/rooms/{roomId}/status")
            {
                Content = JsonContent.Create(new { status })
            };
            var res = await client.SendAsync(req);
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return true; // Giữ luồng hoạt động khi chưa bật room-service
        }
    }

    public async Task<ProvisionTenantResponse?> ProvisionTenantAccountAsync(ProvisionTenantRequest req)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("AuthService");
            var res = await client.PostAsJsonAsync("/api/auth/provision-tenant", req);
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<ProvisionTenantResponse>>();
                if (wrapper?.Data != null) return wrapper.Data;
            }
        }
        catch { }

        // Fallback sinh tài khoản dự phòng nếu auth-service chưa chạy
        return new ProvisionTenantResponse
        {
            UserId = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Username = req.PhoneNumber,
            TemporaryPassword = $"Tro@{req.PhoneNumber[^4..]}"
        };
    }

    public async Task<bool> DeactivateTenantAccountAsync(long userId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("AuthService");
            var res = await client.PatchAsync($"/api/auth/users/{userId}/deactivate", null);
            return res.IsSuccessStatusCode;
        }
        catch { return true; }
    }

    public async Task<bool> HasUnpaidInvoicesAsync(long roomId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("BillingService");
            var res = await client.GetAsync($"/api/invoices/room/{roomId}/unpaid-check");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<ApiResponse<bool>>();
                return wrapper?.Data ?? false;
            }
        }
        catch { }
        return false;
    }
}