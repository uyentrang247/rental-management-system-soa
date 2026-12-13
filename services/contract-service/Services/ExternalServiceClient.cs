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
    Task<bool> UpdateRoomStatusAsync(long roomId, string status, long contractId);
    Task<ProvisionTenantResponse?> ProvisionTenantAccountAsync(ProvisionTenantRequest req);
    Task<bool> DeactivateTenantAccountAsync(long userId);
    Task<bool> ReactivateTenantAccountAsync(long userId);
    Task<long?> FindTenantAccountAsync(string phoneNumber);
    Task<bool> HasUnpaidInvoicesAsync(long roomId);
    Task<bool> IsFinalPeriodSettledAsync(long contractId, long roomId, TerminateContractDto request);
}

public class ExternalServiceClient : IExternalServiceClient
{
    public async Task<long?> FindTenantAccountAsync(string phoneNumber)
    {
        // Recovery is Admin-only. Resolve the provision result without creating
        // another account or blindly considering an unlinked account rolled back.
        try
        {
            using var response = await _httpClientFactory.CreateClient("AuthService").GetAsync("/api/auth/users");
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (!json.GetProperty("success").GetBoolean()) return null;
            var matches = json.GetProperty("data").EnumerateArray().Where(u =>
                u.GetProperty("role").GetString() == "TENANT" && u.GetProperty("phone").GetString() == phoneNumber.Trim())
                .Select(u => u.GetProperty("id").GetInt64()).Where(id => id > 0).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        { return null; }
    }
    public async Task<bool> ReactivateTenantAccountAsync(long userId)
    {
        try
        {
            using var response = await _httpClientFactory.CreateClient("AuthService")
                .PatchAsJsonAsync($"/api/auth/users/{userId}/status", new { isActive = true });
            EnsureKnown(response, "Auth");
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { throw new UnknownRemoteOutcomeException("Auth", error); }
    }
    public async Task<bool> IsFinalPeriodSettledAsync(long contractId, long roomId, TerminateContractDto request)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("BillingService");
            var month = request.ActualEndDate.Month;
            var year = request.ActualEndDate.Year;
            using var invoiceResponse = await client.GetAsync($"/api/invoices?month={month}&year={year}");
            if (!invoiceResponse.IsSuccessStatusCode) return false;
            var invoices = await invoiceResponse.Content.ReadFromJsonAsync<JsonElement>();
            if (!invoices.GetProperty("success").GetBoolean()) return false;
            var paid = invoices.GetProperty("data").EnumerateArray().Any(invoice =>
                invoice.GetProperty("contractId").GetInt64() == contractId &&
                invoice.GetProperty("roomId").GetInt64() == roomId &&
                invoice.GetProperty("billingMonth").GetInt32() == month &&
                invoice.GetProperty("billingYear").GetInt32() == year &&
                invoice.GetProperty("status").GetString() == "PAID" &&
                invoice.GetProperty("paidAmount").GetDecimal() >= invoice.GetProperty("totalAmount").GetDecimal());
            if (!paid) return false;
            using var meterResponse = await client.GetAsync($"/api/meter-readings/room/{roomId}");
            if (!meterResponse.IsSuccessStatusCode) return false;
            var meters = await meterResponse.Content.ReadFromJsonAsync<JsonElement>();
            return meters.GetProperty("success").GetBoolean() && meters.GetProperty("data").EnumerateArray().Any(meter =>
                meter.GetProperty("roomId").GetInt64() == roomId &&
                meter.GetProperty("billingMonth").GetInt32() == month &&
                meter.GetProperty("billingYear").GetInt32() == year &&
                meter.GetProperty("electricityNew").GetInt32() == request.FinalElectricReading &&
                meter.GetProperty("waterNew").GetInt32() == request.FinalWaterReading);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        {
            return false;
        }
    }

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
            if (!res.IsSuccessStatusCode) return (false, 0, string.Empty);

            var json = await res.Content.ReadFromJsonAsync<JsonElement>();
            if (json.TryGetProperty("data", out var data))
            {
                var status = data.GetProperty("status").GetString() ?? "AVAILABLE";
                var max = data.TryGetProperty("maxOccupants", out var m) ? m.GetInt32() : 4;
                var code = data.TryGetProperty("roomCode", out var c) ? c.GetString() ?? $"P.{roomId}" : $"P.{roomId}";
                return (status == "AVAILABLE", max, code);
            }
        }
        catch { /* Không cho lập hợp đồng khi chưa xác minh được phòng và quyền truy cập. */ }
        return (false, 0, string.Empty);
    }

    public async Task<bool> UpdateRoomStatusAsync(long roomId, string status, long contractId)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/rooms/{roomId}/status")
            {
                Content = JsonContent.Create(new { status, activeContractId = contractId, releaseActiveContract = status == "AVAILABLE" })
            };
            using var response = await _httpClientFactory.CreateClient("RoomService").SendAsync(request);
            EnsureKnown(response, "Room");
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        { throw new UnknownRemoteOutcomeException("Room", error); }
    }

    public async Task<ProvisionTenantResponse?> ProvisionTenantAccountAsync(ProvisionTenantRequest req)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("AuthService");
            using var res = await client.PostAsJsonAsync("/api/auth/provision-tenant", new
            {
                req.FullName, phone = req.PhoneNumber, req.Email
            });
            EnsureKnown(res, "Auth");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<JsonElement>();
                if (wrapper.GetProperty("success").GetBoolean())
                {
                    var data = wrapper.GetProperty("data");
                    var user = data.GetProperty("user");
                    var id = user.GetProperty("id").GetInt64();
                    if (id > 0) return new ProvisionTenantResponse
                    {
                        UserId = id, Username = user.GetProperty("username").GetString() ?? string.Empty,
                        TemporaryPassword = data.TryGetProperty("initialPassword", out var password)
                            ? password.GetString() ?? string.Empty : string.Empty
                    };
                    throw new UnknownRemoteOutcomeException("Auth");
                }
            }
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        { throw new UnknownRemoteOutcomeException("Auth", error); }

        return null;
    }

    public async Task<bool> DeactivateTenantAccountAsync(long userId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("AuthService");
            using var res = await client.PatchAsJsonAsync($"/api/auth/users/{userId}/status", new { isActive = false });
            EnsureKnown(res, "Auth");
            return res.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        { throw new UnknownRemoteOutcomeException("Auth", error); }
    }

    public async Task<bool> HasUnpaidInvoicesAsync(long roomId)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("BillingService");
            var res = await client.GetAsync("/api/invoices");
            if (res.IsSuccessStatusCode)
            {
                var wrapper = await res.Content.ReadFromJsonAsync<JsonElement>();
                if (!wrapper.TryGetProperty("success", out var success) || !success.GetBoolean() ||
                    !wrapper.TryGetProperty("data", out var invoices) || invoices.ValueKind != JsonValueKind.Array)
                    return true;
                return invoices.EnumerateArray().Any(invoice =>
                    invoice.GetProperty("roomId").GetInt64() == roomId &&
                    invoice.GetProperty("status").GetString() != "PAID");
            }
        }
        catch { }
        return true;
    }
    private static void EnsureKnown(HttpResponseMessage response, string service)
    {
        if ((int)response.StatusCode >= 500 || response.StatusCode == System.Net.HttpStatusCode.RequestTimeout)
            throw new UnknownRemoteOutcomeException(service);
    }

}
