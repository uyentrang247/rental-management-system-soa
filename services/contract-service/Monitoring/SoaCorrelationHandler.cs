namespace RentalManagement.Services.Contract.Monitoring;

public class SoaCorrelationHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var id = accessor.HttpContext?.Response.Headers["X-Soa-Operation-Id"].ToString();
        if (!string.IsNullOrEmpty(id))
        {
            request.Headers.Remove("X-Correlation-Id");
            request.Headers.Add("X-Correlation-Id", id);
        }
        var response = await base.SendAsync(request, cancellationToken);
        if (accessor.HttpContext?.Items["Soa.CurrentStep"] is SoaStep step) step.HttpStatus = (int)response.StatusCode;
        return response;
    }
}
