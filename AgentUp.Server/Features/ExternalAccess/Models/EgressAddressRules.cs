using System.Net;
using System.Net.Sockets;

namespace AgentUp.Server.Features.ExternalAccess.Models;

/// <summary>
/// Which resolved addresses an allowlisted domain may lead to, judged from the address alone. A
/// domain is an external resource: an answer that is loopback or unspecified, or link-local where
/// cloud metadata services live, would turn a reviewed domain name into a way around the fence, so
/// those are refused. Addresses held by the Server host's own interfaces are refused separately,
/// because only the host knows which they are. Private ranges stay allowed, because a cluster or a container
/// network serving the staging environment usually lives there.
/// </summary>
public static class EgressAddressRules
{
    public static bool IsLoopbackName(string host) =>
        host is "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));

    public static bool IsExternal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.IsIPv6LinkLocal
            || address.IsIPv6Multicast)
            return false;
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return true;
        var bytes = address.GetAddressBytes();
        return bytes[0] switch
        {
            0 => false,
            169 when bytes[1] == 254 => false,
            >= 224 => false,
            _ => true
        };
    }
}
