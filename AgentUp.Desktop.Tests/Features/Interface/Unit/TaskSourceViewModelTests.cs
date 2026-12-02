using AgentUp.Desktop.Features.Interface.Controllers;
using AgentUp.Desktop.Features.Interface.Interfaces;
using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.Services;
using AgentUp.Desktop.Features.Interface.ViewModels;

namespace AgentUp.Desktop.Tests.Features.Interface.Unit;

[TestFixture]
public sealed class TaskSourceViewModelTests
{
    [Test]
    public void InitialsReadTheWayPeopleExpectThemOnARoundBanner()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TaskSourceMember.InitialsFrom("Ann Lee"), Is.EqualTo("AL"));
            Assert.That(TaskSourceMember.InitialsFrom("bob"), Is.EqualTo("B"));
            Assert.That(TaskSourceMember.InitialsFrom("_"), Is.EqualTo(""));
            Assert.That(TaskSourceMember.InitialsFrom("𠮷 野家"), Is.EqualTo("𠮷野"));
        });
    }

    [Test]
    public async Task LoadAsync_showsWhichMemberIsConnected()
    {
        var source = ViewModel(new FakeTaskSourceApi { State = Connected() });

        await source.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(source.IsConnected("bob", "github"), Is.True);
            Assert.That(source.Error, Is.Null);
            Assert.That(source.DetailFor("bob", "github"), Does.Contain("GitHub"));
            Assert.That(source.EndpointFor("bob", "github"), Is.EqualTo("https://github.com"));
            Assert.That(source.IsConnected("bob", "forgejo"), Is.False);
            Assert.That(source.EndpointFor("frank", "forgejo"), Is.EqualTo(""));
            Assert.That(source.IdentityFor("bob")!.Initials, Is.EqualTo("BO"));
        });
    }

    [Test]
    public async Task SaveAsync_sendsTheMembersTokenAndDoesNotKeepIt()
    {
        var api = new FakeTaskSourceApi { State = Connected(false) };
        var source = ViewModel(api);

        await source.SaveAsync("bob", "github", " https://github.com ", " secret-token ");

        Assert.Multiple(() =>
        {
            Assert.That(api.Saved, Is.EqualTo(("bob", "github", "https://github.com", "secret-token")));
            Assert.That(source.DetailFor("bob", "github"), Does.Not.Contain("secret-token"));
            Assert.That(source.IsConnected("bob", "github"), Is.True);
            Assert.That(source.EndpointFor("bob", "github"), Is.EqualTo("https://github.com"));
        });
    }

    [Test]
    public async Task SaveAsync_showsTheServersReasonWhenTheTokenIsRefused()
    {
        var source = ViewModel(new FakeTaskSourceApi { Failure = new HttpRequestException("The token cannot read pull requests.") });

        await source.SaveAsync("bob", "github", "https://github.com", "narrow");

        Assert.Multiple(() =>
        {
            Assert.That(source.HasError, Is.True);
            Assert.That(source.DetailFor("bob", "github"), Does.Contain("pull requests"));
        });
    }

    [Test]
    public async Task ForgetAsync_dropsThatMember()
    {
        var api = new FakeTaskSourceApi { State = Connected() };
        var source = ViewModel(api);
        await source.LoadAsync();

        await source.ForgetAsync("bob");

        Assert.Multiple(() =>
        {
            Assert.That(api.Forgotten, Is.EqualTo("bob"));
            Assert.That(source.IsConnected("bob", "github"), Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_showsTheServersReasonWhenTheReadFails()
    {
        var source = ViewModel(new FakeTaskSourceApi { Failure = new HttpRequestException("offline") });

        await source.LoadAsync();

        Assert.That(source.HasError, Is.True);
        Assert.That(source.DetailFor("bob", "github"), Does.Contain("offline"));
    }

    [Test]
    public async Task ForgetAsync_showsTheServersReasonWhenTheHostCannotBeForgotten()
    {
        var source = ViewModel(new FakeTaskSourceApi { Failure = new HttpRequestException("offline") });

        await source.ForgetAsync("bob");

        Assert.That(source.HasError, Is.True);
        Assert.That(source.DetailFor("bob", "github"), Does.Contain("offline"));
    }

    [Test]
    public async Task LoadRepositoriesAsync_showsTheServersReasonWhenTheListFails()
    {
        var source = ViewModel(new FakeTaskSourceApi { RepositoryFailure = new HttpRequestException("offline") });

        await source.LoadRepositoriesAsync();

        Assert.That(source.HasError, Is.True);
        Assert.That(source.DetailFor("bob", "github"), Does.Contain("offline"));
    }

    [Test]
    public void DetailFor_fallsBackWhenNoMemberIsLoaded()
    {
        var source = ViewModel(new FakeTaskSourceApi());

        Assert.That(source.DetailFor("bob", "github"), Does.Contain("Add a workspace"));
        Assert.That(source.EndpointFor("bob", "github"), Is.EqualTo("https://github.com"));
        Assert.That(source.IsConnected("bob", "github"), Is.False);
    }

    [Test]
    public async Task LoadAsync_showsTheServersReasonWhenTheReadTimesOut()
    {
        var source = ViewModel(new FakeTaskSourceApi { Failure = new TaskCanceledException("timed out") });

        await source.LoadAsync();

        Assert.That(source.HasError, Is.True);
        Assert.That(source.DetailFor("bob", "github"), Does.Contain("timed out"));
    }

    [Test]
    public async Task PullsAsync_asksTheNamedRepository()
    {
        var pulls = new[] { new TaskSourcePull("42", 42, "Product cards", "u", []) };
        var source = ViewModel(new FakeTaskSourceApi { Pulls = pulls });

        var listed = await source.PullsAsync("github", "example", "repository");

        Assert.That(listed.Single().Number, Is.EqualTo(42));
    }

    [Test]
    public async Task EpicsAsync_asksTheNamedRepository()
    {
        var epics = new[] { new TaskSourceEpic("M-1", 1, "Checkout", "u", 2, 1) };
        var source = ViewModel(new FakeTaskSourceApi { Epics = epics });

        var listed = await source.EpicsAsync("github", "example", "repository");

        Assert.That(listed.Single().Title, Is.EqualTo("Checkout"));
    }

    [Test]
    public async Task TicketsAsync_asksForTheTicketsHangingOffThatEpic()
    {
        var tickets = new[] { new TaskSourceTicket("I-57", 57, "Cart badge", "u", State: "open") };
        var source = ViewModel(new FakeTaskSourceApi { Tickets = tickets });

        var listed = await source.TicketsAsync("github", "example", "repository", 1);

        Assert.That(listed.Single().Number, Is.EqualTo(57));
    }

    [Test]
    public async Task RepositoriesLoadFromTheStoredTokens()
    {
        var source = ViewModel(new FakeTaskSourceApi
        {
            State = Connected(),
            Repositories = [new TaskSourceRepository("github", "example", "repository")],
        });

        await source.LoadRepositoriesAsync();

        Assert.That(source.Repositories.Single().Name, Is.EqualTo("repository"));
    }

    private static TaskSource Connected(bool bob = true) => new(
    [
        new TaskSourceIdentity(
            "bob",
            "Bob",
            "BO",
            bob ? "github" : null,
            bob,
            bob ? "Reading repositories and pull requests from GitHub." : "Paste a token for Bob.",
            bob ? "https://github.com" : null),
        new TaskSourceIdentity("frank", "Frank", "FR", null, false, "Paste a token for Frank."),
    ]);

    private static TaskSourceViewModel ViewModel(ITaskSourceApiProvider api)
        => new(new TaskSourceController(new TaskSourceService(api)));

    private sealed class FakeTaskSourceApi : ITaskSourceApiProvider
    {
        public TaskSource? State { get; set; }

        public IReadOnlyList<TaskSourceRepository> Repositories { get; init; } = [];

        public IReadOnlyList<TaskSourcePull> Pulls { get; init; } = [];

        public IReadOnlyList<TaskSourceEpic> Epics { get; init; } = [];

        public IReadOnlyList<TaskSourceTicket> Tickets { get; init; } = [];

        public Exception? Failure { get; init; }

        public Exception? RepositoryFailure { get; init; }

        public (string Workspace, string Module, string Endpoint, string Token)? Saved { get; private set; }

        public string? Forgotten { get; private set; }

        public Task<TaskSource?> ReadAsync(CancellationToken cancellationToken)
            => Failure is null ? Task.FromResult(State) : Task.FromException<TaskSource?>(Failure);

        public Task<TaskSource?> SaveAsync(
            string workspaceId,
            string moduleId,
            string endpointUrl,
            string token,
            CancellationToken cancellationToken)
        {
            if (Failure is not null)
                return Task.FromException<TaskSource?>(Failure);
            Saved = (workspaceId, moduleId, endpointUrl, token);
            State = Connected();
            return Task.FromResult<TaskSource?>(State);
        }

        public Task<TaskSource?> ForgetAsync(string workspaceId, CancellationToken cancellationToken)
        {
            if (Failure is not null)
                return Task.FromException<TaskSource?>(Failure);
            Forgotten = workspaceId;
            State = Connected(false);
            return Task.FromResult<TaskSource?>(State);
        }

        public Task<IReadOnlyList<TaskSourceRepository>> ListRepositoriesAsync(CancellationToken cancellationToken)
            => RepositoryFailure is not null
                ? Task.FromException<IReadOnlyList<TaskSourceRepository>>(RepositoryFailure)
                : Task.FromResult(Repositories);

        public Task<IReadOnlyList<TaskSourcePull>> ListPullsAsync(
            string moduleId,
            string owner,
            string repository,
            CancellationToken cancellationToken)
            => Task.FromResult(Pulls);

        public Task<IReadOnlyList<TaskSourceEpic>> ListEpicsAsync(
            string moduleId,
            string owner,
            string repository,
            CancellationToken cancellationToken)
            => Task.FromResult(Epics);

        public Task<IReadOnlyList<TaskSourceTicket>> ListEpicTicketsAsync(
            string moduleId,
            string owner,
            string repository,
            int epicNumber,
            CancellationToken cancellationToken)
            => Task.FromResult(Tickets);
    }
}
