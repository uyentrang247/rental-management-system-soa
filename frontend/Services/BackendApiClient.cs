using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace RentalManagement.Frontend.Services;

/// <summary>
/// API Gateway Client cho Frontend gọi các Microservices theo kiến trúc SOA.
/// Tự động định tuyến (Smart Routing) theo tiền tố endpoint sang đúng Service Port.
/// </summary>
public class BackendApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _configuration;

    public BackendApiClient(
        HttpClient httpClient,
        IHttpContextAccessor httpContextAccessor,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _httpContextAccessor = httpContextAccessor;
        _configuration = configuration;
    }

    public string GetServiceBaseUrl(string endpoint)
    {
        var lower = endpoint.ToLowerInvariant();

        if (lower.StartsWith("/api/auth") || lower.StartsWith("/api/users"))
        {
            return _configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001";
        }
        if (lower.StartsWith("/api/rooms") || lower.StartsWith("/api/branches") || lower.StartsWith("/api/room-types"))
        {
            return _configuration["ServiceUrls:RoomService"] ?? "http://localhost:5002";
        }
        if (lower.StartsWith("/api/contracts") || lower.StartsWith("/api/tenants") || lower.StartsWith("/api/soa/"))
        {
            return _configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003";
        }
        if (lower.StartsWith("/api/billing") || lower.StartsWith("/api/invoices") || lower.StartsWith("/api/readings") || lower.StartsWith("/api/payments"))
        {
            return _configuration["ServiceUrls:BillingService"] ?? "http://localhost:5004";
        }
        if (lower.StartsWith("/api/commerce") || lower.StartsWith("/api/services") || lower.StartsWith("/api/settlements"))
        {
            return _configuration["ServiceUrls:CommerceService"] ?? "http://localhost:5005";
        }

        if (lower.StartsWith("/api/rag/"))
        {
            return _configuration["ServiceUrls:RagService"] ?? "http://localhost:5006";
        }

        return _configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001";
    }

    private string BuildFullUrl(string endpoint)
    {
        var baseUrl = GetServiceBaseUrl(endpoint).TrimEnd('/');
        var path = endpoint.StartsWith("/") ? endpoint : "/" + endpoint;
        return baseUrl + path;
    }

    private void AttachJwtToken()
    {
        var token = _httpContextAccessor.HttpContext?.Session?.GetString("AccessToken");
        if (!string.IsNullOrEmpty(token))
        {
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else
        {
            _httpClient.DefaultRequestHeaders.Authorization = null;
        }
    }

    public async Task<HttpResponseMessage> GetAsync(string endpoint)
    {
        AttachJwtToken();
        return await _httpClient.GetAsync(BuildFullUrl(endpoint));
    }

    public async Task<T?> GetFromJsonAsync<T>(string endpoint)
    {
        AttachJwtToken();
        return await _httpClient.GetFromJsonAsync<T>(BuildFullUrl(endpoint));
    }

    public async Task<HttpResponseMessage> PostAsync<T>(string endpoint, T data, CancellationToken cancellationToken = default)
    {
        AttachJwtToken();
        return await _httpClient.PostAsJsonAsync(BuildFullUrl(endpoint), data, cancellationToken);
    }

    public async Task<HttpResponseMessage> PostMultipartAsync(string endpoint, MultipartFormDataContent content, CancellationToken cancellationToken = default)
    {
        AttachJwtToken();
        return await _httpClient.PostAsync(BuildFullUrl(endpoint), content, cancellationToken);
    }

    public async Task<HttpResponseMessage> PutAsync<T>(string endpoint, T data)
    {
        AttachJwtToken();
        return await _httpClient.PutAsJsonAsync(BuildFullUrl(endpoint), data);
    }

    public async Task<HttpResponseMessage> PatchAsync<T>(string endpoint, T data)
    {
        AttachJwtToken();
        return await _httpClient.PatchAsJsonAsync(BuildFullUrl(endpoint), data);
    }

    public async Task<HttpResponseMessage> DeleteAsync(string endpoint)
    {
        AttachJwtToken();
        return await _httpClient.DeleteAsync(BuildFullUrl(endpoint));
    }
}
