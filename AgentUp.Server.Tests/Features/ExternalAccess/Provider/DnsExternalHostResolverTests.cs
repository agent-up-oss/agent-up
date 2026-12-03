using AgentUp.Server.Features.ExternalAccess.Providers;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Provider;

[TestFixture]
public sealed class DnsExternalHostResolverTests
{
    [Test]
    public async Task ResolveAsync_readsTheHostsOwnResolver()
    {
        var addresses = await new DnsExternalHostResolver().ResolveAsync("localhost", CancellationToken.None);

        Assert.That(addresses, Is.Not.Empty);
    }

    [Test]
    public async Task ResolveAsync_isNothingForANameThatCannotExist()
    {
        var addresses = await new DnsExternalHostResolver().ResolveAsync("never.agent-up.invalid", CancellationToken.None);

        Assert.That(addresses, Is.Empty);
    }
}
