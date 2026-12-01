using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.Capabilities.Interfaces;
using AgentUp.Server.Features.TaskSource.Controllers;
using AgentUp.Server.Features.TaskSource.DTOs;
using AgentUp.Server.Features.TaskSource.Interfaces;
using AgentUp.Server.Features.TaskSource.Models;
using AgentUp.Server.Features.TaskSource.Providers;
using AgentUp.Server.Features.TaskSource.Services;
using AgentUp.Server.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace AgentUp.Server.Tests.Features.TaskSource.HTTP;

[TestFixture]
public sealed class TaskSourceHttpTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Test]
    public async Task Get_listsEachTeamMemberAndDoesNotIncludeAToken()
    {
        await using var host = await HostAsync();

        var body = await host.Client.GetStringAsync("/api/task-source");
        var source = JsonSerializer.Deserialize<TaskSourceDto>(body, Json);

        Assert.Multiple(() =>
        {
            Assert.That(source!.Identities.Select(identity => identity.WorkspaceId), Is.EqualTo(new[] { "bob" }));
            Assert.That(body, Does.Not.Contain("secret-token"));
        });
    }

    [Test]
    public async Task Put_storesATokenThatCanReadPullRequestsAndDoesNotEchoIt()
    {
        await using var host = await HostAsync();

        var response = await host.Client.PutAsJsonAsync("/api/task-source", new SaveTaskSourceTokenRequest("bob", "github", "https://github.com", "secret-token"), Json);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(body, Does.Not.Contain("secret-token"));
            Assert.That(host.Credentials.Read("bob")?.Token, Is.EqualTo("secret-token"));
            Assert.That(host.Credentials.Read("bob")?.EndpointUrl, Is.EqualTo("https://github.com"));
            Assert.That(body, Does.Contain("\"endpointUrl\":\"https://github.com\""));
            Assert.That(body, Does.Contain("\"workspaceId\":\"bob\""));
        });
    }

    [Test]
    public async Task Put_refusesATokenWithoutAHostUrl()
    {
        await using var host = await HostAsync();

        var response = await host.Client.PutAsJsonAsync("/api/task-source", new SaveTaskSourceTokenRequest("bob", "github", " ", "secret-token"), Json);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(body, Does.Contain("host URL"));
            Assert.That(host.Credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task Put_refusesATokenThatCannotReadPullRequests()
    {
        await using var host = await HostAsync(new ForgeTokenAccess(true, false, "The token cannot read pull requests."));

        var response = await host.Client.PutAsJsonAsync("/api/task-source", new SaveTaskSourceTokenRequest("bob", "github", "https://github.com", "narrow"), Json);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(body, Does.Contain("pull requests"));
            Assert.That(host.Credentials.Read("bob"), Is.Null);
        });
    }

    [Test]
    public async Task Delete_forgetsOneMember()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("github-token", "https://github.com", "github"));
        host.Credentials.Write("frank", new TaskSourceCredential("forgejo-token", "https://git.example.test", "forgejo"));

        var response = await host.Client.DeleteAsync("/api/task-source/bob");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(host.Credentials.Read("bob"), Is.Null);
            Assert.That(host.Credentials.Read("frank")?.Token, Is.EqualTo("forgejo-token"));
        });
    }

    [Test]
    public async Task Delete_forgetsEveryMember()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("github-token", "https://github.com", "github"));

        var response = await host.Client.DeleteAsync("/api/task-source");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(host.Credentials.Read("bob"), Is.Null);
    }

    [Test]
    public async Task Get_repositoriesAndIssuesAndPullsUseTheStoredToken()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("token", "https://github.com", "github"));

        var repositories = await host.Client.GetFromJsonAsync<TaskSourceRepositoryDto[]>("/api/task-source/repositories", Json);
        var issues = await host.Client.GetFromJsonAsync<JsonElement>(
            "/api/task-source/issues?moduleId=github&owner=acme&repository=widgets", Json);
        var pulls = await host.Client.GetFromJsonAsync<TaskSourcePullDto[]>(
            "/api/task-source/pulls?moduleId=github&owner=acme&repository=widgets", Json);

        Assert.Multiple(() =>
        {
            Assert.That(repositories!.Single().Name, Is.EqualTo("widgets"));
            Assert.That(repositories.Single().Members!.Single().WorkspaceId, Is.EqualTo("bob"));
            Assert.That(issues.GetArrayLength(), Is.EqualTo(1));
            Assert.That(issues[0].GetProperty("assigneeLogin").GetString(), Is.EqualTo("bob"));
            Assert.That(pulls!.Single().Reviews.Single().Standing, Is.EqualTo("reviewing"));
        });
    }

    [Test]
    public async Task Get_issuesCarryLabelsAuthorAndCommentsAndTheConversationIsReadByNumber()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("token", "https://github.com", "github"));

        var issues = await host.Client.GetFromJsonAsync<JsonElement>(
            "/api/task-source/issues?moduleId=github&owner=acme&repository=widgets", Json);
        var comments = await host.Client.GetFromJsonAsync<JsonElement>(
            "/api/task-source/comments?moduleId=github&owner=acme&repository=widgets&number=7", Json);

        Assert.Multiple(() =>
        {
            Assert.That(issues[0].GetProperty("labels")[0].GetProperty("name").GetString(), Is.EqualTo("bug"));
            Assert.That(issues[0].GetProperty("labels")[0].GetProperty("color").GetString(), Is.EqualTo("d73a4a"));
            Assert.That(issues[0].GetProperty("author").GetString(), Is.EqualTo("mia"));
            Assert.That(issues[0].GetProperty("comments").GetInt32(), Is.EqualTo(1));
            Assert.That(comments[0].GetProperty("author").GetString(), Is.EqualTo("mia"));
            Assert.That(comments[0].GetProperty("body").GetString(), Is.EqualTo("Seen it."));
        });
    }

    [Test]
    public async Task Get_epicsUseTheStoredToken()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("token", "https://github.com", "github"));

        var epics = await host.Client.GetFromJsonAsync<ForgeEpic[]>(
            "/api/task-source/epics?moduleId=github&owner=acme&repository=widgets", Json);

        Assert.Multiple(() =>
        {
            Assert.That(epics!.Single().Number, Is.EqualTo(3));
            Assert.That(epics.Single().Kind, Is.EqualTo("milestone"));
            Assert.That(epics.Single().Title, Is.EqualTo("Checkout"));
        });
    }

    [Test]
    public async Task Get_epicTicketsAreTheIssuesHangingOffThatEpic()
    {
        await using var host = await HostAsync();
        host.Credentials.Write("bob", new TaskSourceCredential("token", "https://github.com", "github"));

        var tickets = await host.Client.GetFromJsonAsync<JsonElement[]>(
            "/api/task-source/epics/3/tickets?moduleId=github&owner=acme&repository=widgets", Json);

        Assert.Multiple(() =>
        {
            Assert.That(tickets!.Single().GetProperty("number").GetInt32(), Is.EqualTo(7));
            Assert.That(tickets.Single().GetProperty("title").GetString(), Is.EqualTo("Cart badge"));
            Assert.That(tickets.Single().GetProperty("url").GetString(), Is.EqualTo("https://example.test/7"));
            Assert.That(tickets.Single().GetProperty("state").GetString(), Is.EqualTo("open"));
        });
    }

    private static async Task<Host> HostAsync(ForgeTokenAccess? access = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = ["--urls=http://127.0.0.1:0"] });
        builder.Services.AddControllers().AddApplicationPart(typeof(TaskSourceHttpController).Assembly);

        var directory = Path.Join(Path.GetTempPath(), $"task-source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var credentials = new JsonTaskSourceCredentialStore(directory);
        var forge = new StubForgeCapability
        {
            TokenAccess = access ?? new ForgeTokenAccess(true, true, null),
            Repositories = [new ForgeRepository("acme", "widgets")],
            Issues = [new ForgeIssue("I-7", 7, "Cart badge", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/7", "bob", [new ForgeLabel("bug", "d73a4a")], "mia", 1, 3, "open")],
            Comments = [new ForgeComment("c1", "mia", "Seen it.", DateTimeOffset.UnixEpoch, "https://example.test/7#c1")],
            PullRequests = [new ForgePullRequest("42", 42, "Product cards", "https://example.test/42", ["hector"], [])],
            Epics = [new ForgeEpic("M-3", 3, "Checkout", "Never forget.", "https://example.test/3", "open", 2, 1)],
        };
        builder.Services.AddSingleton<IEnabledCapabilityPackages>(new FakeEnabledCapabilityPackages().WithForges(forge));
        builder.Services.AddSingleton<ITaskSourceCredentialStore>(credentials);
        builder.Services.AddSingleton<ITaskSourceIdentities>(new FixedTaskSourceIdentities(new TaskSourcePerson("bob", "Bob")));
        builder.Services.AddSingleton<ITaskSourceTeam>(new FixedTeam());
        builder.Services.AddSingleton<TaskSourceService>();
        builder.Services.AddSingleton<TaskSourceController>();

        var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        return new Host(app, new HttpClient { BaseAddress = new Uri(app.Urls.First()) }, directory, credentials);
    }

    private sealed class FixedTeam : ITaskSourceTeam
    {
        public Task<TaskSourceTeam> ForAsync(string owner, string repository, CancellationToken cancellationToken)
            => Task.FromResult(new TaskSourceTeam(new Dictionary<string, string> { ["hector"] = "devReviewer" }, ["devReviewer"]));
    }

    private sealed record Host(WebApplication App, HttpClient Client, string Directory, JsonTaskSourceCredentialStore Credentials) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            if (System.IO.Directory.Exists(Directory))
                System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
