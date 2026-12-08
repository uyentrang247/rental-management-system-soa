using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Moq;
using RentalManagement.Frontend.Services;

namespace RentalManagement.Services.Contract.Tests;

public class BackendFailureFilterTests
{
    [Theory]
    [InlineData(401, "Login")]
    [InlineData(403, "AccessDenied")]
    [InlineData(503, null)]
    public void BackendFailureHasSafeUserFacingResult(int status, string? action)
    {
        var http = new DefaultHttpContext { Session = Mock.Of<ISession>() };
        var context = new ExceptionContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [])
        { Exception = new HttpRequestException("private details", null, (HttpStatusCode)status) };
        new BackendFailureFilter().OnException(context);
        Assert.True(context.ExceptionHandled);
        if (action is not null) Assert.Equal(action, Assert.IsType<RedirectToActionResult>(context.Result).ActionName);
        else Assert.Equal("BackendUnavailable", Assert.IsType<ViewResult>(context.Result).ViewName);
    }
}
