using System.Net;
using System.Net.NetworkInformation;
using AgentUp.Server.Features.ExternalAccess.Interfaces;

namespace AgentUp.Server.Features.ExternalAccess.Providers;

/// <summary>
/// The addresses the Server host's interfaces hold right now, read on every question so an
/// interface that comes up later is still recognised.
/// </summary>
public sealed class NetworkInterfaceServerAddressProvider : IServerAddressProvider
{
    public bool IsServerAddress(IPAddress address)
    {
        var wanted = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Any(unicast => unicast.Address.Equals(wanted));
    }
}
