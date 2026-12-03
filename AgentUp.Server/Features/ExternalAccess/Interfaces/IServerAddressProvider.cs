using System.Net;

namespace AgentUp.Server.Features.ExternalAccess.Interfaces;

/// <summary>Whether an address is assigned to one of the Server host's own network interfaces.</summary>
public interface IServerAddressProvider
{
    bool IsServerAddress(IPAddress address);
}
