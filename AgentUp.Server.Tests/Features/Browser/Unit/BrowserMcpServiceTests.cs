using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Applications.DTOs;
using AgentUp.Server.Features.Audit.Controllers;
using AgentUp.Server.Features.Audit.Interfaces;
using AgentUp.Server.Features.Audit.Services;
using AgentUp.Browser.Streaming.Models;
using AgentUp.Browser.Streaming;
using AgentUp.Server.Features.Browser.Services;
using AgentUp.Server.Features.Ports.DTOs;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Features.Workspaces.DTOs;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace AgentUp.Server.Tests.Features.Browser.Unit;

[TestFixture]
public sealed class BrowserMcpServiceTests
{
    [Test]
    public async Task ClickAsync_ReturnsBrowserStateData()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var state = "{\"url\":\"http://localhost:3000\",\"interactive\":[]}";
        var resultTask = service.ClickAsync("workspace", "#save", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);

        store.CompleteCommand(new BrowserCommandResultDto(command!.CommandId, true, state, null));

        var result = await resultTask;

        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Data, Is.EqualTo(state));
        var evt = events.Events.Single();
        Assert.Multiple(() =>
        {
            Assert.That(evt.Action, Is.EqualTo("browser_click"));
            Assert.That(evt.Details["pageUrl"], Is.EqualTo("http://localhost:3000"));
            Assert.That(evt.Details["interactiveCount"], Is.EqualTo("0"));
            Assert.That(evt.Details.ContainsKey("data"), Is.False);
        });
    }

    [Test]
    public async Task WaitForSelectorAsync_UsesCallerTimeoutForDispatchedCommand()
    {
        var store = new BrowserSessionStore();
        var service = Service(store);
        var resultTask = service.WaitForSelectorAsync("workspace", "#ready", 60_000, CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        Assert.That(command!.TimeoutMs, Is.EqualTo(60_000));

        store.CompleteCommand(new BrowserCommandResultDto(command.CommandId, true, "{}", null));
        var result = await resultTask;

        Assert.That(result.Succeeded, Is.True);
    }

    [Test]
    public async Task ScreenshotAsync_ReturnsInlineImageAndAuditArtifact()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var image = Convert.ToBase64String([1, 2, 3]);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        var screenshot = new BrowserScreenshotResultDto(
            "http://localhost:3000",
            "image/png",
            image,
            1280,
            720);

        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(screenshot),
            null));

        var result = await resultTask;
        var data = JsonSerializer.SerializeToElement(result.Data);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True);
            Assert.That(data.TryGetProperty("imageBase64", out _), Is.False);
            Assert.That(data.GetProperty("artifactId").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(events.Events.Single().Action, Is.EqualTo("browser_screenshot"));
        });
    }

    [Test]
    public async Task ScreenshotCallToolResultAsync_ReturnsImageBlockAndMetadataWithoutInlineBase64()
    {
        var store = new BrowserSessionStore();
        var service = Service(store);
        var imageBytes = new byte[] { 1, 2, 3 };
        var resultTask = service.ScreenshotCallToolResultAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);

        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(new BrowserScreenshotResultDto(
                "http://localhost:3000",
                "image/png",
                Convert.ToBase64String(imageBytes),
                800,
                450)),
            null));

        var result = await resultTask;
        var image = result.Content.OfType<ModelContextProtocol.Protocol.ImageContentBlock>().Single();
        var metadata = result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Single();
        using var document = JsonDocument.Parse(metadata.Text);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsError, Is.Not.True);
            Assert.That(result.StructuredContent, Is.Null);
            Assert.That(image.MimeType, Is.EqualTo("image/png"));
            Assert.That(image.DecodedData.ToArray(), Is.EqualTo(imageBytes));
            Assert.That(document.RootElement.TryGetProperty("imageBase64", out _), Is.False);
            Assert.That(document.RootElement.GetProperty("artifactId").GetString(), Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task ScreenshotAsync_RejectsOversizedInlineImage()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var image = Convert.ToBase64String(new byte[(220 * 1024) + 1]);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(new BrowserScreenshotResultDto(
                "http://localhost:3000",
                "image/png",
                image,
                1280,
                720)),
            null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("inline image was larger"));
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task ScreenshotAsync_AllowsImageAtInlineSizeLimit()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var image = Convert.ToBase64String(new byte[220 * 1024]);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(new BrowserScreenshotResultDto(
                "http://localhost:3000",
                "image/png",
                image,
                1280,
                720)),
            null));

        var result = await resultTask;
        var data = JsonSerializer.SerializeToElement(result.Data);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True);
            Assert.That(data.GetProperty("sizeBytes").GetInt32(), Is.EqualTo(220 * 1024));
            Assert.That(events.Events.Single().Action, Is.EqualTo("browser_screenshot"));
        });
    }

    [Test]
    public async Task ScreenshotAsync_ReturnsFailureForMalformedScreenshotPayload()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(command!.CommandId, true, "{", null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("invalid image data"));
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task ScreenshotAsync_ReturnsFailureForMalformedBase64Image()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(new BrowserScreenshotResultDto(
                "http://localhost:3000",
                "image/png",
                "not base64",
                1280,
                720)),
            null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("invalid image data"));
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task ScreenshotAsync_ReturnsFailureForMissingBase64Image()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events);
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            """
            {
                "url": "http://localhost:3000",
                "mimeType": "image/png",
                "imageBase64": null,
                "width": 1280,
                "height": 720
            }
            """,
            null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("invalid image data"));
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task ScreenshotAsync_ReturnsFailureWhenAuditArtifactCannotBeStored()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var service = Service(store, events: events, artifacts: new ThrowingAuditArtifactRepository());
        var resultTask = service.ScreenshotAsync("workspace", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            ["workspace"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(
            command!.CommandId,
            true,
            JsonSerializer.Serialize(new BrowserScreenshotResultDto(
                "http://localhost:3000",
                "image/png",
                Convert.ToBase64String([1, 2, 3]),
                1280,
                720)),
            null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("audit artifact could not be stored"));
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task NavigateAsync_BlocksUrlOutsideWorkspaceHttpPorts()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var service = Service(store, events, registry);

        var result = await service.NavigateAsync(workspaceId, "https://example.com", CancellationToken.None);
        var dequeued = await store.TryDequeueAsync([workspaceId], TimeSpan.FromMilliseconds(100), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("only this workspace's allocated local application ports"));
            Assert.That(dequeued, Is.Null);
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task NavigateAsync_BlocksAnAllowlistedDomainForEveryMemberButAnEpicManager()
    {
        var store = new BrowserSessionStore();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var access = new ExternalAccessHarness(registry, new FixedHostResolver());
        access.Make(workspaceId, TeamMemberKind.PmReviewer);
        access.Commit(ServerDomain.StagingDomain);
        var service = Service(store, registry: registry, access: access);

        var result = await service.NavigateAsync(workspaceId, $"https://{ServerDomain.StagingDomain}/", CancellationToken.None);

        Assert.That(result.Message, Does.Contain("only this workspace's allocated local application ports"));
    }

    [Test]
    public async Task NavigateAsync_letsAnEpicManagerOpenADomainItsBranchAllowlists()
    {
        var store = new BrowserSessionStore();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var access = new ExternalAccessHarness(registry, new FixedHostResolver());
        access.Make(workspaceId, TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        var service = Service(store, registry: registry, access: access);
        var resultTask = service.NavigateAsync(workspaceId, $"https://{ServerDomain.StagingDomain}/epics", CancellationToken.None);

        var command = await store.TryDequeueAsync([workspaceId], TimeSpan.FromSeconds(1), CancellationToken.None);
        store.CompleteCommand(new BrowserCommandResultDto(command!.CommandId, true, "{}", null));
        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(command.RequiredProxy, Is.EqualTo(access.Service.BrowserProxy(workspaceId)),
                "the navigation only runs in a browser that still uses the proxy it was approved under");
        });
    }

    [Test]
    public async Task NavigateAsync_requiresNoProxyForTheWorkspacesOwnApplication()
    {
        var store = new BrowserSessionStore();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var access = new ExternalAccessHarness(registry, new FixedHostResolver());
        access.Make(workspaceId, TeamMemberKind.EpicManager);
        var service = Service(store, registry: registry, access: access);
        var resultTask = service.NavigateAsync(workspaceId, $"http://127.0.0.1:{access.AllocatedHttpPort(workspaceId)}/", CancellationToken.None);

        var command = await store.TryDequeueAsync([workspaceId], TimeSpan.FromSeconds(1), CancellationToken.None);
        store.CompleteCommand(new BrowserCommandResultDto(command!.CommandId, true, "{}", null));
        await resultTask;

        Assert.That(command.RequiredProxy, Is.Null);
    }

    [Test]
    public async Task NavigateAsync_refusesAnEpicManagerADomainItsBranchDoesNotList()
    {
        var store = new BrowserSessionStore();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var access = new ExternalAccessHarness(registry, new FixedHostResolver());
        access.Make(workspaceId, TeamMemberKind.EpicManager);
        access.Commit(ServerDomain.StagingDomain);
        var service = Service(store, registry: registry, access: access);

        var result = await service.NavigateAsync(workspaceId, $"https://{ServerDomain.UnlistedDomain}/", CancellationToken.None);
        var dequeued = await store.TryDequeueAsync([workspaceId], TimeSpan.FromMilliseconds(100), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Message, Does.Contain(ServerDomain.UnlistedDomain).And.Contain("epicManager.allowedDomains"));
            Assert.That(dequeued, Is.Null);
        });
    }

    [Test]
    public async Task NavigateAsync_BlocksLoopbackUrlOutsideWorkspaceAllocatedHttpPorts()
    {
        var store = new BrowserSessionStore();
        var events = new InMemoryAuditEventRepository();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var service = Service(store, events, registry);

        var result = await service.NavigateAsync(workspaceId, "http://localhost:9999/path", CancellationToken.None);
        var dequeued = await store.TryDequeueAsync([workspaceId], TimeSpan.FromMilliseconds(100), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("URL port is not allocated to an HTTP application"));
            Assert.That(dequeued, Is.Null);
            Assert.That(events.Events.Single().Outcome, Is.EqualTo("failure"));
        });
    }

    [Test]
    public async Task NavigateAsync_AllowsWorkspaceAllocatedHttpPort()
    {
        var store = new BrowserSessionStore();
        var (registry, workspaceId) = await RegistryWithWorkspaceAsync();
        var port = registry.GetById(workspaceId)!.Applications.Single().AllocatedPorts.Single().AllocatedPort;
        var service = Service(store, registry: registry);
        var resultTask = service.NavigateAsync(workspaceId, $"http://localhost:{port}/path", CancellationToken.None);

        var command = await store.TryDequeueAsync(
            [workspaceId],
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        Assert.That(command, Is.Not.Null);
        store.CompleteCommand(new BrowserCommandResultDto(command!.CommandId, true, "{}", null));

        var result = await resultTask;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True);
            Assert.That(command.Url, Is.EqualTo($"http://localhost:{port}/path"));
        });
    }

    private static BrowserMcpService Service(
        BrowserSessionStore store,
        InMemoryAuditEventRepository? events = null,
        WorkspaceRegistry? registry = null,
        IAuditArtifactRepository? artifacts = null,
        ExternalAccessHarness? access = null)
    {
        registry ??= ServerTestComposition.CreateRegistry();
        return new BrowserMcpService(
            store,
            CreateAuditController(registry, events, artifacts),
            new WorkspaceQueryController(registry),
            CreateHeadlessBrowserSessionManager(),
            (access ?? new ExternalAccessHarness(registry, new FixedHostResolver())).Controller);
    }

    private static HeadlessBrowserSessionManager CreateHeadlessBrowserSessionManager()
        => new(
            "/unused/chromium",
            "/unused/browser-profiles",
            new BrowserRemoteDisplayService(NullLogger<BrowserRemoteDisplayService>.Instance),
            ServerTestComposition.CreateStreamState(),
            NullLogger<HeadlessBrowserSessionManager>.Instance);

    private static AuditController CreateAuditController(
        WorkspaceRegistry registry,
        InMemoryAuditEventRepository? events,
        IAuditArtifactRepository? artifacts)
        => new(new AuditService(
            events ?? new InMemoryAuditEventRepository(),
            artifacts ?? new InMemoryAuditArtifactRepository(),
            new FakeAuditIdentityProvider(),
            new WorkspaceQueryController(registry),
            new AuditEventBus()));

    private static async Task<(WorkspaceRegistry Registry, string WorkspaceId)> RegistryWithWorkspaceAsync()
    {
        var registry = ServerTestComposition.CreateRegistry();
        var workspace = await registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Workspace")
            .WithRepositoryPath("/repo")
            .WithWorktreePath("/repo/worktree")
            .AtCommit("abc")
            .WithApplication(new ApplicationDefinitionBuilder(ServerDomain.WebName, "npm run start")
                    .At(ServerDomain.WebPath)
                    .WithPort(ServerDomain.Port().Named("PORT").On(3000).WithProtocol("http"))
                    .Build())
            .Build());
        return (registry, workspace.Id);
    }

    private sealed class ThrowingAuditArtifactRepository : IAuditArtifactRepository
    {
        public Task<AgentUp.Server.Features.Audit.Models.AuditArtifact> SaveAsync(
            string eventId,
            string kind,
            string mimeType,
            byte[] bytes,
            CancellationToken cancellationToken)
            => throw new IOException("store failed");

        public Task<(AgentUp.Server.Features.Audit.Models.AuditArtifact Metadata, byte[] Bytes)?> LoadAsync(
            string artifactId,
            CancellationToken cancellationToken)
            => Task.FromResult<(AgentUp.Server.Features.Audit.Models.AuditArtifact Metadata, byte[] Bytes)?>(null);
    }
}
