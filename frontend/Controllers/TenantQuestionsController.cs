using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Frontend.Models;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Frontend.Controllers;

public class TenantQuestionsController(BackendApiClient api) : Controller
{
    [HttpGet]
    public IActionResult Index() => CheckAccess() ?? RedirectToAction("TenantHome", "Dashboard", new { openChat = 1 });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(string? question, string? sessionId = null, bool dialog = false)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        return await ForwardQuestionAsync("/api/rag/ask", "RagSessionId", question, sessionId, dialog, requireAuthRedirect: true);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public Task<IActionResult> GuestAsk(string? question, string? sessionId = null, bool dialog = false) =>
        ForwardQuestionAsync("/api/rag/guest-ask", "GuestRagSessionId", question, sessionId, dialog, requireAuthRedirect: false);

    private async Task<IActionResult> ForwardQuestionAsync(
        string apiPath,
        string sessionKey,
        string? question,
        string? sessionId,
        bool dialog,
        bool requireAuthRedirect)
    {
        var activeSession = !string.IsNullOrWhiteSpace(sessionId)
            ? sessionId.Trim()
            : HttpContext.Session.GetString(sessionKey);

        var page = new TenantQuestionPage
        {
            Question = question?.Trim() ?? "",
            SessionId = activeSession
        };

        if (page.Question.Length is 0 or > 500)
        {
            page.Error = "Nhập câu hỏi từ 1 đến 500 ký tự.";
            return dialog ? PartialView("_QuestionForm", page) : View("Index", page);
        }

        try
        {
            using var response = await api.PostAsync(apiPath, new
            {
                question = page.Question,
                sessionId = activeSession
            }, HttpContext.RequestAborted);

            if (requireAuthRedirect && response.StatusCode == HttpStatusCode.Unauthorized)
                return RedirectToAction("Login", "Auth");
            if (requireAuthRedirect && response.StatusCode == HttpStatusCode.Forbidden)
                return RedirectToAction("AccessDenied", "Auth");

            var result = await response.Content.ReadFromJsonAsync<ApiResponse<TenantQuestionAnswer>>(HttpContext.RequestAborted);
            page.Result = response.IsSuccessStatusCode && result?.Success == true ? result.Data : null;
            if (page.Result?.SessionId is { Length: > 0 } newSession)
            {
                HttpContext.Session.SetString(sessionKey, newSession);
                page.SessionId = newSession;
            }
            if (page.Result is null)
                page.Error = result?.Message ?? "Dịch vụ hỏi đáp chưa trả về kết quả. Vui lòng thử lại.";
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException ||
                                           exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            page.Error = "Chưa thể kết nối đến dịch vụ hỏi đáp. Vui lòng thử lại.";
        }

        return dialog ? PartialView("_QuestionForm", page) : View("Index", page);
    }

    [HttpGet]
    public async Task<IActionResult> History(string? sessionId = null)
    {
        if (CheckAccess() is not null)
            return Unauthorized();

        var effectiveSession = !string.IsNullOrWhiteSpace(sessionId)
            ? sessionId.Trim()
            : HttpContext.Session.GetString("RagSessionId");

        try
        {
            var url = string.IsNullOrWhiteSpace(effectiveSession)
                ? "/api/rag/history"
                : $"/api/rag/history?sessionId={Uri.EscapeDataString(effectiveSession)}";
            using var resp = await api.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
                return Json(new { success = true, data = Array.Empty<object>() });

            var content = await resp.Content.ReadAsStringAsync(HttpContext.RequestAborted);
            return Content(content, "application/json; charset=utf-8");
        }
        catch
        {
            return Json(new { success = true, data = Array.Empty<object>() });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Feedback(long messageId, int rating)
    {
        if (CheckAccess() is { } redirect)
            return redirect;

        try
        {
            using var resp = await api.PostAsync("/api/rag/feedback", new { messageId, rating }, HttpContext.RequestAborted);
            return StatusCode((int)resp.StatusCode);
        }
        catch
        {
            return StatusCode(503);
        }
    }

    private IActionResult? CheckAccess()
    {
        if (string.IsNullOrEmpty(HttpContext.Session.GetString("AccessToken")))
            return RedirectToAction("Login", "Auth");

        return HttpContext.Session.GetString("Role") == "TENANT" ? null : RedirectToAction("AccessDenied", "Auth");
    }
}
