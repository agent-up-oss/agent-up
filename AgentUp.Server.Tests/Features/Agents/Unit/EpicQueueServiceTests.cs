using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Services;
using AgentUp.Server.Features.TaskSource.Controllers;
using AgentUp.Server.Features.TaskSource.DTOs;
using AgentUp.Server.Features.TaskSource.Interfaces;
using AgentUp.Server.Features.TaskSource.Models;
using AgentUp.Server.Features.TaskSource.Services;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class EpicQueueServiceTests
{
    [Test]
    public async Task Declined_task_survives_a_temporary_failure_reading_its_epic_tickets()
    {
        var tasks = new TaskQueueService(new MemoryTaskQueueStore());
        tasks.Enqueue(new QueuedTask("I-7", "acme", "widgets", 7, "Say Ahoy", "", "https://example.test/7", DateTimeOffset.UnixEpoch,
            Stage: TaskStage.Declined, Proposal: new TaskProposal("9", "https://example.test/9", "topic", "main", 10), DeclineClosed: true));
        var host = await HostAsync(TeamMemberKind.EpicManager, [], issuesFailure: new HttpRequestException("offline"), tasks: tasks);

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
        Assert.That(tasks.Declined(), Has.Count.EqualTo(1));
        Assert.That(host.Store.Receipts(), Is.Empty);
    }

    [Test]
    public async Task Declined_task_queues_one_epic_rewrite_assessment_and_stays_assessed()
    {
        var tasks = new TaskQueueService(new MemoryTaskQueueStore());
        tasks.Enqueue(new QueuedTask("I-7", "acme", "widgets", 7, "Say Ahoy", "", "https://example.test/7", DateTimeOffset.UnixEpoch,
            Stage: TaskStage.Declined, Proposal: new TaskProposal("9", "https://example.test/9", "topic", "main", 10),
            DeclineReason: "Submission limit reached", DeclineClosed: true));
        var host = await HostAsync(TeamMemberKind.EpicManager, [], [Ticket(7, 3)], tasks: tasks);
        var work = await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);
        Assert.That(work.Single().Body, Does.Contain("split").And.Contain("10 submissions").And.Contain("Do not retry"));
        host.Queue.Complete(work.Single().Id);
        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
        Assert.That(host.Store.Receipts().Single().Outcome, Is.EqualTo("declined"));
    }

    [Test]
    public async Task ListAwaiting_isEmptyForAMemberWhoIsNotAnEpicManager()
    {
        var host = await HostAsync(TeamMemberKind.Author, [Landed(3)]);

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_isEmptyWhenTheManagerHasNoHostToken()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(3)], connect: false);

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_queuesAnEpicWhenAMergedPullCarriesItsMilestone()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(3)]);

        var awaiting = await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(awaiting.Single().Id, Is.EqualTo("epic:acme/widgets#3:pr:9"));
            Assert.That(awaiting.Single().Number, Is.EqualTo(3));
            Assert.That(awaiting.Single().Title, Is.EqualTo("Checkout"));
            Assert.That(awaiting.Single().Body, Does.Contain("Never forget."));
            Assert.That(awaiting.Single().Body, Does.Contain("pull request #9"));
        });
    }

    [Test]
    public async Task ListAwaiting_findsTheEpicFromTheTicketAMergedPullClosed()
    {
        var host = await HostAsync(
            TeamMemberKind.EpicManager,
            [Landed(null, "Fixes #7", "agent-up/issue-7")],
            [Ticket(7, 3)]);

        var awaiting = await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);

        Assert.That(awaiting.Single().Id, Is.EqualTo("epic:acme/widgets#3:pr:9"));
    }

    [Test]
    public async Task ListAwaiting_doesNotQueueTheSameMergedPullTwice()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(3)]);
        await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);

        var awaiting = await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);

        Assert.That(awaiting.Select(item => item.Id), Is.EqualTo(new[] { "epic:acme/widgets#3:pr:9" }));
    }

    [Test]
    public async Task ListAwaiting_skipsAPullAlreadyAssessed()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(3)]);
        var awaiting = await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None);

        host.Queue.Complete(awaiting.Single().Id);

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_skipsAPullWhoseMilestoneIsUnknown()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(99)]);

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task TryTake_holdsTheEpicForThatManagerOnly()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, [Landed(3)]);
        var id = (await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None)).Single().Id;

        Assert.That(await host.Queue.TryTakeAsync(host.WorkspaceId, id, CancellationToken.None), Is.True);
        Assert.That(host.Queue.Held(host.WorkspaceId)!.Number, Is.EqualTo(3));
        Assert.That(await host.Queue.TryTakeAsync("other", id, CancellationToken.None), Is.False);
        Assert.That(await host.Queue.TryTakeAsync(host.WorkspaceId, "missing", CancellationToken.None), Is.False);
    }

    [Test]
    public async Task Complete_ignoresAnEpicThatIsNotQueued()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, []);

        host.Queue.Complete("missing");

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_isEmptyWhenTheHostCannotListRepositories()
    {
        var host = await HostAsync(
            TeamMemberKind.EpicManager,
            [Landed(3)],
            repositoriesFailure: new HttpRequestException("offline"));

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_skipsARepositoryWhoseEpicsCannotBeRead()
    {
        var host = await HostAsync(
            TeamMemberKind.EpicManager,
            [Landed(3)],
            epicsFailure: new HttpRequestException("offline"));

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ListAwaiting_skipsAClosedTicketWhenIssuesCannotBeRead()
    {
        var host = await HostAsync(
            TeamMemberKind.EpicManager,
            [Landed(null, "Fixes #7", "agent-up/issue-7")],
            [Ticket(7, 3)],
            issuesFailure: new HttpRequestException("offline"));

        Assert.That(await host.Queue.ListAwaitingAsync(host.WorkspaceId, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task Replace_dropsThisManagersWorkAndKeepsAnotherHolders()
    {
        var host = await HostAsync(TeamMemberKind.EpicManager, []);
        host.Store.Save(
        [
            new EpicWorkItem("epic:acme/widgets#3:pr:9", "github", "acme", "widgets", 3, "Checkout", "", "https://example.test/3", 9, host.WorkspaceId),
            new EpicWorkItem("epic:acme/widgets#4:pr:11", "github", "acme", "widgets", 4, "Search", "", "https://example.test/4", 11, "other"),
        ]);

        host.Queue.Replace(host.WorkspaceId, []);

        Assert.Multiple(() =>
        {
            Assert.That(host.Queue.Held(host.WorkspaceId), Is.Null);
            Assert.That(host.Queue.Held("other")!.Number, Is.EqualTo(4));
        });
    }

    private static async Task<Host> HostAsync(
        TeamMemberKind kind,
        IReadOnlyList<ForgeMergedPullRequest> pulls,
        IReadOnlyList<ForgeIssue>? issues = null,
        bool connect = true,
        Exception? repositoriesFailure = null,
        Exception? epicsFailure = null,
        Exception? issuesFailure = null,
        TaskQueueService? tasks = null)
    {
        var workspaces = new WorkspaceQueryController(ServerTestComposition.CreateRegistry());
        var workspace = await workspaces.RegisterAsync(ServerDomain.Workspace().Build());
        var settings = new InMemoryAgentWorkspaceSettingsRepository();
        settings.Save(JsonAgentWorkspaceSettingsRepository.Empty(workspace.Id) with { Member = kind });
        var forge = new StubForgeCapability
        {
            Repositories = [new ForgeRepository("acme", "widgets")],
            Epics = [new ForgeEpic("M-3", 3, "Checkout", "Never forget.", "https://example.test/3", "open", 2, 1)],
            MergedPulls = pulls,
            Issues = issues ?? [],
            ListRepositoriesFailure = repositoriesFailure,
            ListEpicsFailure = epicsFailure,
            ListIssuesFailure = issuesFailure,
        };
        var packages = new FakeEnabledCapabilityPackages().WithForges(forge);
        var source = new TaskSourceService(
            new MemoryTaskSourceCredentialStore(),
            packages,
            new EmptyTaskSourceTeam(),
            new FixedTaskSourceIdentities(new TaskSourcePerson(workspace.Id, "Mia")));
        if (connect)
        {
            var saved = await source.SaveAsync(
                new SaveTaskSourceTokenRequest(workspace.Id, "github", "https://github.com", "token"),
                CancellationToken.None);
            Assert.That(saved.StatusCode, Is.EqualTo(200), saved.Body?.ToString());
        }

        var store = new MemoryEpicWorkStore();
        return new Host(new EpicQueueService(store, new TaskSourceController(source), settings, tasks), store, workspace.Id);
    }

    private static ForgeMergedPullRequest Landed(int? milestone, string body = "Closes #7", string head = "feature") =>
        new("PR-9", 9, "Land greeting", "https://example.test/9", head, "main", DateTimeOffset.UnixEpoch, body, milestone);

    private static ForgeIssue Ticket(int number, int milestone) =>
        new($"I-{number}", number, "Say Ahoy", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, $"https://example.test/{number}", MilestoneNumber: milestone);

    private sealed record Host(EpicQueueService Queue, MemoryEpicWorkStore Store, string WorkspaceId);
}
