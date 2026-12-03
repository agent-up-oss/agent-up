using System.Net;
using AgentUp.Server.Features.ExternalAccess.Models;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Unit;

[TestFixture]
public sealed class EgressAddressRulesTests
{
    [TestCase("203.0.113.10", true)]
    [TestCase("172.18.0.4", true)]
    [TestCase("10.42.0.7", true)]
    [TestCase("2001:db8::1", true)]
    [TestCase("127.0.0.1", false)]
    [TestCase("127.8.8.8", false)]
    [TestCase("::1", false)]
    [TestCase("::ffff:127.0.0.1", false)]
    [TestCase("0.0.0.0", false)]
    [TestCase("0.1.2.3", false)]
    [TestCase("169.1.2.3", true)]
    [TestCase("169.254.169.254", false)]
    [TestCase("fe80::1", false)]
    [TestCase("224.0.0.1", false)]
    public void IsExternal_refusesAddressesThatLeadBackToThisHostOrItsMetadata(string address, bool external)
    {
        Assert.That(EgressAddressRules.IsExternal(IPAddress.Parse(address)), Is.EqualTo(external));
    }

    [TestCase("localhost", true)]
    [TestCase("app.localhost", true)]
    [TestCase("127.0.0.1", true)]
    [TestCase("::1", true)]
    [TestCase("[::1]", true)]
    [TestCase("staging.harbor.test", false)]
    public void IsLoopbackName_recognisesTheNamesOfThisHost(string host, bool loopback)
    {
        Assert.That(EgressAddressRules.IsLoopbackName(host), Is.EqualTo(loopback));
    }
}
