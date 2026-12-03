namespace AgentUp.Server.Features.Ports.Models;

/// <summary>The contiguous ports the Server allocated to one workspace, inclusive at both ends.</summary>
public sealed record WorkspacePortRange(int BasePort, int EndPort)
{
    public bool Contains(int port) => port >= BasePort && port <= EndPort;
}
