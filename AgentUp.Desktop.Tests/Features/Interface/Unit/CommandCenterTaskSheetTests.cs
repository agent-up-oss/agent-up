using AgentUp.Desktop.Features.Interface.Controllers;
using AgentUp.Desktop.Features.Interface.Interfaces;
using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.Services;
using AgentUp.Desktop.Features.Interface.ViewModels;
using AgentUp.Desktop.Tests.Support;

namespace AgentUp.Desktop.Tests.Features.Interface.Unit;

[TestFixture]
public sealed class CommandCenterTaskSheetTests
{
    [Test]
    public void Resolve_listsAnEpicsTicketsOpenFirstAndNamesItsManager()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "https://example.test/milestones/1",
            2,
            1,
            Body: "A shopper can start a checkout.",
            Tickets:
            [
                new TaskSourceTicket("I-12", 12, "Remember the cart after leave", "https://example.test/12", State: "closed"),
                new TaskSourceTicket("I-57", 57, "Cart badge lags behind the cart", "https://example.test/57", State: "open", AssigneeLogin: "bob"),
            ]);
        var mia = TeamStandingComposition.Standing("mia", "Mia", role: TeamRoleKind.EpicManager);

        var detail = CommandCenterTaskSheet.Resolve(
            "M-1",
            "example/repository",
            [epic],
            [],
            null,
            [mia],
            [new TaskSourceMember("mia", "Mia", "M")]);

        Assert.Multiple(() =>
        {
            Assert.That(detail!.Kind, Is.EqualTo("epic"));
            Assert.That(detail.Tickets.Select(ticket => ticket.Number), Is.EqualTo(new[] { 57, 12 }));
            Assert.That(detail.Tickets.Select(ticket => ticket.State), Is.EqualTo(new[] { "open", "closed" }));
            Assert.That(detail.Tickets[0].Url, Is.EqualTo("https://example.test/57"));
            Assert.That(detail.Managers.Single().WorkspaceId, Is.EqualTo("mia"));
        });
    }

    [Test]
    public void Resolve_readsTicketStateFromTheHostWhenTheQueueDoesNotHoldIt()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "u",
            1,
            0,
            Tickets: [new TaskSourceTicket("I-57", 57, "Cart badge", "https://example.test/57", State: "open")]);

        var detail = CommandCenterTaskSheet.Resolve("M-1", "example/repository", [epic], [], null, [], null);

        Assert.That(detail!.Tickets.Single().State, Is.EqualTo("open"));
    }

    [Test]
    public void Resolve_aTicketOpensBackToItsEpic()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "u",
            1,
            1,
            Tickets: [new TaskSourceTicket("I-57", 57, "Cart badge", "https://example.test/57", State: "open")]);

        var detail = CommandCenterTaskSheet.Resolve("I-57", "example/repository", [epic], [], null, [], null);

        Assert.Multiple(() =>
        {
            Assert.That(detail!.Kind, Is.EqualTo("issue"));
            Assert.That(detail.Epic!.Id, Is.EqualTo("M-1"));
            Assert.That(detail.Url, Is.EqualTo("https://example.test/57"));
        });
    }

    [Test]
    public async Task Resolve_readsAQueuedIssueAndAnOfferedIssueFromTheQueue()
    {
        var queue = new TaskQueueViewModel(new TaskQueueController(new TaskQueueService(new QueueApi(
            [new QueuedTask("I-44", "example", "repository", 44, "Restock", "https://example.test/44", null, "bob")],
            [new OfferedIssue("I-9", 9, "Open stock", "https://example.test/9", "lucy")]))));
        queue.SelectRepository("github", "example", "repository");
        await queue.ReadAsync();

        var queued = CommandCenterTaskSheet.Resolve("I-44", "example/repository", [], [], queue, [], null);
        var offered = CommandCenterTaskSheet.Resolve("I-9", "example/repository", [], [], queue, [], null);

        Assert.Multiple(() =>
        {
            Assert.That(queued!.Title, Is.EqualTo("#44 · Restock"));
            Assert.That(queued.Meta, Does.Contain("In progress"));
            Assert.That(queued.Url, Is.EqualTo("https://example.test/44"));
            Assert.That(offered!.Title, Is.EqualTo("#9 · Open stock"));
            Assert.That(offered.Meta, Does.Contain("lucy"));
        });
    }

    [Test]
    public void Resolve_readsAReviewRowAndReturnsNullWhenNothingMatches()
    {
        var pull = new TaskSourcePull(
            "42",
            42,
            "Product cards",
            "https://example.test/42",
            [new TaskSourceReview("devReviewer", "reviewing", "hector", null)]);

        var reviewing = CommandCenterTaskSheet.Resolve("42:devReviewer", "example/repository", [], [pull], null, [], null);
        var missing = CommandCenterTaskSheet.Resolve("nope", "example/repository", [], [pull], null, [], null);

        Assert.Multiple(() =>
        {
            Assert.That(reviewing!.Title, Is.EqualTo("#42 · Product cards"));
            Assert.That(reviewing.Meta, Does.Contain("Dev review"));
            Assert.That(reviewing.Meta, Does.Contain("Under review"));
            Assert.That(reviewing.Url, Is.EqualTo("https://example.test/42"));
                Assert.That(missing, Is.Null);
        });
    }

    [Test]
    public void Resolve_wordsAReviewedPmRowAndAWaitingDevRow()
    {
        var pull = new TaskSourcePull(
            "42",
            42,
            "Product cards",
            "u",
            [
                new TaskSourceReview("pmReviewer", "reviewed", "lucy", "Approved"),
                new TaskSourceReview("devReviewer", "waiting", null, null),
            ]);

        var pm = CommandCenterTaskSheet.Resolve("42:pmReviewer", "example/repository", [], [pull], null, [], null);
        var waiting = CommandCenterTaskSheet.Resolve("42:devReviewer", "example/repository", [], [pull], null, [], null);

        Assert.Multiple(() =>
        {
            Assert.That(pm!.Meta, Does.Contain("PM review"));
            Assert.That(pm.Meta, Does.Contain("Reviewed"));
            Assert.That(waiting!.Meta, Does.Contain("Needs a reviewer"));
        });
    }

    [Test]
    public async Task Resolve_guessesTicketStateFromTheQueueWhenTheHostOmitsIt()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "u",
            1,
            1,
            Tickets:
            [
                new TaskSourceTicket("I-57", 57, "Cart badge", "u"),
                new TaskSourceTicket("I-12", 12, "Remember the cart", "u"),
            ]);
        var queue = new TaskQueueViewModel(new TaskQueueController(new TaskQueueService(new QueueApi(
            [new QueuedTask("I-57", "example", "repository", 57, "Cart badge", "u", null, null)],
            []))));
        queue.SelectRepository("github", "example", "repository");
        await queue.ReadAsync();

        var detail = CommandCenterTaskSheet.Resolve("M-1", "example/repository", [epic], [], queue, [], null);

        Assert.That(detail!.Tickets.Select(ticket => (ticket.Number, ticket.State)), Is.EqualTo(new[] { (57, "open"), (12, "closed") }));
    }

    [Test]
    public void Managers_listTheEpicManagersOnTheRepositoryFirst()
    {
        var listed = CommandCenterTaskSheet.Managers(
            [
                TeamStandingComposition.Standing("mia", "Mia", role: TeamRoleKind.EpicManager),
                TeamStandingComposition.Standing("pat", "Pat", role: TeamRoleKind.EpicManager),
            ],
            [new TaskSourceMember("mia", "Mia", "M")]);

        Assert.That(listed.Select(manager => manager.WorkspaceId), Is.EqualTo(new[] { "mia" }));
    }

    [Test]
    public void Managers_fallBackToTheTeamWhenNoneOfThemAreOnTheRepository()
    {
        var listed = CommandCenterTaskSheet.Managers(
            [TeamStandingComposition.Standing("mia", "Mia", role: TeamRoleKind.EpicManager)],
            [new TaskSourceMember("bob", "Bob", "B")]);

        Assert.That(listed.Single().WorkspaceId, Is.EqualTo("mia"));
    }

    private sealed class QueueApi(IReadOnlyList<QueuedTask> queue, IReadOnlyList<OfferedIssue> offered) : ITaskQueueApiProvider
    {
        public Task<IReadOnlyList<QueuedTask>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult(queue);

        public Task<IReadOnlyList<OfferedIssue>> ListIssuesAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OfferedIssue>>([]);

        public Task<IReadOnlyList<OfferedIssue>> ListRepositoryIssuesAsync(
            string moduleId,
            string owner,
            string repository,
            CancellationToken cancellationToken) =>
            Task.FromResult(offered);

        public Task EnqueueAsync(
            string? workspaceId,
            string issueId,
            string? targetWorkspaceId,
            CancellationToken cancellationToken,
            string? moduleId = null,
            string? owner = null,
            string? repository = null) =>
            Task.CompletedTask;

        public Task RemoveAsync(QueuedTask task, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task MoveAsync(QueuedTask task, int index, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task TargetAsync(QueuedTask task, string? workspaceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ReleaseAsync(QueuedTask task, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
