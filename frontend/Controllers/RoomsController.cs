using System;
using System.Collections.Generic;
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
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public RoomsController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    [HttpGet("/Rooms/Map")]
    public IActionResult Map()
    {
        ViewData["Title"] = "Bản Đồ Tìm Phòng Trọ Gần Trường ĐH";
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
        var latStr = lat.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var lngStr = lng.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var radStr = radiusKm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await ProxyResponseAsync(() => _apiClient.GetAsync($"/api/branches/nearby?lat={latStr}&lng={lngStr}&radiusKm={radStr}"));
    }

    [HttpPost("/Rooms/Reserve/{roomId:long}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Reserve(long roomId, [FromBody] JsonElement payload)
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return Unauthorized(new { success = false, message = "Vui lòng đăng nhập để giữ chỗ phòng." });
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
