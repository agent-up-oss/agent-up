using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Security.Providers;
using AgentUp.Server.Tests.Fake;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class WorkspaceTargetProviderTests
{
    [Test]
    public async Task ResolveAsync_accepts_a_loopback_port_the_workspace_was_given()
    {
        var provider = Provider();

        var resolution = await provider.ResolveAsync("main", "http://127.0.0.1:10001/", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resolution.Ok, Is.True);
            Assert.That(resolution.Target!.Port, Is.EqualTo(10001));
            Assert.That(resolution.Range!.BasePort, Is.EqualTo(10000));
        });
    }

    [Test]
    public async Task ResolveAsync_refuses_a_port_another_workspace_owns()
    {
        var provider = Provider();

        var resolution = await provider.ResolveAsync("main", "http://127.0.0.1:10200/", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resolution.Ok, Is.False);
            Assert.That(resolution.Error, Does.Contain("10000-10099"));
        });
    }

    [TestCase("not a url")]
    [TestCase("http://example.test:10001/")]
    public async Task ResolveAsync_of_a_malformed_or_foreign_target_never_allocates_a_port_range(string target)
    {
        var provider = Provider();

        var resolution = await provider.ResolveAsync("never-registered", target, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resolution.Ok, Is.False);
            Assert.That(resolution.Range, Is.Null);
            Assert.That(resolution.Error, Is.Not.Null);
        });
    }

    private static WorkspaceTargetProvider Provider() =>
        new(new PortsController(new InMemoryPortAllocationService()));
}
