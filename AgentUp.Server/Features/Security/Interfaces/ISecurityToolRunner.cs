using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Features.Security.Interfaces;

/// <summary>
/// Executes one prepared Kali tool run under the Server's confinement. Implementations re-check
/// the command against the allowlist before any process is started.
/// </summary>
public interface ISecurityToolRunner
{
    Task<SecurityToolOutcome> RunAsync(SecurityToolInvocation invocation, CancellationToken cancellationToken);
}
