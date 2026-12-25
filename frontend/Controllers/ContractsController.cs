using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

[AutoValidateAntiforgeryToken]
public class ContractsController : Controller
{
    public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
    {
        var role = HttpContext.Session.GetString("Role");
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            context.Result = RedirectToAction("Login", "Auth");
        else if (role is not ("ADMIN" or "LANDLORD" or "TENANT") ||
                 (role == "TENANT" && context.ActionDescriptor.RouteValues["action"] is not ("Index" or "Details" or "NotifyMoveOut" or "CancelMoveOut"
                     or "RequestRenewal" or "CancelRenewal" or "AcceptRenewalOffer" or "MarkRenewalSeen" or "Print")))
            context.Result = RedirectToAction("AccessDenied", "Auth");
        base.OnActionExecuting(context);
    }

    private readonly BackendApiClient _apiClient;

    public ContractsController(BackendApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    // Sprint 2 - 3.3: Lọc theo nhóm trạng thái & tìm kiếm (mã HĐ, phòng, tên/SĐT/CCCD khách)
    public async Task<IActionResult> Index(string? status, string? search, int page = 1)
    {
        // Chỉ chấp nhận các bộ lọc có sẵn trên giao diện; giá trị lạ coi như "Tất cả"
        var filter = ContractStatusTabs.Find(status);
        status = filter?.Value;
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (search?.Length > 100) search = search[..100];

        var query = new List<string>();
        if (filter != null) query.Add("status=" + Uri.EscapeDataString(filter.ApiStatuses));
        if (search != null) query.Add("search=" + Uri.EscapeDataString(search));
        page = Math.Clamp(page, 1, 100000);
        query.Add($"page={page}&pageSize=20");
        var endpoint = "/api/contracts?" + string.Join("&", query);
        using var response = await _apiClient.GetAsync(endpoint);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return RedirectToAction("Login", "Auth");
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) return RedirectToAction("AccessDenied", "Auth");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<List<ContractViewModel>>>();
        ViewBag.Page = page;
        ViewBag.HasNext = response.Headers.TryGetValues("X-Has-Next", out var values) && values.Contains("true");
        ViewBag.Status = status;
        ViewBag.Search = search;
        if (HttpContext.Session.GetString("Role") == "LANDLORD")
            ViewBag.RenewalRequests = (await _apiClient.GetFromJsonAsync<ApiResponse<List<PendingRenewalRequestViewModel>>>("/api/contracts/renewal-requests/pending"))?.Data;
        if (HttpContext.Session.GetString("Role") == "TENANT")
            ViewBag.RenewalNotices = (await _apiClient.GetFromJsonAsync<ApiResponse<List<RenewalNoticeViewModel>>>("/api/contracts/renewal-requests/notices"))?.Data;
        ViewBag.Expiring = HttpContext.Session.GetString("Role") == "LANDLORD"
            ? (await _apiClient.GetFromJsonAsync<ApiResponse<List<ExpiringContractViewModel>>>("/api/contracts/expiring"))?.Data
            : null;
        return View(result?.Data ?? new List<ContractViewModel>());
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        await LoadCreateOptionsAsync();
        return View(new CreateContractRequest());
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateContractRequest model)
    {
        await LoadCreateOptionsAsync();
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var response = await _apiClient.PostAsync("/api/contracts", model);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<ContractViewModel>>();

        if (response.IsSuccessStatusCode && apiRes?.Success == true)
        {
            TempData["Success"] = apiRes.Message;
            return RedirectToAction(nameof(Details), new { id = apiRes.Data?.Id });
        }

        ViewBag.Error = apiRes?.Message ?? "Tạo hợp đồng thất bại.";
        return View(model);
    }

    private async Task LoadCreateOptionsAsync()
    {
        var tenantsTask = _apiClient.GetFromJsonAsync<ApiResponse<List<TenantViewModel>>>("/api/tenants");
        var roomsTask = _apiClient.GetFromJsonAsync<ApiResponseDto<RoomGridSummaryViewModel>>("/api/rooms?status=AVAILABLE");
        await Task.WhenAll(tenantsTask, roomsTask);
        ViewBag.Tenants = tenantsTask.Result?.Data ?? new List<TenantViewModel>();
        ViewBag.AvailableRooms = roomsTask.Result?.Success == true
            ? roomsTask.Result.Data?.Rooms ?? new List<RoomItemViewModel>()
            : new List<RoomItemViewModel>();
    }

    public async Task<IActionResult> Details(int id)
    {
        var contractRes = await _apiClient.GetFromJsonAsync<ApiResponse<ContractViewModel>>($"/api/contracts/{id}");
        if (contractRes?.Data == null)
        {
            TempData["Error"] = "Không tìm thấy hợp đồng.";
            return RedirectToAction(nameof(Index));
        }

        var membersRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractMemberViewModel>>>($"/api/contracts/{id}/members");
        contractRes.Data.Members = membersRes?.Data ?? new List<ContractMemberViewModel>();
        var handoversRes = await _apiClient.GetFromJsonAsync<ApiResponse<List<HandoverRecordViewModel>>>($"/api/contracts/{id}/handovers");
        contractRes.Data.Handovers = handoversRes?.Data ?? new List<HandoverRecordViewModel>();
        contractRes.Data.Deposit = (await _apiClient.GetFromJsonAsync<ApiResponse<DepositSummaryViewModel>>($"/api/contracts/{id}/deposit"))?.Data;
        contractRes.Data.Renewals = (await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractRenewalViewModel>>>($"/api/contracts/{id}/renewals"))?.Data ?? new List<ContractRenewalViewModel>();
        contractRes.Data.RenewalRequests = (await _apiClient.GetFromJsonAsync<ApiResponse<List<RenewalRequestViewModel>>>($"/api/contracts/{id}/renewal-requests"))?.Data ?? new List<RenewalRequestViewModel>();
        if (HttpContext.Session.GetString("Role") == "TENANT")
            ViewBag.RenewalNotices = (await _apiClient.GetFromJsonAsync<ApiResponse<List<RenewalNoticeViewModel>>>("/api/contracts/renewal-requests/notices"))?.Data?
                .Where(n => n.ContractId == id && n.Status != "OFFERED").ToList(); // giá mới đã có sẵn nút trả lời trong trang
        if (contractRes.Data.Status is "ACTIVE" or "ENDED")
        {
            // Bảng hoàn cọc: TENANT chỉ xem đúng HĐ của mình (backend tự kiểm tra quyền)
            var settlementRes = await _apiClient.GetFromJsonAsync<ApiResponse<SettlementPreviewViewModel>>($"/api/contracts/{id}/settlement");
            ViewBag.Settlement = settlementRes?.Data;
        }
        return View(contractRes.Data);
    }

    // Bản in hợp đồng: trình duyệt in ra giấy hoặc lưu thành PDF
    [HttpGet]
    public async Task<IActionResult> Print(int id)
    {
        var model = await LoadPrintAsync(id);
        if (model == null) return NotFound();
        model.Contract.Members = (await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractMemberViewModel>>>($"/api/contracts/{id}/members"))?.Data ?? new List<ContractMemberViewModel>();
        model.Contract.Deposit = (await _apiClient.GetFromJsonAsync<ApiResponse<DepositSummaryViewModel>>($"/api/contracts/{id}/deposit"))?.Data;
        model.Contract.Renewals = (await _apiClient.GetFromJsonAsync<ApiResponse<List<ContractRenewalViewModel>>>($"/api/contracts/{id}/renewals"))?.Data ?? new List<ContractRenewalViewModel>();
        return View(model);
    }

    private async Task<ContractPrintViewModel?> LoadPrintAsync(int id)
    {
        using var response = await _apiClient.GetAsync($"/api/contracts/{id}"); // backend kiểm tra quyền xem hợp đồng
        if (!response.IsSuccessStatusCode) return null;
        var contract = (await response.Content.ReadFromJsonAsync<ApiResponse<ContractViewModel>>())?.Data;
        if (contract == null) return null;
        var model = new ContractPrintViewModel
        {
            Contract = contract,
            // Chỉ phiên của chính chủ trọ mới biết tên bên A; vai trò khác để trống cho hai bên điền tay
            LandlordName = HttpContext.Session.GetString("Role") == "LANDLORD" ? HttpContext.Session.GetString("FullName") : null
        };
        try
        {
            using var roomResponse = await _apiClient.GetAsync($"/api/rooms/{contract.RoomId}");
            if (roomResponse.IsSuccessStatusCode)
            {
                var room = (await roomResponse.Content.ReadFromJsonAsync<ApiResponse<RoomItemViewModel>>())?.Data;
                model.BranchName = room?.BranchName;
                model.Address = room?.BranchAddress;
            }
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { } // vẫn in được, địa chỉ để trống
        return model;
    }

    [HttpPost]
    public Task<IActionResult> RequestRenewal(int contractId, RequestRenewalForm request) =>
        SubmitAsync(contractId, "contractTerm", "Không gửi được yêu cầu gia hạn.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/renewal-requests", request));

    [HttpPost]
    public Task<IActionResult> CancelRenewal(int contractId, long requestId) =>
        SubmitAsync(contractId, "contractTerm", "Không hủy được yêu cầu gia hạn.",
            () => _apiClient.DeleteAsync($"/api/contracts/{contractId}/renewal-requests/{requestId}"));

    [HttpPost]
    public Task<IActionResult> AcceptRenewalOffer(int contractId, long requestId) =>
        SubmitAsync(contractId, "contractTerm", "Không gia hạn được hợp đồng.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/renewal-requests/{requestId}/accept", new { }));

    [HttpPost]
    public async Task<IActionResult> MarkRenewalSeen(int contractId, long requestId)
    {
        using var response = await _apiClient.PostAsync($"/api/contracts/{contractId}/renewal-requests/{requestId}/seen", new { });
        if (!response.IsSuccessStatusCode) TempData["Error"] = "Chưa đánh dấu được thông báo, vui lòng thử lại.";
        return RedirectToAction(nameof(Details), new { id = contractId });
    }

    [HttpPost]
    public Task<IActionResult> ApproveRenewal(int contractId, long requestId, ApproveRenewalForm request) =>
        SubmitAsync(contractId, "contractTerm", "Không duyệt được yêu cầu gia hạn.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/renewal-requests/{requestId}/approve", request));

    [HttpPost]
    public Task<IActionResult> RejectRenewal(int contractId, long requestId, RejectRenewalForm request) =>
        SubmitAsync(contractId, "contractTerm", "Không từ chối được yêu cầu gia hạn.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/renewal-requests/{requestId}/reject", request));

    [HttpPost]
    public Task<IActionResult> AddDeposit(int contractId, AddDepositRequest request) =>
        SubmitAsync(contractId, "contractDeposit", "Không ghi nhận được tiền cọc.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/deposit-receipts", request));

    [HttpPost]
    public Task<IActionResult> RemoveDeposit(int contractId, long receiptId) =>
        SubmitAsync(contractId, "contractDeposit", "Không hủy được phiếu thu cọc.",
            () => _apiClient.DeleteAsync($"/api/contracts/{contractId}/deposit-receipts/{receiptId}"));

    [HttpPost]
    public Task<IActionResult> Renew(int contractId, RenewContractRequest request) =>
        SubmitAsync(contractId, "contractTerm", "Không gia hạn được hợp đồng.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/renew", request));

    [HttpPost]
    public Task<IActionResult> NotifyMoveOut(int contractId, MoveOutNoticeRequest request) =>
        SubmitAsync(contractId, "contractTerm", "Không lưu được thông báo trả phòng.",
            () => _apiClient.PostAsync($"/api/contracts/{contractId}/move-out-notice", request));

    [HttpPost]
    public Task<IActionResult> CancelMoveOut(int contractId) =>
        SubmitAsync(contractId, "contractTerm", "Không hủy được thông báo trả phòng.",
            () => _apiClient.DeleteAsync($"/api/contracts/{contractId}/move-out-notice"));

    // Gửi thao tác tới contract-service rồi quay lại đúng mục trên trang chi tiết kèm thông báo
    private async Task<IActionResult> SubmitAsync(int contractId, string section, string failure, Func<Task<HttpResponseMessage>> send)
    {
        if (!ModelState.IsValid)
            TempData["Error"] = failure + " Vui lòng kiểm tra lại thông tin đã nhập.";
        else
        {
            using var response = await send();
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Message; }
            catch (System.Text.Json.JsonException) { } // 401/403 không có nội dung
            TempData[response.IsSuccessStatusCode ? "Success" : "Error"] =
                string.IsNullOrWhiteSpace(message) ? (response.IsSuccessStatusCode ? "Đã lưu." : failure) : message;
        }
        return RedirectToAction(nameof(Details), null, new { id = contractId }, section);
    }

    // Sprint 2 - 3.2: Màn hình thanh lý hợp đồng & tự động cấn trừ tiền cọc (chỉ LANDLORD)
    [HttpGet]
    public async Task<IActionResult> Terminate(int id)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction("AccessDenied", "Auth");

        var contractRes = await _apiClient.GetFromJsonAsync<ApiResponse<ContractViewModel>>($"/api/contracts/{id}");
        if (contractRes?.Data == null)
        {
            TempData["Error"] = "Không tìm thấy hợp đồng.";
            return RedirectToAction(nameof(Index));
        }
        if (contractRes.Data.Status != "ACTIVE")
        {
            // Giữ thông báo lỗi của lần thanh lý vừa thất bại (VD: chuyển sang cần đối soát) nếu có
            TempData["Error"] = TempData["Error"] ?? "Chỉ thanh lý được hợp đồng đang hiệu lực.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var settlementRes = await _apiClient.GetFromJsonAsync<ApiResponse<SettlementPreviewViewModel>>($"/api/contracts/{id}/settlement");
        var settlement = settlementRes?.Data ?? new SettlementPreviewViewModel { DepositAmount = contractRes.Data.DepositAmount, DebtAvailable = false };
        var today = DateTime.UtcNow.AddHours(7).Date;
        return View(new TerminateContractPageViewModel
        {
            Contract = contractRes.Data,
            Settlement = settlement,
            Request = new TerminateContractRequest
            {
                // Điền sẵn từ biên bản trả phòng (3.1) nếu chủ trọ đã lập
                ActualEndDate = new[] { settlement.ActualEndDate?.Date ?? contractRes.Data.PlannedMoveOutDate?.Date ?? today, today }.Min(),
                FinalElectricReading = settlement.FinalElectricReading ?? 0,
                FinalWaterReading = settlement.FinalWaterReading ?? 0,
                DamageCompensation = settlement.DamageCompensation
            }
        });
    }

    // Sprint 2 - 3.1: Lập mới (handoverId = null) hoặc cập nhật biên bản bàn giao tài sản
    [HttpPost]
    public async Task<IActionResult> SaveHandover(int contractId, long? handoverId, UpsertHandoverRequest request)
    {
        if (HttpContext.Session.GetString("Role") is not ("ADMIN" or "LANDLORD"))
            return RedirectToAction("AccessDenied", "Auth");

        // Bỏ các dòng thiết bị để trống tên (người dùng không điền)
        request.Assets = request.Assets.Where(a => !string.IsNullOrWhiteSpace(a.Name)).ToList();
        ModelState.Clear();
        if (!TryValidateModel(request))
        {
            TempData["Error"] = "Thông tin biên bản bàn giao không hợp lệ. Vui lòng kiểm tra lại.";
            return RedirectToAction(nameof(Details), null, new { id = contractId }, "handoverRecords");
        }

        using var response = handoverId is > 0
            ? await _apiClient.PutAsync($"/api/contracts/{contractId}/handovers/{handoverId}", request)
            : await _apiClient.PostAsync($"/api/contracts/{contractId}/handovers", request);

        string? message = null;
        var success = false;
        if (response.Content.Headers.ContentLength != 0)
        {
            try
            {
                var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<HandoverRecordViewModel>>();
                message = apiRes?.Message;
                success = response.IsSuccessStatusCode && apiRes?.Success == true;
            }
            catch (System.Text.Json.JsonException) { }
        }
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            message = "Bạn không có quyền lập/sửa biên bản của hợp đồng này.";

        TempData[success ? "Success" : "Error"] = message ?? (success ? "Đã lưu biên bản bàn giao." : "Lưu biên bản bàn giao thất bại.");
        return RedirectToAction(nameof(Details), null, new { id = contractId }, "handoverRecords");
    }

    [HttpPost]
    public async Task<IActionResult> AddMember(int contractId, int roomMaxOccupants, AddMemberRequest request)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(". ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct()) + ".";
            return RedirectToAction(nameof(Details), new { id = contractId });
        }
        var response = await _apiClient.PostAsync($"/api/contracts/{contractId}/members?roomMaxOccupants={roomMaxOccupants}", request);
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();

        TempData[response.IsSuccessStatusCode && apiRes?.Success == true ? "Success" : "Error"] =
            apiRes?.Message ?? "Không thể thêm người ở ghép.";
        return RedirectToAction(nameof(Details), new { id = contractId });
    }

    [HttpPost]
    public async Task<IActionResult> RemoveMember(int contractId, int memberId)
    {
        var response = await _apiClient.DeleteAsync($"/api/contracts/{contractId}/members/{memberId}");
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();

        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = apiRes?.Message ?? "Đã xóa thành viên.";
        return RedirectToAction(nameof(Details), new { id = contractId });
    }

    [HttpPost]
    public async Task<IActionResult> Activate(int id)
    {
        var response = await _apiClient.PostAsync($"/api/contracts/{id}/activate", new { });
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();

        TempData[response.IsSuccessStatusCode && apiRes?.Success == true ? "Success" : "Error"] =
            apiRes?.Message ?? "Kích hoạt hợp đồng thất bại.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> CancelDraft(int id)
    {
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction("AccessDenied", "Auth");
        using var response = await _apiClient.PostAsync($"/api/contracts/{id}/cancel-draft", new { });
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        TempData[response.IsSuccessStatusCode && result?.Success == true ? "Success" : "Error"] =
            result?.Message ?? "Không thể hủy bản nháp hợp đồng.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Recover(int id, string target)
    {
        if (HttpContext.Session.GetString("Role") != "ADMIN") return RedirectToAction("AccessDenied", "Auth");
        if (target is not ("ACTIVE" or "DRAFT")) return BadRequest();
        using var response = await _apiClient.PostAsync($"/api/contracts/{id}/recover?target={target}", new { });
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        TempData[response.IsSuccessStatusCode ? "Success" : "Error"] = response.IsSuccessStatusCode
            ? "Đã phục hồi trạng thái Room/Auth và hợp đồng."
            : result?.Message ?? "Chưa phục hồi được. Vui lòng kiểm tra dịch vụ và thử lại.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Terminate(int id, TerminateContractRequest request)
    {
        // Sprint 2 - 3.2: Chỉ LANDLORD sở hữu HĐ được thanh lý (ADMIN chỉ xem & phục hồi)
        if (HttpContext.Session.GetString("Role") != "LANDLORD")
            return RedirectToAction("AccessDenied", "Auth");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Thông tin thanh lý không hợp lệ. Vui lòng kiểm tra lại.";
            return RedirectToAction(nameof(Terminate), new { id });
        }
        using var response = await _apiClient.PostAsync($"/api/contracts/{id}/terminate", request);
        if (!response.IsSuccessStatusCode && response.Content.Headers.ContentLength == 0)
        {
            TempData["Error"] = "Không thể thanh lý. Vui lòng kiểm tra quyền truy cập và đăng nhập lại.";
            return RedirectToAction(nameof(Terminate), new { id });
        }
        var apiRes = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        var success = response.IsSuccessStatusCode && apiRes?.Success == true;

        TempData[success ? "Success" : "Error"] = apiRes?.Message ?? "Thanh lý hợp đồng thất bại.";
        // Thành công: về trang chi tiết xem bảng hoàn cọc đã chốt. Thất bại: ở lại màn hình thanh lý để sửa số liệu
        return success ? RedirectToAction(nameof(Details), new { id }) : RedirectToAction(nameof(Terminate), new { id });
    }
}
