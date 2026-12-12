using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class KnowledgeController(BackendApiClient api) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        ViewData["Title"] = "Kho Tri Thức Chatbot RAG";
        var role = HttpContext.Session.GetString("Role") ?? "";
        var vm = new KnowledgePageViewModel
        {
            IsAdmin = role.Equals("ADMIN", StringComparison.OrdinalIgnoreCase)
        };

        try
        {
            var docsRes = await api.GetFromJsonAsync<ApiResponse<List<KnowledgeDocumentItem>>>("/api/rag/documents");
            vm.Documents = docsRes?.Data ?? [];

            var statsRes = await api.GetFromJsonAsync<ApiResponse<RagStatsView>>("/api/rag/stats");
            vm.Stats = statsRes?.Data;

            var unansweredRes = await api.GetFromJsonAsync<ApiResponse<List<UnansweredQuestionView>>>("/api/rag/unanswered?limit=20");
            vm.UnansweredQuestions = unansweredRes?.Data ?? [];

            try
            {
                var branchesRes = await api.GetFromJsonAsync<ApiResponseDto<List<BranchViewModel>>>("/api/branches");
                vm.Branches = branchesRes?.Data ?? [];
            }
            catch
            {
                // Graceful degradation if Room Service is offline
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            vm.Error = "Không thể kết nối tới RAG Service (http://localhost:5006). Vui lòng kiểm tra dịch vụ đang chạy.";
        }

        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadFile(
        IFormFile? file,
        string? title,
        string? category,
        long? branchId,
        string? effectiveDate,
        CancellationToken cancellationToken)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        if (file is null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Vui lòng chọn tệp tài liệu (.docx, .pdf, .md, .txt).";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            using var form = new MultipartFormDataContent();
            await using var stream = file.OpenReadStream();
            using var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType ?? "application/octet-stream");
            form.Add(fileContent, "file", Path.GetFileName(file.FileName));

            if (!string.IsNullOrWhiteSpace(title))
                form.Add(new StringContent(title.Trim()), "title");
            if (!string.IsNullOrWhiteSpace(category))
                form.Add(new StringContent(category.Trim()), "category");
            if (branchId.HasValue && branchId.Value > 0)
                form.Add(new StringContent(branchId.Value.ToString()), "branchId");
            if (!string.IsNullOrWhiteSpace(effectiveDate))
                form.Add(new StringContent(effectiveDate.Trim()), "effectiveDate");

            using var resp = await api.PostMultipartAsync("/api/rag/documents/upload", form, cancellationToken);
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
                return RedirectToAction("Login", "Auth");

            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<KnowledgeDocumentItem>>(cancellationToken: cancellationToken);
            if (resp.IsSuccessStatusCode && body?.Success == true && body.Data is not null)
            {
                TempData["SuccessMessage"] = $"Đã nạp tài liệu \"{body.Data.Title}\" (v{body.Data.Version}, {body.Data.ChunkCount} chunks).";
            }
            else
            {
                TempData["ErrorMessage"] = body?.Message ?? "Không thể nạp tài liệu.";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối RAG Service khi nạp tài liệu.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateText(
        string title,
        string content,
        string? category,
        long? branchId,
        string? effectiveDate,
        CancellationToken cancellationToken)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(content))
        {
            TempData["ErrorMessage"] = "Vui lòng nhập đầy đủ tiêu đề và nội dung tài liệu.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            using var resp = await api.PostAsync("/api/rag/documents/text", new
            {
                title = title.Trim(),
                content,
                category = string.IsNullOrWhiteSpace(category) ? "NOI_QUY" : category,
                branchId = branchId is > 0 ? branchId : null,
                effectiveDate
            }, cancellationToken);

            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<KnowledgeDocumentItem>>(cancellationToken: cancellationToken);
            if (resp.IsSuccessStatusCode && body?.Success == true && body.Data is not null)
            {
                TempData["SuccessMessage"] = $"Đã lưu tài liệu \"{body.Data.Title}\" (v{body.Data.Version}, {body.Data.ChunkCount} chunks).";
            }
            else
            {
                TempData["ErrorMessage"] = body?.Message ?? "Không thể lưu tài liệu.";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TempData["ErrorMessage"] = "Lỗi kết nối RAG Service khi lưu tài liệu.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        try
        {
            using var resp = await api.DeleteAsync($"/api/rag/documents/{id}");
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            TempData[resp.IsSuccessStatusCode ? "SuccessMessage" : "ErrorMessage"] =
                resp.IsSuccessStatusCode ? "Đã xóa tài liệu và làm sạch các vector liên quan." : (body?.Message ?? "Không thể xóa tài liệu.");
        }
        catch
        {
            TempData["ErrorMessage"] = "Lỗi kết nối RAG Service khi xóa tài liệu.";
        }

        return RedirectToAction(nameof(Index));
    }

    private IActionResult? CheckAccess()
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");

        var role = HttpContext.Session.GetString("Role");
        return role is "ADMIN" or "LANDLORD" ? null : RedirectToAction("AccessDenied", "Auth");
    }
}
