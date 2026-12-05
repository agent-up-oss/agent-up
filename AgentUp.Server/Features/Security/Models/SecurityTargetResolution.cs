using AgentUp.Server.Features.Ports.Models;

namespace AgentUp.Server.Features.Security.Models;

/// <summary>The target and its workspace range when validation passes, or the reason it did not.</summary>
public sealed record SecurityTargetResolution(
    SecurityTarget? Target,
    WorkspacePortRange? Range,
    string? Error)
{
    public bool Ok => Target is not null && Range is not null;
}
