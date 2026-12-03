using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Controller;

[TestFixture]
public sealed class ExternalAccessControllerTests
{
    [Test]
    public async Task AnEpicManagerIsToldItsBranchsDomainsAndItsBrowserProxy()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain, ServerDomain.StagingApiDomain);

        var domains = await access.Controller.AllowedDomainsAsync(workspaceId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(domains, Is.EqualTo(new[] { ServerDomain.StagingDomain, ServerDomain.StagingApiDomain }));
            Assert.That(access.Controller.HasExternalAccess(workspaceId), Is.True);
            Assert.That(access.Controller.BrowserProxy(workspaceId), Does.StartWith("http://127.0.0.1:"));
        });
    }

    [Test]
    public async Task AnAuthorIsToldNothingEvenWhenItsBranchListsDomains()
    {
        var (access, workspaceId) = await ComposeAsync(TeamMemberKind.Author);
        access.Commit(ServerDomain.StagingDomain);

        var domains = await access.Controller.AllowedDomainsAsync(workspaceId, CancellationToken.None);
        var refusal = await access.Controller.NavigationRefusalAsync(workspaceId, ServerDomain.StagingDomain, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(domains, Is.Empty);
            Assert.That(refusal, Is.Not.Null);
            Assert.That(access.Controller.ProcessEnvironment(workspaceId), Is.Empty);
        });
    }

    private static async Task<(ExternalAccessHarness Access, string WorkspaceId)> ComposeAsync(TeamMemberKind kind)
    {
        var registry = ServerTestComposition.CreateRegistry();
        var workspace = await registry.RegisterAsync(ServerDomain.Workspace().Build());
        var access = new ExternalAccessHarness(registry, new FixedHostResolver());
        access.Make(workspace.Id, kind);
        return (access, workspace.Id);
    }
}
