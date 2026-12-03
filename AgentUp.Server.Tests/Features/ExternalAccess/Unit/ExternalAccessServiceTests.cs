using System.Net;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Unit;

/// <summary>
/// Only an epic manager reaches anything outside the Server host, and only what its branch
/// commits. Every other member kind is left exactly as it was: no proxy and no environment.
/// </summary>
[TestFixture]
public sealed class ExternalAccessServiceTests
{
    private static readonly IPAddress Staging = IPAddress.Parse("172.18.0.4");

    [TestCase(TeamMemberKind.Author)]
    [TestCase(TeamMemberKind.DevReviewer)]
    [TestCase(TeamMemberKind.PmReviewer)]
    public async Task EveryOtherMemberHasNoProxyNoEnvironmentAndNoDomains(TeamMemberKind kind)
    {
        var (access, workspaceId) = await ComposeAsync(kind);

        Assert.Multiple(async () =>
        {
            Assert.That(access.Service.BrowserProxy(workspaceId), Is.Null);
            Assert.That(access.Service.ProcessEnvironment(workspaceId), Is.Empty);
            Assert.That((await access.Service.AllowlistAsync(workspaceId, CancellationToken.None)).Domains, Is.Empty);
            Assert.That(access.Proxies.Started, Is.Empty, "no proxy is started for a member without external access");
        });
    }

    [TestCase(TeamMemberKind.Author)]
    [TestCase(TeamMemberKind.PmReviewer)]
    public async Task AuthorizeAsync_refusesEveryOtherMemberEvenAnAllowlistedDomain(TeamMemberKind kind)
    {
        var (access, workspaceId) = await ComposeAsync(kind);

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Allowed, Is.False);
    }

    [Test]
    public async Task AnEpicManagersBrowserAndApplicationsShareOneProxyWithNoLoopbackExemption()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);

        var proxy = access.Service.BrowserProxy(workspaceId);
        var environment = access.Service.ProcessEnvironment(workspaceId);

        Assert.Multiple(() =>
        {
            Assert.That(proxy, Is.Not.Null);
            Assert.That(environment["HTTPS_PROXY"], Is.EqualTo(proxy));
            Assert.That(environment["http_proxy"], Is.EqualTo(proxy));
            Assert.That(environment["NO_PROXY"], Is.Empty);
            Assert.That(access.Proxies.Started, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AuthorizeAsync_letsAnEpicManagerReachAnAllowlistedDomainAtTheAddressesThatWereChecked()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        access.Resolver.Answers[ServerDomain.StagingDomain] = [Staging];

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Addresses, Is.EqualTo(new[] { Staging }));
    }

    [Test]
    public async Task AuthorizeAsync_refusesADomainTheBranchDoesNotList()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        access.Resolver.Answers[ServerDomain.UnlistedDomain] = [Staging];

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.UnlistedDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Refusal, Does.Contain(ServerDomain.UnlistedDomain));
    }

    [Test]
    public async Task AuthorizeAsync_refusesAnAllowlistedDomainThatResolvesBackToThisHost()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        access.Resolver.Answers[ServerDomain.StagingDomain] = [Staging, IPAddress.Loopback];

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Refusal, Does.Contain("loopback"));
    }

    [Test]
    public async Task AuthorizeAsync_refusesAnAllowlistedDomainThatResolvesToAnAddressTheServerHolds()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        access.Resolver.Answers[ServerDomain.StagingDomain] = [Staging];
        access.ServerAddresses.Held.Add(Staging);

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Refusal, Does.Contain("the Server host itself"));
    }

    [Test]
    public async Task AuthorizeAsync_refusesAPlainHttpTunnelButForwardsPlainHttpAsARequest()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        access.Resolver.Answers[ServerDomain.StagingDomain] = [Staging];

        var tunnel = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 80, tunnel: true, CancellationToken.None);
        var request = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 80, tunnel: false, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(tunnel.Refusal, Does.Contain("must be HTTPS on port 443"));
            Assert.That(request.Addresses, Is.EqualTo(new[] { Staging }));
        });
    }

    [Test]
    public async Task AuthorizeAsync_refusesAnAllowlistedDomainThatDoesNotResolve()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);

        var decision = await access.Service.AuthorizeAsync(workspaceId, ServerDomain.StagingDomain, 443, tunnel: true, CancellationToken.None);

        Assert.That(decision.Refusal, Does.Contain("does not resolve"));
    }

    [Test]
    public async Task AuthorizeAsync_letsAnEpicManagerReachOnlyItsOwnHttpApplicationPortsOnLoopback()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        var port = access.AllocatedHttpPort(workspaceId);

        var own = await access.Service.AuthorizeAsync(workspaceId, "127.0.0.1", port, tunnel: true, CancellationToken.None);
        var server = await access.Service.AuthorizeAsync(workspaceId, "localhost", port + 1, tunnel: true, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(own.Addresses, Is.EqualTo(new[] { IPAddress.Loopback }));
            Assert.That(server.Refusal, Does.Contain($"Port {port + 1}"));
        });
    }

    [Test]
    public async Task AllowlistAsync_readsOnlyWhatTheBranchCommits()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);

        var uncommitted = await access.Service.AllowlistAsync(workspaceId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(uncommitted.Domains, Is.Empty);
            Assert.That(access.Git.LastWorktreePath, Is.EqualTo(ServerDomain.WorktreePath));
        });
    }

    [Test]
    public async Task NavigationRefusalAsync_namesTheIgnoredEntriesSoTheBranchCanBeFixed()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit("https://staging.harbor.test");

        var refusal = await access.Service.NavigationRefusalAsync(workspaceId, ServerDomain.StagingDomain, CancellationToken.None);

        Assert.That(refusal, Does.Contain("Ignored entries").And.Contain("drop the scheme"));
    }

    [Test]
    public async Task AuthorizeAsync_connectsAnIpv6LoopbackRequestToTheAddressItNamed()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);

        var decision = await access.Service.AuthorizeAsync(workspaceId, "[::1]", access.AllocatedHttpPort(workspaceId), tunnel: true, CancellationToken.None);

        Assert.That(decision.Addresses, Is.EqualTo(new[] { IPAddress.IPv6Loopback }));
    }

    [Test]
    public async Task AllowlistAsync_rereadsTheBranchOnlyOnceTheCachedListHasAged()
    {
        var clock = new SteppedClock();
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager, clock);
        access.Commit(ServerDomain.StagingDomain);
        await access.Service.AllowlistAsync(workspaceId, CancellationToken.None);
        access.Commit(ServerDomain.StagingApiDomain);

        var cached = await access.Service.AllowlistAsync(workspaceId, CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(6));
        var reread = await access.Service.AllowlistAsync(workspaceId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(cached.Domains, Is.EqualTo(new[] { ServerDomain.StagingDomain }));
            Assert.That(reread.Domains, Is.EqualTo(new[] { ServerDomain.StagingApiDomain }));
        });
    }

    [Test]
    public async Task DisposeAsync_stopsEveryProxyItStarted()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        var address = access.Service.BrowserProxy(workspaceId);

        await access.Service.DisposeAsync();

        Assert.That(access.Proxies.Disposed, Is.EqualTo(new[] { address }));
    }

    private static async Task<(ExternalAccessHarness Access, string WorkspaceId)> ComposeAsync(TeamMemberKind kind, TimeProvider? clock = null)
    {
        var registry = ServerTestComposition.CreateRegistry();
        var workspace = await registry.RegisterAsync(ServerDomain.Workspace()
            .WithApplication(new ApplicationDefinitionBuilder(ServerDomain.WebName, ServerDomain.WebCommand)
                .WithPort(ServerDomain.Port().Named("PORT").On(3000).WithProtocol("http"))
                .Build())
            .Build());
        var access = new ExternalAccessHarness(registry, new FixedHostResolver(), clock);
        access.Make(workspace.Id, kind);
        return (access, workspace.Id);
    }
}
