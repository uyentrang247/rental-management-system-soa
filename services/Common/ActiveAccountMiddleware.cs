using System.Net.Http.Headers;
using System.Text.Json;

namespace RentalManagement.Security;

public class ActiveAccountMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IHttpClientFactory clients)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/verify");
            if (!AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header))
            {
                context.Response.StatusCode = 401;
                return;
            }
            request.Headers.Authorization = header;
            using var response = await clients.CreateClient("AccountVerification").SendAsync(request, context.RequestAborted);
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                context.Response.StatusCode = 401;
                return;
            }
            if (!response.IsSuccessStatusCode)
            {
                context.Response.StatusCode = 503;
                return;
            }
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(context.RequestAborted);
            if (!body.GetProperty("success").GetBoolean() || !body.GetProperty("data").GetProperty("valid").GetBoolean())
            {
                context.Response.StatusCode = 401;
                return;
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException ||
            error is OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = 503;
            return;
        }
        await next(context);
    }
}
