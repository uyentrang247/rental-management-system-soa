using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Moq;

namespace RentalManagement.Services.Contract.Tests;

public class PortalRoleTests
{
    [Theory]
    [InlineData("TENANT", "Create", false, "AccessDenied")]
    [InlineData("TENANT", "Activate", false, "AccessDenied")]
    [InlineData("TENANT", "Terminate", false, "AccessDenied")]
    [InlineData("TENANT", "AddMember", false, "AccessDenied")]
    [InlineData("TENANT", "RemoveMember", false, "AccessDenied")]
    [InlineData("TENANT", "Details", false, null)]
    [InlineData("LANDLORD", "Create", false, null)]
    [InlineData("ADMIN", "Create", false, null)]
    [InlineData("TENANT", "Index", true, "AccessDenied")]
    [InlineData(null, "Index", false, "Login")]
    public void PortalEnforcesSessionRoles(string? role, string action, bool directory, string? expected)
    {
        var session = new Mock<ISession>();
        byte[]? roleBytes = role is null ? null : Encoding.UTF8.GetBytes(role);
        byte[]? tokenBytes = role is null ? null : Encoding.UTF8.GetBytes("test-token");
        session.Setup(s => s.TryGetValue("Role", out roleBytes)).Returns(role is not null);
        session.Setup(s => s.TryGetValue("AccessToken", out tokenBytes)).Returns(role is not null);
        var http = new DefaultHttpContext { Session = session.Object };
        Controller controller = directory
            ? new RentalManagement.Frontend.Controllers.TenantsController(null!)
            : new RentalManagement.Frontend.Controllers.ContractsController(null!);
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        var descriptor = new ActionDescriptor { RouteValues = new Dictionary<string, string?> { ["action"] = action } };
        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), descriptor),
            new List<IFilterMetadata>(), new Dictionary<string, object?>(), controller);
        controller.OnActionExecuting(context);
        if (expected is null) Assert.Null(context.Result);
        else Assert.Equal(expected, Assert.IsType<RedirectToActionResult>(context.Result).ActionName);
    }
}
