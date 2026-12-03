using AgentUp.Server.Features.ExternalAccess.Models;

namespace AgentUp.Server.Features.ExternalAccess.Interfaces;

/// <summary>Starts a proxy that asks <paramref name="authorize"/> about every connection before it opens one.</summary>
public interface IEgressProxyFactory
{
    IEgressProxy Start(Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize);
}
