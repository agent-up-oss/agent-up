using System.Security.Claims;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Authentication.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class CoordinationAuthorityTests
{
    [TestCase("workspace")]
    [TestCase("tenant")]
    [TestCase("partial")]
    public void RestrictedIdentitiesCannotReadStartOrCancel(string scope)
    {
        List<Claim> claims = [new(ClaimTypes.Name, "member")];
        if (scope == "partial") claims.Add(new("permissions", OperationPermissions.AgentPrompt));
        else
        {
            claims.AddRange(OperationPermissions.All.Select(p => new Claim("permissions", p)));
            claims.Add(new(scope, "narrow"));
        }
        var controller = new CoordinationHttpController(null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) }
            }
        };
        Assert.That(controller.Get(), Is.TypeOf<ForbidResult>());
        Assert.That(controller.Start(new CoordinationRequest("test")), Is.TypeOf<ForbidResult>());
        Assert.That(controller.Cancel(Guid.NewGuid()), Is.TypeOf<ForbidResult>());
    }
}
