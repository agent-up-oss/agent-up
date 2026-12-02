using System.Net;
using System.Net.Sockets;
using AgentUp.Server.Features.ExternalAccess.Interfaces;

namespace AgentUp.Server.Features.ExternalAccess.Providers;

/// <summary>The Server host's own resolver, which reads <c>/etc/hosts</c> and the configured DNS.</summary>
public sealed class DnsExternalHostResolver : IExternalHostResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        try
        {
            return await Dns.GetHostAddressesAsync(host, cancellationToken);
        }
        catch (SocketException)
        {
            return [];
        }
    }
}
