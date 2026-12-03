using System.Net;

namespace AgentUp.Server.Features.ExternalAccess.Interfaces;

/// <summary>The addresses a host name resolves to on the Server host; empty when it does not resolve.</summary>
public interface IExternalHostResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}
