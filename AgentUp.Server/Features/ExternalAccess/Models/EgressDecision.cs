using System.Net;

namespace AgentUp.Server.Features.ExternalAccess.Models;

/// <summary>
/// Whether one connection through the egress proxy may go ahead. An allowed decision carries the
/// addresses that were checked, so the proxy connects to exactly those and a second DNS answer
/// cannot point the connection somewhere the check never saw.
/// </summary>
public sealed record EgressDecision(IReadOnlyList<IPAddress> Addresses, string? Refusal)
{
    public bool Allowed => Refusal is null && Addresses.Count > 0;

    public static EgressDecision Allow(IReadOnlyList<IPAddress> addresses) => new(addresses, null);

    public static EgressDecision Refuse(string reason) => new([], reason);
}
