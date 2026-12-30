using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Services;
using AgentUp.Server.Features.Authentication.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace AgentUp.Server.Features.Agents.Controllers;

[ApiController]
[Route("api/coordination")]
public sealed class CoordinationHttpController(CoordinationService coordinator) : ControllerBase
{
    // Cross-workspace delegation uses live member sessions with their existing grants.
    // A tenant, single workspace or partial credential must never inherit these powers.
    private string? Operator => User.Identity?.IsAuthenticated == true &&
        !User.HasClaim(c => c.Type is "tenant" or "workspace") &&
        OperationPermissions.All.All(p => User.HasClaim("permissions", p)) ? User.Identity.Name : null;

    [HttpGet]
    public IActionResult Get() => Operator is { } actor ? Ok(new { run = coordinator.Get(actor) }) : Forbid();

    [HttpPost]
    public IActionResult Start(CoordinationRequest request) =>
        Operator is { } actor ? StartRun(actor, request) : Forbid();

    [HttpDelete("{id:guid}")]
    public IActionResult Cancel(Guid id) =>
        Operator is { } actor ? CancelRun(actor, id) : Forbid();

    private IActionResult StartRun(string actor, CoordinationRequest request) =>
        coordinator.Start(actor, request.Goal.Trim()) is { } run
            ? Accepted(new { run })
            : Conflict(new { detail = "Another coordination is active." });

    private IActionResult CancelRun(string actor, Guid id) =>
        coordinator.Cancel(actor, id) ? Accepted(new { run = coordinator.Get(actor) }) : NotFound();
}
