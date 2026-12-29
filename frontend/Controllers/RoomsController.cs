using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class RoomsController : Controller
{
    private readonly BackendApiClient _apiClient;
    private readonly IHttpClientFactory? _httpClientFactory;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public RoomsController(BackendApiClient apiClient, IHttpClientFactory? httpClientFactory = null)
    {
        _apiClient = apiClient;
        _httpClientFactory = httpClientFactory;
    }

    [HttpGet("/Rooms/Map")]
    public IActionResult Map()
    {
        ViewData["Title"] = "Bản Đồ Tìm Kiếm Phòng Trọ Theo Vị Trí";
        return View();
    }

    [HttpGet("/Rooms/MapBranches")]
    public async Task<IActionResult> MapBranches()
    {
        return await ProxyResponseAsync(() => _apiClient.GetAsync("/api/branches/map"));
    }

    [HttpGet("/Rooms/NearbyBranches")]
    public async Task<IActionResult> NearbyBranches(
        [FromQuery] double lat,
        [FromQuery] double lng,
        [FromQuery] double radiusKm = 3)
    {
        var latStr = lat.ToString(CultureInfo.InvariantCulture);
        var lngStr = lng.ToString(CultureInfo.InvariantCulture);
        var radStr = radiusKm.ToString(CultureInfo.InvariantCulture);
        return await ProxyResponseAsync(() => _apiClient.GetAsync($"/api/branches/nearby?lat={latStr}&lng={lngStr}&radiusKm={radStr}"));
    }

    [HttpGet("/Rooms/Geocode")]
    public async Task<IActionResult> Geocode([FromQuery] string? q)
    {
        var query = q?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return BadRequest(new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 400,
                Message = "Vui lòng nhập tên địa điểm hoặc địa chỉ cần tìm."
            });
        }

        // Hỗ trợ nhập trực tiếp tọa độ dạng "lat, lng"
        if (TryParseCoordinates(query, out var directLat, out var directLng))
        {
            var directResult = new[]
            {
                new
                {
                    displayName = $"Tọa độ ({directLat.ToString("F5", CultureInfo.InvariantCulture)}, {directLng.ToString("F5", CultureInfo.InvariantCulture)})",
                    shortName = "Tọa độ đã nhập",
                    lat = directLat,
                    lng = directLng,
                    type = "coordinates"
                }
            };
            return Ok(new ApiResponseDto<object>
            {
                Success = true,
                StatusCode = 200,
                Message = "Đã xác định tọa độ.",
                Data = directResult
            });
        }

        if (_httpClientFactory == null)
        {
            return StatusCode(503, new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 503,
                Message = "Dịch vụ định vị địa điểm chưa sẵn sàng."
            });
        }

        try
        {
            var encodedQuery = Uri.EscapeDataString(query);
            var results = new List<object>();

            try
            {
                var nominatimClient = _httpClientFactory.CreateClient("Geocoding");
                results = await FetchNominatimResultsAsync(
                    nominatimClient,
                    $"search?format=jsonv2&addressdetails=1&limit=6&countrycodes=vn&accept-language=vi&q={encodedQuery}");

                if (results.Count == 0)
                {
                    results = await FetchNominatimResultsAsync(
                        nominatimClient,
                        $"search?format=jsonv2&addressdetails=1&limit=6&accept-language=vi&q={encodedQuery}");
                }
            }
            catch (Exception)
            {
                // Chuyển sang fallback Photon bên dưới
            }

            if (results.Count == 0)
            {
                var photonClient = _httpClientFactory.CreateClient("PhotonGeocoding");
                results = await FetchPhotonResultsAsync(photonClient, $"api/?q={encodedQuery}&limit=6");
            }

            return Ok(new ApiResponseDto<object>
            {
                Success = true,
                StatusCode = 200,
                Message = results.Count > 0 ? $"Tìm thấy {results.Count} địa điểm phù hợp." : "Không tìm thấy địa điểm phù hợp.",
                Data = results
            });
        }
        catch (Exception)
        {
            return StatusCode(503, new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 503,
                Message = "Không thể kết nối dịch vụ bản đồ để xác định tọa độ địa điểm. Vui lòng thử lại sau."
            });
        }
    }

    [HttpGet("/Rooms/ReverseGeocode")]
    public async Task<IActionResult> ReverseGeocode(
        [FromQuery] double lat,
        [FromQuery] double lng,
        [FromQuery] string? source = null)
    {
        if (lat < -90 || lat > 90 || lng < -180 || lng > 180)
        {
            return BadRequest(new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 400,
                Message = "Tọa độ GPS không hợp lệ."
            });
        }

        var isGps = string.Equals(source, "gps", StringComparison.OrdinalIgnoreCase);
        var fallbackShortName = isGps ? "Vị trí của tôi" : "Vị trí đã chọn";
        var fallbackName = $"{fallbackShortName} ({lat.ToString("F5", CultureInfo.InvariantCulture)}, {lng.ToString("F5", CultureInfo.InvariantCulture)})";

        if (_httpClientFactory == null)
        {
            return Ok(new ApiResponseDto<object>
            {
                Success = true,
                StatusCode = 200,
                Data = new { displayName = fallbackName, shortName = fallbackShortName, lat, lng, resolved = false, provider = "fallback" }
            });
        }

        var latStr = lat.ToString(CultureInfo.InvariantCulture);
        var lngStr = lng.ToString(CultureInfo.InvariantCulture);

        // 1. Ưu tiên Nominatim reverse geocoding (chi tiết số nhà / tên đường / phường / quận)
        try
        {
            var client = _httpClientFactory.CreateClient("Geocoding");
            using var resp = await client.GetAsync($"reverse?format=jsonv2&addressdetails=1&zoom=18&lat={latStr}&lon={lngStr}&accept-language=vi");
            if (resp.IsSuccessStatusCode)
            {
                var content = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(content);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("display_name", out var displayProp))
                {
                    var displayName = displayProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(displayName))
                    {
                        var shortName = ExtractNominatimShortName(doc.RootElement, displayName);
                        return Ok(new ApiResponseDto<object>
                        {
                            Success = true,
                            StatusCode = 200,
                            Message = "Đã xác định địa chỉ từ bản đồ.",
                            Data = new { displayName, shortName, lat, lng, resolved = true, provider = "nominatim" }
                        });
                    }
                }
            }
        }
        catch (Exception)
        {
            // Chuyển sang fallback Photon bên dưới
        }

        // 2. Fallback sang Photon reverse geocoding khi Nominatim bị giới hạn hoặc lỗi kết nối
        try
        {
            var photonClient = _httpClientFactory.CreateClient("PhotonGeocoding");
            var photonItems = await FetchPhotonReverseAsync(photonClient, $"reverse?lat={latStr}&lon={lngStr}");
            if (photonItems != null)
            {
                return Ok(new ApiResponseDto<object>
                {
                    Success = true,
                    StatusCode = 200,
                    Message = "Đã xác định địa chỉ từ bản đồ.",
                    Data = new
                    {
                        displayName = photonItems.Value.DisplayName,
                        shortName = photonItems.Value.ShortName,
                        lat,
                        lng,
                        resolved = true,
                        provider = "photon"
                    }
                });
            }
        }
        catch (Exception)
        {
            // Fallback sang tọa độ khi dịch vụ reverse geocoding không khả dụng
        }

        return Ok(new ApiResponseDto<object>
        {
            Success = true,
            StatusCode = 200,
            Message = "Không thể phân giải tên đường, sử dụng tọa độ đã chọn.",
            Data = new { displayName = fallbackName, shortName = fallbackShortName, lat, lng, resolved = false, provider = "fallback" }
        });
    }

    private static string ExtractNominatimShortName(JsonElement root, string displayName)
    {
        if (root.TryGetProperty("name", out var nameProp))
        {
            var name = nameProp.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        if (root.TryGetProperty("address", out var addr) && addr.ValueKind == JsonValueKind.Object)
        {
            var houseNumber = addr.TryGetProperty("house_number", out var hn) ? hn.GetString()?.Trim() : null;
            var road = addr.TryGetProperty("road", out var rd) ? rd.GetString()?.Trim() : null;
            if (!string.IsNullOrWhiteSpace(road))
            {
                return !string.IsNullOrWhiteSpace(houseNumber) ? $"{houseNumber} {road}" : road;
            }
        }

        return displayName.Split(',').FirstOrDefault()?.Trim() ?? displayName;
    }

    private static async Task<(string DisplayName, string ShortName)?> FetchPhotonReverseAsync(HttpClient client, string relativeUrl)
    {
        using var resp = await client.GetAsync(relativeUrl);
        if (!resp.IsSuccessStatusCode) return null;

        var content = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        if (!doc.RootElement.TryGetProperty("features", out var features) ||
            features.ValueKind != JsonValueKind.Array ||
            features.GetArrayLength() == 0)
        {
            return null;
        }

        var feature = features[0];
        if (!feature.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var parts = new List<string>();
        var shortName = string.Empty;

        if (props.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
        {
            shortName = n.GetString()!.Trim();
            parts.Add(shortName);
        }

        var houseNumber = props.TryGetProperty("housenumber", out var hn) ? hn.GetString()?.Trim() : null;
        var street = props.TryGetProperty("street", out var st) ? st.GetString()?.Trim() : null;
        if (!string.IsNullOrWhiteSpace(street))
        {
            var streetPart = !string.IsNullOrWhiteSpace(houseNumber) ? $"{houseNumber} {street}" : street;
            if (!parts.Contains(streetPart, StringComparer.OrdinalIgnoreCase))
            {
                parts.Add(streetPart);
            }
            if (string.IsNullOrWhiteSpace(shortName))
            {
                shortName = streetPart;
            }
        }

        foreach (var field in new[] { "district", "locality", "city", "county", "state", "country" })
        {
            if (props.TryGetProperty(field, out var p) && !string.IsNullOrWhiteSpace(p.GetString()))
            {
                var val = p.GetString()!.Trim();
                if (!parts.Contains(val, StringComparer.OrdinalIgnoreCase))
                {
                    parts.Add(val);
                }
            }
        }

        if (parts.Count == 0) return null;
        var displayName = string.Join(", ", parts);
        if (string.IsNullOrWhiteSpace(shortName))
        {
            shortName = parts[0];
        }

        return (displayName, shortName);
    }

    private static bool TryParseCoordinates(string input, out double lat, out double lng)
    {
        lat = 0;
        lng = 0;
        var parts = input.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lng)) return false;
        return lat is >= -90 and <= 90 && lng is >= -180 and <= 180;
    }

    private static async Task<List<object>> FetchNominatimResultsAsync(HttpClient client, string relativeUrl)
    {
        var items = new List<object>();
        using var resp = await client.GetAsync(relativeUrl);
        if (!resp.IsSuccessStatusCode) return items;

        var content = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return items;

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            var latStr = element.TryGetProperty("lat", out var latProp) ? latProp.GetString() : null;
            var lonStr = element.TryGetProperty("lon", out var lonProp) ? lonProp.GetString() : null;
            if (!double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng))
            {
                continue;
            }

            var displayName = element.TryGetProperty("display_name", out var dispProp)
                ? dispProp.GetString() ?? string.Empty
                : string.Empty;
            var name = element.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            var shortName = !string.IsNullOrWhiteSpace(name)
                ? name
                : displayName.Split(',').FirstOrDefault()?.Trim() ?? displayName;
            var type = element.TryGetProperty("type", out var typeProp) ? typeProp.GetString() ?? string.Empty : string.Empty;

            items.Add(new
            {
                displayName,
                shortName,
                lat,
                lng,
                type
            });
        }

        return items;
    }

    private static async Task<List<object>> FetchPhotonResultsAsync(HttpClient client, string relativeUrl)
    {
        var items = new List<object>();
        using var resp = await client.GetAsync(relativeUrl);
        if (!resp.IsSuccessStatusCode) return items;

        var content = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            return items;
        }

        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("geometry", out var geom) ||
                !geom.TryGetProperty("coordinates", out var coords) ||
                coords.ValueKind != JsonValueKind.Array ||
                coords.GetArrayLength() < 2)
            {
                continue;
            }

            var lng = coords[0].GetDouble();
            var lat = coords[1].GetDouble();

            var parts = new List<string>();
            var shortName = string.Empty;
            var type = string.Empty;
            if (feature.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
            {
                if (props.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
                {
                    shortName = n.GetString()!;
                    parts.Add(shortName);
                }
                foreach (var field in new[] { "street", "district", "city", "county", "state", "country" })
                {
                    if (props.TryGetProperty(field, out var p) && !string.IsNullOrWhiteSpace(p.GetString()))
                    {
                        var val = p.GetString()!;
                        if (!parts.Contains(val, StringComparer.OrdinalIgnoreCase))
                        {
                            parts.Add(val);
                        }
                    }
                }
                if (props.TryGetProperty("osm_value", out var t) && !string.IsNullOrWhiteSpace(t.GetString()))
                {
                    type = t.GetString()!;
                }
            }

            var displayName = parts.Count > 0
                ? string.Join(", ", parts)
                : $"({lat.ToString("F5", CultureInfo.InvariantCulture)}, {lng.ToString("F5", CultureInfo.InvariantCulture)})";
            if (string.IsNullOrWhiteSpace(shortName))
            {
                shortName = parts.FirstOrDefault() ?? displayName;
            }

            items.Add(new
            {
                displayName,
                shortName,
                lat,
                lng,
                type
            });
        }

        return items;
    }

    [HttpPost("/Rooms/Reserve/{roomId:long}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Reserve(long roomId, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PostAsync($"/api/rooms/{roomId}/reserve", payload));
    }

    [HttpPost("/Rooms/ReleaseReservation/{roomId:long}")]
    public async Task<IActionResult> ReleaseReservation(long roomId)
    {
        return await ProxyResponseAsync(() => _apiClient.PostAsync($"/api/rooms/{roomId}/release-reservation", new { }));
    }

    [HttpGet("/Rooms")]
    [HttpGet("/Rooms/Index")]
    public async Task<IActionResult> Index(
        long? branchId = null,
        string? status = null,
        int? floor = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        string? search = null)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken"))) return RedirectToAction("Login", "Auth");
        var role = HttpContext.Session.GetString("Role");
        if (role is not ("ADMIN" or "LANDLORD" or "TENANT")) return RedirectToAction("AccessDenied", "Auth");
        ViewData["Title"] = "Sơ Đồ Phòng Trọ & Chi Nhánh";

        var vm = new RoomDashboardViewModel
        {
            SelectedBranchId = branchId,
            SelectedStatus = status,
            SelectedFloor = floor,
            MinPrice = minPrice,
            MaxPrice = maxPrice,
            Search = search
        };

        try
        {
            var branchesResp = await _apiClient.GetFromJsonAsync<ApiResponseDto<List<BranchViewModel>>>("/api/branches");
            if (branchesResp?.Success == true && branchesResp.Data != null)
            {
                vm.Branches = branchesResp.Data;
            }

            var queryParts = new List<string>();
            if (branchId.HasValue && branchId.Value > 0) queryParts.Add($"branchId={branchId.Value}");
            if (!string.IsNullOrWhiteSpace(status)) queryParts.Add($"status={Uri.EscapeDataString(status)}");
            if (floor.HasValue) queryParts.Add($"floor={floor.Value}");
            if (minPrice.HasValue) queryParts.Add($"minPrice={minPrice.Value}");
            if (maxPrice.HasValue) queryParts.Add($"maxPrice={maxPrice.Value}");
            if (!string.IsNullOrWhiteSpace(search)) queryParts.Add($"search={Uri.EscapeDataString(search)}");

            var roomEndpoint = queryParts.Count > 0
                ? "/api/rooms?" + string.Join("&", queryParts)
                : "/api/rooms";

            var roomsResp = await _apiClient.GetFromJsonAsync<ApiResponseDto<RoomGridSummaryViewModel>>(roomEndpoint);
            if (roomsResp?.Success == true && roomsResp.Data != null)
            {
                vm.Grid = roomsResp.Data;
            }

            if (role is "ADMIN" or "LANDLORD")
            {
                var waitlistEndpoint = branchId.HasValue && branchId.Value > 0
                    ? $"/api/rooms/waitlist?branchId={branchId.Value}"
                    : "/api/rooms/waitlist";

                var waitlistResp = await _apiClient.GetFromJsonAsync<ApiResponseDto<List<WaitlistItemViewModel>>>(waitlistEndpoint);
                if (waitlistResp?.Success == true && waitlistResp.Data != null)
                {
                    vm.Waitlists = waitlistResp.Data;
                }
            }
        }
        catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        { return RedirectToAction("Login", "Auth"); }
        catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Forbidden)
        { return RedirectToAction("AccessDenied", "Auth"); }
        catch (HttpRequestException)
        {
            vm.ErrorMessage = "Chưa tải được dữ liệu phòng trọ. Vui lòng thử lại sau.";
        }
        catch (Exception)
        {
            vm.ErrorMessage = "Chưa tải được dữ liệu phòng trọ. Vui lòng thử lại sau.";
        }

        return View(vm);
    }

    [HttpPost("/Rooms/CreateBranch")]
    public async Task<IActionResult> CreateBranch([FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PostAsync("/api/branches", payload));
    }

    [HttpPut("/Rooms/UpdateBranch/{id:long}")]
    public async Task<IActionResult> UpdateBranch(long id, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PutAsync($"/api/branches/{id}", payload));
    }

    [HttpPost("/Rooms/CreateRoom")]
    public async Task<IActionResult> CreateRoom([FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PostAsync("/api/rooms", payload));
    }

    [HttpPut("/Rooms/UpdateRoom/{id:long}")]
    public async Task<IActionResult> UpdateRoom(long id, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PutAsync($"/api/rooms/{id}", payload));
    }

    [HttpPatch("/Rooms/ChangeStatus/{id:long}")]
    public async Task<IActionResult> ChangeStatus(long id, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PatchAsync($"/api/rooms/{id}/status", payload));
    }

    [HttpDelete("/Rooms/DeleteRoom/{id:long}")]
    public async Task<IActionResult> DeleteRoom(long id)
    {
        return await ProxyResponseAsync(() => _apiClient.DeleteAsync($"/api/rooms/{id}"));
    }

    [HttpPost("/Rooms/RegisterWaitlist/{roomId:long}")]
    public async Task<IActionResult> RegisterWaitlist(long roomId, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PostAsync($"/api/rooms/{roomId}/waitlist", payload));
    }

    [HttpPatch("/Rooms/UpdateWaitlistStatus/{waitlistId:long}")]
    public async Task<IActionResult> UpdateWaitlistStatus(long waitlistId, [FromBody] JsonElement payload)
    {
        return await ProxyResponseAsync(() => _apiClient.PatchAsync($"/api/rooms/waitlist/{waitlistId}/status", payload));
    }

    private async Task<IActionResult> ProxyResponseAsync(Func<Task<HttpResponseMessage>> call)
    {
        try
        {
            var resp = await call();
            var content = await resp.Content.ReadAsStringAsync();

            if (string.IsNullOrWhiteSpace(content))
            {
                return StatusCode((int)resp.StatusCode, new ApiResponseDto<object>
                {
                    Success = resp.IsSuccessStatusCode,
                    StatusCode = (int)resp.StatusCode,
                    Message = resp.IsSuccessStatusCode ? "Thao tác thành công." : "Thao tác thất bại."
                });
            }

            var parsed = JsonSerializer.Deserialize<JsonElement>(content, JsonOptions);
            return StatusCode((int)resp.StatusCode, parsed);
        }
        catch (HttpRequestException)
        {
            return StatusCode(503, new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 503,
                Message = "Không thể kết nối tới Room Service (Port 5002). Vui lòng kiểm tra dịch vụ đang chạy."
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponseDto<object>
            {
                Success = false,
                StatusCode = 500,
                Message = $"Lỗi xử lý yêu cầu: {ex.Message}"
            });
        }
    }
}
