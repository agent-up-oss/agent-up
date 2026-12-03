using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// Turns a caller-supplied URL into a validated <see cref="SecurityTarget"/>. The workspace's
/// allocated port range comes from the Ports slice through its controller, so a security call
/// can only ever point at a loopback port this Server handed to this workspace.
/// </summary>
public sealed class WorkspaceTargetProvider(PortsController ports)
{
    public async Task<SecurityTargetResolution> ResolveAsync(
        string workspaceId,
        string? targetUrl,
        CancellationToken cancellationToken)
    {
        var range = await ports.GetRangeAsync(workspaceId);
        return SecurityTarget.TryParse(targetUrl, range, out var target, out var error)
            ? new SecurityTargetResolution(target, range, null)
            : new SecurityTargetResolution(null, range, error);
    }
}
