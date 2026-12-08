using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace RentalManagement.Frontend.Services;

public class BackendFailureFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            context.HttpContext.Session.Clear();
            context.Result = new RedirectToActionResult("Login", "Auth", null);
        }
        else if (context.Exception is HttpRequestException { StatusCode: HttpStatusCode.Forbidden })
            context.Result = new RedirectToActionResult("AccessDenied", "Auth", null);
        else if (context.Exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            context.Result = new ViewResult { ViewName = "BackendUnavailable", StatusCode = 503 };
        else return;
        context.ExceptionHandled = true;
    }
}
