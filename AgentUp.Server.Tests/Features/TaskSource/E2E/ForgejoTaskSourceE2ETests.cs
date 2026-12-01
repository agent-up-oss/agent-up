using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentUp.Capabilities.Forgejo.Features.ForgejoCapability.Services;
using AgentUp.Capabilities.Forgejo.Tests.Support;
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

namespace AgentUp.Server.Tests.Features.TaskSource.E2E;

[TestFixture]
[Category("ForgejoE2E")]
[NonParallelizable]
[Timeout(180_000)]
[CancelAfter(180_000)]
public sealed class ForgejoTaskSourceE2ETests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [OneTimeTearDown]
    public Task StopHost() => ForgejoLiveHost.StopSharedAsync();

    [Test]
    public async Task Get_epicsAndTicketsAreTheLiveMilestoneAndItsIssues()
    {
        var live = await ForgejoLiveHost.SharedAsync(CancellationToken.None);
        var repo = await live.CreateRepositoryAsync(UniqueName("source"), CancellationToken.None);
        var milestone = await live.CreateMilestoneAsync(
            repo.Name,
            "Checkout that never forgets",
            "A shopper can leave and come back.",
            CancellationToken.None);
        await live.CreateIssueAsync(repo.Name, "Cart badge", "lags", ForgejoLiveHost.Owner, milestone, CancellationToken.None);
        var closed = await live.CreateIssueAsync(
            repo.Name,
            "Remember the cart",
            "already done",
            null,
            milestone,
            CancellationToken.None);
        await live.CloseIssueAsync(repo.Name, closed, CancellationToken.None);
        await using var host = await HostAsync(live);

        var saved = await host.Client.PutAsJsonAsync(
            "/api/task-source",
            new SaveTaskSourceTokenRequest("bob", ForgejoForgeCapability.PackageId, live.Origin, live.Token),
            Json);
        var savedBody = await saved.Content.ReadAsStringAsync();
        var epics = await host.Client.GetFromJsonAsync<ForgeEpic[]>(
            $"/api/task-source/epics?moduleId=forgejo&owner={repo.Owner}&repository={repo.Name}",
            Json);
        var tickets = await host.Client.GetFromJsonAsync<JsonElement[]>(
            $"/api/task-source/epics/{milestone}/tickets?moduleId=forgejo&owner={repo.Owner}&repository={repo.Name}",
            Json);

        Assert.Multiple(() =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK), savedBody);
            var epic = epics!.Single(item => item.Title == "Checkout that never forgets" && item.Kind == "milestone");
            Assert.That(epic.Number, Is.EqualTo(milestone));
            Assert.That(epic.Url, Does.Contain($"/{repo.Owner}/{repo.Name}/milestone/"));
            Assert.That(epics.Select(item => item.Title), Does.Not.Contain("Cart badge"));
            Assert.That(tickets!.Select(ticket => ticket.GetProperty("title").GetString()), Is.EquivalentTo(new[] { "Cart badge", "Remember the cart" }));
            Assert.That(tickets.Select(ticket => ticket.GetProperty("url").GetString()), Has.All.Contain($"{live.Origin}/{repo.Owner}/{repo.Name}/issues/"));
            Assert.That(tickets.Single(ticket => ticket.GetProperty("title").GetString() == "Cart badge").GetProperty("state").GetString(), Is.EqualTo("open"));
            Assert.That(tickets.Single(ticket => ticket.GetProperty("title").GetString() == "Remember the cart").GetProperty("state").GetString(), Is.EqualTo("closed"));
        });
    }

    private static async Task<Host> HostAsync(ForgejoLiveHost live)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = ["--urls=http://127.0.0.1:0"] });
        builder.Services.AddControllers().AddApplicationPart(typeof(TaskSourceHttpController).Assembly);
        var directory = Path.Join(Path.GetTempPath(), $"task-source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var credentials = new JsonTaskSourceCredentialStore(directory);
        builder.Services.AddSingleton<IEnabledCapabilityPackages>(new FakeEnabledCapabilityPackages().WithForges(live.Capability()));
        builder.Services.AddSingleton<ITaskSourceCredentialStore>(credentials);
        builder.Services.AddSingleton<ITaskSourceIdentities>(new FixedTaskSourceIdentities(new TaskSourcePerson("bob", "Bob")));
        builder.Services.AddSingleton<ITaskSourceTeam>(new EmptyTaskSourceTeam());
        builder.Services.AddSingleton<TaskSourceService>();
        builder.Services.AddSingleton<TaskSourceController>();
        var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        return new Host(app, new HttpClient { BaseAddress = new Uri(app.Urls.First()) }, directory);
    }

    private static string UniqueName(string prefix)
        => $"src-{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private sealed record Host(WebApplication App, HttpClient Client, string Directory) : IAsyncDisposable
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
