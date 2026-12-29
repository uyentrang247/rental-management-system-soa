using System;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RentalManagement.Common;

namespace RentalManagement.Services.Auth.Middleware;

/// <summary>
/// Middleware dùng chung cho các dịch vụ SOA: gắn Correlation ID, chuẩn hóa lỗi chưa xử lý và ghi log request.
/// </summary>
public class SoaRequestMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<SoaRequestMiddleware> _logger;

    public SoaRequestMiddleware(RequestDelegate next, ILogger<SoaRequestMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers["X-Correlation-Id"].ToString();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N")[..12];
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Correlation-Id"] = correlationId;
            context.Response.Headers["X-SOA-Service"] = "RentalManagement.Services.Auth";
            return Task.CompletedTask;
        });

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{CorrelationId}] Unhandled exception on {Method} {Path}",
                correlationId, context.Request.Method, context.Request.Path);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Đã xảy ra lỗi nội bộ trên máy chủ dịch vụ.", 500));
            }
        }
        finally
        {
            stopwatch.Stop();
            var user = context.User.Identity?.IsAuthenticated == true
                ? $"{context.User.Identity.Name} ({context.User.FindFirstValue(ClaimTypes.Role)})"
                : "Anonymous";

            _logger.LogInformation("[{CorrelationId}] {Method} {Path} -> {StatusCode} ({ElapsedMs}ms) | {User}",
                correlationId,
                context.Request.Method,
                context.Request.Path,
                context.Response.StatusCode,
                stopwatch.ElapsedMilliseconds,
                user);
        }
    }
}

