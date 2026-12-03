using System.Net;
using AgentUp.Server.Features.ExternalAccess.Providers;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Provider;

[TestFixture]
public sealed class NetworkInterfaceServerAddressProviderTests
{
    [Test]
    public void IsServerAddress_recognisesAnAddressTheHostsInterfacesHold() =>
        Assert.That(new NetworkInterfaceServerAddressProvider().IsServerAddress(IPAddress.Parse("::ffff:127.0.0.1")), Is.True);

    [Test]
    public void IsServerAddress_isFalseForAnAddressNoInterfaceHolds() =>
        Assert.That(new NetworkInterfaceServerAddressProvider().IsServerAddress(IPAddress.Parse("203.0.113.77")), Is.False);
}
