using System;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RentalManagement.Common;

namespace RentalManagement.Services.Room.Middleware;

/// <summary>
/// Middleware chuẩn SOA: sinh/chuyển tiếp X-Correlation-Id, gắn X-SOA-Service,
/// ghi log truy vết request và bọc ngoại lệ 500 theo chuẩn ApiResponse.
/// </summary>
public class SoaRequestMiddleware
{
    private const string CorrelationIdHeader = "X-Correlation-Id";
    private const string ServiceHeader = "X-SOA-Service";
    private const string ServiceName = "room-service";

    private readonly RequestDelegate _next;
    private readonly ILogger<SoaRequestMiddleware> _logger;

    public SoaRequestMiddleware(RequestDelegate next, ILogger<SoaRequestMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[CorrelationIdHeader].ToString();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }

        context.Items[CorrelationIdHeader] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationIdHeader] = correlationId;
            context.Response.Headers[ServiceHeader] = ServiceName;
            return Task.CompletedTask;
        });

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await _next(context);
            stopwatch.Stop();
            _logger.LogInformation(
                "[SOA:{Service}] {Method} {Path} -> {StatusCode} ({ElapsedMs}ms) | CorrelationId={CorrelationId}",
                ServiceName,
                context.Request.Method,
                context.Request.Path,
                context.Response.StatusCode,
                stopwatch.ElapsedMilliseconds,
                correlationId);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(
                ex,
                "[SOA:{Service}] Unhandled error on {Method} {Path} ({ElapsedMs}ms) | CorrelationId={CorrelationId}",
                ServiceName,
                context.Request.Method,
                context.Request.Path,
                stopwatch.ElapsedMilliseconds,
                correlationId);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json; charset=utf-8";

                var response = ApiResponse<object>.Fail(
                    $"Lỗi hệ thống tại {ServiceName}. Mã truy vết: {correlationId}",
                    StatusCodes.Status500InternalServerError);

                var json = JsonSerializer.Serialize(response, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                });
                await context.Response.WriteAsync(json);
            }
        }
    }
}
