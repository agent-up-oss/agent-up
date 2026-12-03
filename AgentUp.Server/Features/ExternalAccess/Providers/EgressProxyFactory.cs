using AgentUp.Server.Features.ExternalAccess.Interfaces;
using AgentUp.Server.Features.ExternalAccess.Models;

namespace AgentUp.Server.Features.ExternalAccess.Providers;

public sealed class EgressProxyFactory(ILogger<EgressProxyListener> logger) : IEgressProxyFactory
{
    public IEgressProxy Start(Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize) =>
        EgressProxyListener.Start(authorize, logger);
}
