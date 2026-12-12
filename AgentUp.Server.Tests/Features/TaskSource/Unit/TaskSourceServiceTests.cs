using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.TaskSource.DTOs;
using AgentUp.Server.Features.TaskSource.Interfaces;
using AgentUp.Server.Features.TaskSource.Models;
using AgentUp.Server.Features.TaskSource.Services;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.TaskSource.Unit;

[TestFixture]
public sealed class TaskSourceServiceTests
{
    [Test]
    public async Task ReadIssue_uses_only_the_named_workspace_connection_and_reads_closed_tickets()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("bob", new TaskSourceCredential("bob-token", "https://bob.example.test", "github"));
        credentials.Write("frank", new TaskSourceCredential("frank-token", "https://other.example.test", "github"));
        var forge = new StubForgeCapability { Issues = [new ForgeIssue("301", 301, "Task", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://bob.example.test/301", MilestoneNumber: 3, State: "closed")] };
        var service = Service(forge, credentials);
        var issue = await service.ReadIssueAsync("bob", "acme", "widgets", 301, CancellationToken.None);
        Assert.That(issue!.MilestoneNumber, Is.EqualTo(3));
        Assert.That(forge.LastToken, Is.EqualTo("bob-token"));
        Assert.That(forge.LastEndpointUrl, Is.EqualTo("https://bob.example.test"));
        Assert.That(await service.ReadIssueAsync("unknown", "acme", "widgets", 301, CancellationToken.None), Is.Null);
    }

    [Test]
    public void DescribeListsEachTeamMemberAndNeverAToken()
    {
        var described = Service().Describe();

        Assert.Multiple(() =>
        {
            Assert.That(described.Identities.Select(identity => identity.WorkspaceId), Is.EqualTo(new[] { "bob", "frank" }));
            Assert.That(described.Identities.Single(identity => identity.WorkspaceId == "bob").Initials, Is.EqualTo("B"));
            Assert.That(described.Identities.Single(identity => identity.WorkspaceId == "bob").Connected, Is.False);
            Assert.That(described.Identities.Single(identity => identity.WorkspaceId == "frank").Detail, Does.Contain("Frank"));
        });
    }

    [Test]
    public async Task ATokenThatCanReadPullRequestsIsStoredForThatMemberAndNotEchoed()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var forge = new StubForgeCapability();
        var service = Service(forge, credentials);

        var saved = await service.SaveAsync(Save("bob", "github", " secret-token ", " https://github.com/ "), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(200));
            Assert.That(credentials.Read("bob")?.Token, Is.EqualTo("secret-token"));
            Assert.That(credentials.Read("bob")?.EndpointUrl, Is.EqualTo("https://github.com"));
            Assert.That(credentials.Read("bob")?.ModuleId, Is.EqualTo("github"));
            Assert.That(forge.LastEndpointUrl, Is.EqualTo("https://github.com"));
            var bob = service.Describe().Identities.Single(identity => identity.WorkspaceId == "bob");
            Assert.That(bob.Connected, Is.True);
            Assert.That(bob.ModuleId, Is.EqualTo("github"));
            Assert.That(bob.EndpointUrl, Is.EqualTo("https://github.com"));
            Assert.That(bob.Detail, Does.Not.Contain("secret-token"));
            Assert.That(bob.Detail, Does.Contain("Bob"));
        });
    }

    [Test]
    public async Task AMissingHostUrlIsRefusedBecauseTheTokenHasNowhereToConnect()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var saved = await Service(credentials: credentials).SaveAsync(Save("bob", "github", "token", " "), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(409));
            Assert.That(saved.Body!.ToString(), Does.Contain("host URL"));
            Assert.That(credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task ANonHttpHostUrlIsRefused()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var saved = await Service(credentials: credentials).SaveAsync(Save("bob", "forgejo", "token", "git.example.com"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(409));
            Assert.That(saved.Body!.ToString(), Does.Contain("http"));
            Assert.That(credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task ATokenThatCannotReadPullRequestsIsRefusedAndNotStored()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var forge = new StubForgeCapability { TokenAccess = new ForgeTokenAccess(true, false, "The token cannot read pull requests.") };
        var saved = await Service(forge, credentials).SaveAsync(Save("bob", "github", "narrow"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(409));
            Assert.That(saved.Body!.ToString(), Does.Contain("pull requests"));
            Assert.That(credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task ForgettingOneMemberKeepsTheOther()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var packages = new FakeEnabledCapabilityPackages();
        packages.WithForges(
            new StubForgeCapability(),
            new StubForgeCapability { Identity = new("forgejo", "1.0.0", "Forgejo", "agent-up") });
        var service = new TaskSourceService(credentials, packages, new FixedTeam(new Dictionary<string, string>(), []), People());
        await service.SaveAsync(Save("bob", "github", "github-token"), CancellationToken.None);
        await service.SaveAsync(Save("frank", "forgejo", "forgejo-token", "https://git.example.test"), CancellationToken.None);

        service.Clear("bob");

        Assert.Multiple(() =>
        {
            Assert.That(credentials.Read("bob"), Is.Null);
            Assert.That(credentials.Read("frank")?.Token, Is.EqualTo("forgejo-token"));
            Assert.That(credentials.Read("frank")?.EndpointUrl, Is.EqualTo("https://git.example.test"));
            Assert.That(credentials.Read("frank")?.ModuleId, Is.EqualTo("forgejo"));
        });
    }

    [Test]
    public async Task ALegacyTokenWithoutAHostIsNotConnectedAndListsNothing()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("bob", new TaskSourceCredential("legacy-token", "", "github"));
        var service = Service(credentials: credentials);

        var bob = service.Describe().Identities.Single(identity => identity.WorkspaceId == "bob");
        var repositories = await service.ListRepositoriesAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(bob.Connected, Is.False);
            Assert.That(bob.Detail, Does.Contain("host URL"));
            Assert.That(repositories, Is.Empty);
        });
    }

    [Test]
    public async Task AnEmptyTokenIsRefusedEvenWhenTheHostUrlIsPresent()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var saved = await Service(credentials: credentials).SaveAsync(Save("bob", "github", "  ", "https://github.com"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(409));
            Assert.That(saved.Body!.ToString(), Does.Contain("personal access token"));
            Assert.That(credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task RepositoriesAreTheUnionOfWhatEveryMemberCanSee()
    {
        var forge = new StubForgeCapability { Repositories = [new ForgeRepository("acme", "widgets"), new ForgeRepository("acme", "shared")] };
        var credentials = new MemoryTaskSourceCredentialStore();
        var service = Service(forge, credentials);
        await service.SaveAsync(Save("bob", "github", "token", "https://ghe.example.test"), CancellationToken.None);
        await service.SaveAsync(Save("frank", "github", "other", "https://ghe.example.test"), CancellationToken.None);

        var repositories = await service.ListRepositoriesAsync(CancellationToken.None);
        var widgets = repositories.Single(repository => repository.Name == "widgets");

        Assert.Multiple(() =>
        {
            Assert.That(repositories.Select(repository => $"{repository.ModuleId}:{repository.Owner}/{repository.Name}"), Is.EqualTo(new[] { "github:acme/widgets", "github:acme/shared" }));
            Assert.That(widgets.Members!.Select(member => member.WorkspaceId), Is.EqualTo(new[] { "bob", "frank" }));
            Assert.That(widgets.Members.Select(member => member.Initials), Is.EqualTo(new[] { "B", "F" }));
            Assert.That(forge.LastEndpointUrl, Is.EqualTo("https://ghe.example.test"));
        });
    }

    [Test]
    public async Task ALegacyHostTokenStillListsRepositoriesWithoutNamingAMember()
    {
        var forge = new StubForgeCapability { Repositories = [new ForgeRepository("acme", "widgets")] };
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("github", new TaskSourceCredential("legacy", "https://github.com", "github"));
        var service = Service(forge, credentials);

        var repositories = await service.ListRepositoriesAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(repositories.Single().Name, Is.EqualTo("widgets"));
            Assert.That(repositories.Single().Members, Is.Empty);
        });
    }

    [Test]
    public async Task AnUnknownHostIsRefused()
    {
        var saved = await Service().SaveAsync(Save("bob", "gitlab", "token"), CancellationToken.None);

        Assert.That(saved.StatusCode, Is.EqualTo(409));
        Assert.That(saved.Body!.ToString(), Does.Contain("GitHub or Forgejo"));
    }

    [Test]
    public async Task AnUnknownMemberIsRefused()
    {
        var saved = await Service().SaveAsync(Save("mia", "github", "token"), CancellationToken.None);

        Assert.That(saved.StatusCode, Is.EqualTo(409));
        Assert.That(saved.Body!.ToString(), Does.Contain("team member"));
    }

    [Test]
    public async Task ATokenIsRefusedUntilTheHostCapabilityIsEnabled()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var service = new TaskSourceService(credentials, new FakeEnabledCapabilityPackages(), new EmptyTaskSourceTeam(), People());

        var saved = await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(saved.StatusCode, Is.EqualTo(409));
        Assert.That(saved.Body!.ToString(), Does.Contain("Enable the GitHub"));
        Assert.That(credentials.Read("bob"), Is.Null);
    }

    [Test]
    public async Task AHostThatCannotBeReachedIsReportedAsUnavailable()
    {
        var forge = new StubForgeCapability { TokenAccessFailure = new HttpRequestException("offline") };
        var saved = await Service(forge).SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(saved.StatusCode, Is.EqualTo(503));
        Assert.That(saved.Body!.ToString(), Does.Contain("Could not reach GitHub"));
    }

    [Test]
    public async Task ForgettingEveryMemberClearsEveryToken()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        var service = Service(credentials: credentials);
        await service.SaveAsync(Save("bob", "github", "github-token"), CancellationToken.None);

        service.Clear(null);

        Assert.That(credentials.Read("bob"), Is.Null);
        Assert.That(service.Describe().Identities.Select(identity => identity.Connected), Is.All.False);
    }

    [Test]
    public void AnEmptySavedTokenWithTheCapabilityDisabledAsksToEnableThenPaste()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("bob", new TaskSourceCredential("", "https://github.com", "github"));
        var service = new TaskSourceService(credentials, new FakeEnabledCapabilityPackages(), new EmptyTaskSourceTeam(), People());

        var bob = service.Describe().Identities.Single(identity => identity.WorkspaceId == "bob");

        Assert.That(bob.Detail, Does.Contain("Enable the GitHub capability, then paste"));
    }

    [Test]
    public async Task ALegacyHostKeyedTokenStillListsRepositories()
    {
        var forge = new StubForgeCapability { Repositories = [new ForgeRepository("acme", "widgets")] };
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("github", new TaskSourceCredential("token", "https://github.com", ""));
        var service = Service(forge, credentials);

        var repositories = await service.ListRepositoriesAsync(CancellationToken.None);

        Assert.That(repositories.Single().Name, Is.EqualTo("widgets"));
    }

    [Test]
    public async Task ASavedTokenWithTheCapabilityDisabledSaysToEnableIt()
    {
        var credentials = new MemoryTaskSourceCredentialStore();
        credentials.Write("bob", new TaskSourceCredential("token", "https://github.com", "github"));
        var service = new TaskSourceService(credentials, new FakeEnabledCapabilityPackages(), new EmptyTaskSourceTeam(), People());

        var bob = service.Describe().Identities.Single(identity => identity.WorkspaceId == "bob");

        Assert.That(bob.Connected, Is.False);
        Assert.That(bob.Detail, Does.Contain("Enable the GitHub capability to use Bob's saved token"));
    }

    [Test]
    public async Task AHostThatCannotBeReachedListsNoRepositories()
    {
        var forge = new StubForgeCapability
        {
            Repositories = [new ForgeRepository("acme", "widgets")],
            ListRepositoriesFailure = new HttpRequestException("offline"),
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(await service.ListRepositoriesAsync(CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task IssuesAndPullsAreEmptyWhenTheHostOrRepositoryIsMissing()
    {
        var service = Service();
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);
        var unknown = await service.ListIssuesAsync("gitlab", "acme", "widgets", CancellationToken.None);
        var noOwner = await service.ListIssuesAsync("github", "", "widgets", CancellationToken.None);
        var noRepo = await service.ListPullsAsync("github", "acme", "", CancellationToken.None);

        Assert.That(unknown, Is.Empty);
        Assert.That(noOwner, Is.Empty);
        Assert.That(noRepo, Is.Empty);
    }

    [Test]
    public async Task AHostThatCannotBeReachedListsNoIssuesOrPulls()
    {
        var forge = new StubForgeCapability
        {
            ListIssuesFailure = new HttpRequestException("offline"),
            ListPullRequestsFailure = new TaskCanceledException(),
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(await service.ListIssuesAsync("github", "acme", "widgets", CancellationToken.None), Is.Empty);
        Assert.That(await service.ListPullsAsync("github", "acme", "widgets", CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task IssuesAndPullsAreReadFromTheNamedRepositoryAtTheSavedHost()
    {
        var forge = new StubForgeCapability
        {
            Issues = [new ForgeIssue("I-7", 7, "Cart badge", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/7", "bob")],
            PullRequests =
            [
                new ForgePullRequest("42", 42, "Product cards", "https://example.test/42", ["hector"], [], "feature", "main", "aaa", "Ship the cards."),
            ],
        };
        var service = Service(forge, team: new FixedTeam(new Dictionary<string, string> { ["hector"] = "devReviewer" }, ["devReviewer"]));
        await service.SaveAsync(Save("bob", "github", "token", "https://github.com"), CancellationToken.None);

        var issues = await service.ListIssuesAsync("github", "acme", "widgets", CancellationToken.None);
        var pulls = await service.ListPullsAsync("github", "acme", "widgets", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(issues.Single().Number, Is.EqualTo(7));
            Assert.That(issues.Single().AssigneeLogin, Is.EqualTo("bob"));
            Assert.That(pulls.Single().Reviews.Single().Standing, Is.EqualTo("reviewing"));
            Assert.That(pulls.Single().Reviews.Single().Kind, Is.EqualTo("devReviewer"));
            Assert.That(pulls.Single().HeadRef, Is.EqualTo("feature"));
            Assert.That(pulls.Single().HeadSha, Is.EqualTo("aaa"));
            Assert.That(pulls.Single().Body, Is.EqualTo("Ship the cards."));
            Assert.That(pulls.Single().HeadOwner, Is.Null);
            Assert.That(forge.LastEndpointUrl, Is.EqualTo("https://github.com"));
        });
    }

    [Test]
    public async Task APullCarriesItsLabelsAuthorAndCommentCount()
    {
        var forge = new StubForgeCapability
        {
            PullRequests =
            [
                new ForgePullRequest("42", 42, "Cards", "https://example.test/42", [], [], Labels: [new ForgeLabel("ui", "0e8a16")], Author: "bob", Comments: 3),
                new ForgePullRequest("43", 43, "Bare", "https://example.test/43", [], []),
            ],
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var pulls = await service.ListPullsAsync("github", "acme", "widgets", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(pulls[0].Labels!.Single(), Is.EqualTo(new AgentUp.Server.Features.Forge.DTOs.ForgeLabelDto("ui", "0e8a16")));
            Assert.That((pulls[0].Author, pulls[0].Comments), Is.EqualTo(("bob", 3)));
            Assert.That(pulls[1].Labels, Is.Empty);
        });
    }

    [Test]
    public async Task CommentsAreReadForTheNamedNumberWithAStoredToken()
    {
        var forge = new StubForgeCapability { Comments = [new ForgeComment("c1", "mia", "Seen it.", DateTimeOffset.UnixEpoch, "https://example.test/57#c1")] };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var comments = await service.ListCommentsAsync("github", "acme", "widgets", 57, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(comments.Single().Body, Is.EqualTo("Seen it."));
            Assert.That(forge.LastCommentNumber, Is.EqualTo(57));
            Assert.That(forge.LastToken, Is.EqualTo("token"));
        });
    }

    [Test]
    public async Task CommentsAreEmptyWithoutATokenOrWhenTheHostCannotBeReached()
    {
        var offline = Service(new StubForgeCapability { ListCommentsFailure = new HttpRequestException("offline") });
        await offline.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(await Service().ListCommentsAsync("github", "acme", "widgets", 57, CancellationToken.None), Is.Empty);
        Assert.That(await offline.ListCommentsAsync("github", "acme", "widgets", 57, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task EpicsAreReadWithAStoredToken()
    {
        var forge = new StubForgeCapability
        {
            Epics = [new ForgeEpic("M-3", 3, "Checkout", "Never forget.", "https://example.test/3", "open", 2, 1)],
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var epics = await service.ListEpicsAsync("github", "acme", "widgets", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(epics.Single().Number, Is.EqualTo(3));
            Assert.That(epics.Single().Kind, Is.EqualTo("milestone"));
            Assert.That(forge.LastToken, Is.EqualTo("token"));
        });
    }

    [Test]
    public async Task EpicTicketsAreTheIssuesHangingOffThatEpic()
    {
        var service = Service(new StubForgeCapability
        {
            Issues =
            [
                new ForgeIssue("I-7", 7, "Say Ahoy", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/7", MilestoneNumber: 3),
                new ForgeIssue("I-8", 8, "Other", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/8", MilestoneNumber: 4),
            ],
        });
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var tickets = await service.ListEpicTicketsAsync("github", "acme", "widgets", 3, CancellationToken.None);

        Assert.That(tickets.Select(ticket => ticket.Number), Is.EqualTo(new[] { 7 }));
    }

    [Test]
    public async Task MergedPullsAreReadWithAStoredToken()
    {
        var forge = new StubForgeCapability
        {
            MergedPulls =
            [
                new ForgeMergedPullRequest("PR-9", 9, "Land greeting", "https://example.test/9", "agent-up/issue-7", "main", DateTimeOffset.UnixEpoch, "Closes #7", 3),
            ],
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var pulls = await service.ListMergedPullsAsync("github", "acme", "widgets", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(pulls.Single().Number, Is.EqualTo(9));
            Assert.That(pulls.Single().MilestoneNumber, Is.EqualTo(3));
            Assert.That(forge.LastToken, Is.EqualTo("token"));
        });
    }

    [Test]
    public async Task CreateIssue_opensATicketOnTheHost()
    {
        var forge = new StubForgeCapability
        {
            CreatedIssue = new ForgeIssue("I-12", 12, "Follow-up", "Do the rest.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/12"),
        };
        var service = Service(forge);
        await service.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        var created = await service.CreateIssueAsync(
            "github",
            "acme",
            "widgets",
            new ForgeCreateIssueCommand("Follow-up", "Do the rest.", 3),
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(created!.Number, Is.EqualTo(12));
            Assert.That(forge.LastCreateIssue, Is.EqualTo(new ForgeCreateIssueCommand("Follow-up", "Do the rest.", 3)));
        });
    }

    [Test]
    public async Task EpicReadsAreEmptyWithoutATokenOrWhenTheHostCannotBeReached()
    {
        var offline = Service(new StubForgeCapability
        {
            ListEpicsFailure = new HttpRequestException("offline"),
            ListEpicTicketsFailure = new HttpRequestException("offline"),
            ListMergedPullsFailure = new HttpRequestException("offline"),
            CreateIssueFailure = new HttpRequestException("offline"),
        });
        await offline.SaveAsync(Save("bob", "github", "token"), CancellationToken.None);

        Assert.That(await Service().ListEpicsAsync("github", "acme", "widgets", CancellationToken.None), Is.Empty);
        Assert.That(await offline.ListEpicsAsync("github", "acme", "widgets", CancellationToken.None), Is.Empty);
        Assert.That(await offline.ListEpicTicketsAsync("github", "acme", "widgets", 3, CancellationToken.None), Is.Empty);
        Assert.That(await offline.ListMergedPullsAsync("github", "acme", "widgets", CancellationToken.None), Is.Empty);
        Assert.That(await offline.CreateIssueAsync("github", "acme", "widgets", new ForgeCreateIssueCommand("Follow-up", ""), CancellationToken.None), Is.Null);
    }

    private static SaveTaskSourceTokenRequest Save(string workspaceId, string moduleId, string token, string endpoint = "https://github.com")
        => new(workspaceId, moduleId, endpoint, token);

    private static FixedTaskSourceIdentities People()
        => new(new TaskSourcePerson("bob", "Bob"), new TaskSourcePerson("frank", "Frank"));

    private static TaskSourceService Service(
        StubForgeCapability? forge = null,
        MemoryTaskSourceCredentialStore? credentials = null,
        FixedTeam? team = null)
    {
        var packages = new FakeEnabledCapabilityPackages();
        packages.WithForges(forge ?? new StubForgeCapability());
        return new TaskSourceService(
            credentials ?? new MemoryTaskSourceCredentialStore(),
            packages,
            team ?? new FixedTeam(new Dictionary<string, string>(), []),
            People());
    }

    private sealed class FixedTeam(IReadOnlyDictionary<string, string> kindByLogin, IReadOnlyCollection<string> kinds)
        : AgentUp.Server.Features.TaskSource.Interfaces.ITaskSourceTeam
    {
        public Task<AgentUp.Server.Features.TaskSource.Interfaces.TaskSourceTeam> ForAsync(
            string owner,
            string repository,
            CancellationToken cancellationToken)
            => Task.FromResult(new AgentUp.Server.Features.TaskSource.Interfaces.TaskSourceTeam(kindByLogin, kinds));
    }
}
