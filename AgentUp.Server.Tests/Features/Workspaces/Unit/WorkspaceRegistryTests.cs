using AgentUp.Server.Features.Applications.DTOs;
using AgentUp.Server.Features.Capabilities.Interfaces;
using AgentUp.Server.Features.Capabilities.Services;
using AgentUp.Server.Features.Ports.DTOs;
using AgentUp.Server.Features.Workspaces.DTOs;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Workspaces.Unit;

[TestFixture]
public class WorkspaceRegistryTests
{
    private WorkspaceRegistry _registry = null!;

    [SetUp]
    public void SetUp()
    {
        _registry = CreateRegistry(FakeEnabledCapabilityPackages.FirstParty());
    }

    [Test]
    public void GetAll_ReturnsEmpty_Initially()
    {
        Assert.That(_registry.GetAll(), Is.Empty);
    }

    // Every start re-registers the path from agent-up.json; that must not undo what the
    // registry alone knows: that the clone is a derived review workspace, and its bound agent.
    [Test]
    public async Task Register_again_keepsTheDerivationAndBindingTheRefreshDoesNotCarry()
    {
        var registry = CreateRegistry(FakeEnabledCapabilityPackages.FirstParty());
        var derived = await registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Review · main")
            .AsDerived("https://example.test/acme/widgets.git", "main")
            .Build());
        await registry.UpdateBoundAgentAsync(derived.Id, "ollama");

        var refreshed = await registry.RegisterAsync(ServerDomain.Workspace().Named("Widgets").Build());

        Assert.Multiple(() =>
        {
            Assert.That(refreshed.Id, Is.EqualTo(derived.Id));
            Assert.That(refreshed.Derived, Is.True);
            Assert.That(refreshed.DisplayName, Is.EqualTo("Review · main"));
            Assert.That(refreshed.SourceRevision, Is.EqualTo("main"));
            Assert.That(refreshed.BoundAgentModuleId, Is.EqualTo("ollama"));
        });
    }

    // Team members check out one repository; starting one must not rename it after the repository,
    // while an explicit display.name in agent-up.json still renames it.
    [Test]
    public async Task Register_again_keepsTheMembersNameOverTheRepositorysButNotOverADisplayName()
    {
        var registry = CreateRegistry(FakeEnabledCapabilityPackages.FirstParty());
        var hector = await registry.RegisterAsync(ServerDomain.Workspace().Named("hector").Build());

        var started = await registry.RegisterAsync(ServerDomain.Workspace().Named("Harbor storefront").Build() with { NameIsRepositoryName = true });
        var renamed = await registry.RegisterAsync(ServerDomain.Workspace().Named("Hector's checkout").Build());

        Assert.Multiple(() =>
        {
            Assert.That(started.Id, Is.EqualTo(hector.Id));
            Assert.That(started.DisplayName, Is.EqualTo("hector"));
            Assert.That(renamed.DisplayName, Is.EqualTo("Hector's checkout"));
        });
    }

    [Test]
    public async Task Register_ReturnsWorkspace_WithAllSuppliedFields()
    {
        var request = ServerDomain.Workspace()
            .Named("Agent 1")
            .WithRepositoryPath("/repos/app")
            .WithWorktreePath("/repos/app/.worktrees/agent-1")
            .OnBranch("feature/auth")
            .AtCommit("abc1234")
            .Build();

        var workspace = await _registry.RegisterAsync(request);

        Assert.That(workspace.DisplayName, Is.EqualTo("Agent 1"));
        Assert.That(workspace.RepositoryPath, Is.EqualTo("/repos/app"));
        Assert.That(workspace.WorktreePath, Is.EqualTo("/repos/app/.worktrees/agent-1"));
        Assert.That(workspace.Branch, Is.EqualTo("feature/auth"));
        Assert.That(workspace.Commit, Is.EqualTo("abc1234"));
    }

    [Test]
    public async Task Register_copiesDerivedReviewFields()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Review · topic")
            .AsDerived("https://example.test/acme/widgets.git", "topic")
            .Build());

        Assert.That(workspace.Derived, Is.True);
        Assert.That(workspace.SourceRepository, Is.EqualTo("https://example.test/acme/widgets.git"));
        Assert.That(workspace.SourceRevision, Is.EqualTo("topic"));
    }

    [Test]
    public async Task GetAll_listsOwnWorkspacesBeforeDerivedReviewWorkspaces()
    {
        await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Review · topic")
            .WithWorktreePath("/clones/review")
            .AsDerived("https://example.test/acme/widgets.git", "topic")
            .Build());
        await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("widgets")
            .WithWorktreePath("/repos/widgets")
            .Build());

        var ids = _registry.GetAll().Select(workspace => workspace.DisplayName).ToList();

        Assert.That(ids, Is.EqualTo(new[] { "widgets", "Review · topic" }));
    }

    [Test]
    public async Task Remove_raisesWorkspaceDeletingBeforeTheWorkspaceDisappears()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .AsDerived("https://example.test/acme/widgets.git", "topic")
            .Build());
        Workspace? deleting = null;
        _registry.WorkspaceDeleting += current => deleting = current;

        await _registry.RemoveAsync(workspace.Id);

        Assert.That(deleting!.Id, Is.EqualTo(workspace.Id));
        Assert.That(_registry.GetById(workspace.Id), Is.Null);
    }

    [Test]
    public async Task Register_AssignsNonEmptyId()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace().Build());

        Assert.That(workspace.Id, Is.Not.Empty);
    }

    [Test]
    public async Task Register_AssignsUniqueIds()
    {
        var a = await _registry.RegisterAsync(ServerDomain.Workspace().Build());
        var b = await _registry.RegisterAsync(ServerDomain.SecondWorkspace().Build());

        Assert.That(a.Id, Is.Not.EqualTo(b.Id));
    }

    [Test]
    public async Task Register_SameWorktreePath_RetainsId_AndDoesNotDuplicate()
    {
        var first = await _registry.RegisterAsync(ServerDomain.Workspace().Build());
        var second = await _registry.RegisterAsync(ServerDomain.Workspace().AtCommit(ServerDomain.SecondCommit).Build());

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(_registry.GetAll(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Register_SameWorktreePath_UpdatesFields()
    {
        await _registry.RegisterAsync(ServerDomain.Workspace().Named("Old Name").Build());
        var updated = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("New Name")
            .OnBranch("feature")
            .AtCommit(ServerDomain.SecondCommit)
            .Build());

        Assert.That(updated.DisplayName, Is.EqualTo("New Name"));
        Assert.That(updated.Branch, Is.EqualTo("feature"));
        Assert.That(updated.Commit, Is.EqualTo(ServerDomain.SecondCommit));
    }

    [Test]
    public async Task UpdateGitIdentity_SetsTheLiveBranchAndCommit()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("A")
            .WithRepositoryPath("/r")
            .WithWorktreePath("/r/a")
            .Build());

        var updated = await _registry.UpdateGitIdentityAsync(workspace.Id, "topic", "def456");

        Assert.That(updated, Is.True);
        Assert.That(_registry.GetById(workspace.Id)!.Branch, Is.EqualTo("topic"));
        Assert.That(_registry.GetById(workspace.Id)!.Commit, Is.EqualTo("def456"));
    }

    [Test]
    public async Task UpdateDerivedRevision_recordsTheNewReviewLabel()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Review · topic")
            .AsDerived("https://example.test/acme/widgets.git", "topic")
            .Build());

        var updated = await _registry.UpdateDerivedRevisionAsync(
            workspace.Id,
            "Review · release",
            "release",
            "release",
            "cafebabe");

        var stored = _registry.GetById(workspace.Id)!;
        Assert.That(updated, Is.True);
        Assert.That(stored.DisplayName, Is.EqualTo("Review · release"));
        Assert.That(stored.SourceRevision, Is.EqualTo("release"));
        Assert.That(stored.Commit, Is.EqualTo("cafebabe"));
    }

    [Test]
    public async Task UpdateGitIdentity_ReturnsFalseForAnUnknownWorkspace()
    {
        Assert.That(await _registry.UpdateGitIdentityAsync("missing", "topic", "def456"), Is.False);
    }

    [Test]
    public async Task UpdateDerivedRevision_ReturnsFalseForAnUnknownWorkspace()
    {
        Assert.That(
            await _registry.UpdateDerivedRevisionAsync("missing", "Review · release", "release", "release", "cafebabe"),
            Is.False);
    }

    [Test]
    public async Task Register_SameWorktreePath_ResetsStateTo_Stopped()
    {
        var first = await _registry.RegisterAsync(ServerDomain.Workspace().Build());
        await _registry.UpdateStateAsync(first.Id, WorkspaceState.Running);

        var second = await _registry.RegisterAsync(ServerDomain.Workspace().AtCommit(ServerDomain.SecondCommit).Build());

        Assert.That(second.State, Is.EqualTo(WorkspaceState.Stopped));
    }

    [Test]
    public async Task Register_DefaultsStateTo_Stopped()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace().Build());

        Assert.That(workspace.State, Is.EqualTo(WorkspaceState.Stopped));
    }

    [Test]
    public async Task GetAll_OrdersActiveWorkspacesBeforeInactiveOnes()
    {
        var first = await _registry.RegisterAsync(ServerDomain.Workspace().Named("Alpha").Build());
        var second = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Beta")
            .WithWorktreePath(ServerDomain.SecondWorktreePath)
            .AtCommit(ServerDomain.SecondCommit)
            .Build());

        await _registry.UpdateStateAsync(second.Id, WorkspaceState.Running);
        await _registry.UpdateStateAsync(first.Id, WorkspaceState.Stopped);

        var ordered = _registry.GetAll();

        Assert.Multiple(() =>
        {
            Assert.That(ordered, Has.Count.EqualTo(2));
            Assert.That(ordered[0].Id, Is.EqualTo(second.Id));
            Assert.That(ordered[1].Id, Is.EqualTo(first.Id));
        });
    }

    [Test]
    public async Task GetAll_ReturnsAllRegisteredWorkspaces()
    {
        await _registry.RegisterAsync(ServerDomain.Workspace().Named("Alpha").Build());
        await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Beta")
            .WithWorktreePath(ServerDomain.SecondWorktreePath)
            .AtCommit(ServerDomain.SecondCommit)
            .Build());

        Assert.That(_registry.GetAll(), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task GetById_ReturnsWorkspace_WhenExists()
    {
        var registered = await _registry.RegisterAsync(ServerDomain.Workspace().Build());

        var found = _registry.GetById(registered.Id);

        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Id, Is.EqualTo(registered.Id));
    }

    [Test]
    public void GetById_ReturnsNull_WhenNotFound()
    {
        Assert.That(_registry.GetById("does-not-exist"), Is.Null);
    }

    [Test]
    public async Task UpdateState_ChangesState_WhenWorkspaceExists()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace().Build());

        var updated = await _registry.UpdateStateAsync(workspace.Id, WorkspaceState.Running);

        Assert.That(updated, Is.True);
        Assert.That(_registry.GetById(workspace.Id)!.State, Is.EqualTo(WorkspaceState.Running));
    }

    [Test]
    public async Task UpdateState_ReturnsFalse_WhenWorkspaceNotFound()
    {
        var result = await _registry.UpdateStateAsync("ghost", WorkspaceState.Running);

        Assert.That(result, Is.False);
    }

    [Test]
    public async Task UpdateState_DoesNotAffect_OtherWorkspaces()
    {
        var a = await _registry.RegisterAsync(ServerDomain.Workspace().Build());
        var b = await _registry.RegisterAsync(ServerDomain.SecondWorkspace().Build());

        await _registry.UpdateStateAsync(a.Id, WorkspaceState.Running);

        Assert.That(_registry.GetById(b.Id)!.State, Is.EqualTo(WorkspaceState.Stopped));
    }

    [Test]
    public async Task Remove_RemovesWorkspace_WhenExists()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace().Build());

        var removed = await _registry.RemoveAsync(workspace.Id);

        Assert.That(removed, Is.True);
        Assert.That(_registry.GetById(workspace.Id), Is.Null);
        Assert.That(_registry.GetAll(), Is.Empty);
    }

    [Test]
    public async Task Remove_PublishesRemovedWorkspaceEvent()
    {
        var bus = new WorkspaceEventBus();
        var registry = ServerTestComposition.CreateRegistry(
            FakeEnabledCapabilityPackages.FirstParty(),
            bus);
        var workspace = await registry.RegisterAsync(ServerDomain.Workspace().Build());
        await using var subscription = bus.Subscribe();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await registry.RemoveAsync(workspace.Id);
        var evt = await subscription.Reader.ReadAsync(cts.Token);

        Assert.Multiple(() =>
        {
            Assert.That(evt.WorkspaceId, Is.EqualTo(workspace.Id));
            Assert.That(evt.State, Is.EqualTo("Removed"));
            Assert.That(evt.Applications, Is.Empty);
        });
    }

    [Test]
    public async Task Register_PublishesWorkspaceChangeEvent()
    {
        var bus = new WorkspaceEventBus();
        var registry = ServerTestComposition.CreateRegistry(
            FakeEnabledCapabilityPackages.FirstParty(),
            bus);
        await using var subscription = bus.Subscribe();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var workspace = await registry.RegisterAsync(ServerDomain.Workspace().Build());
        var evt = await subscription.Reader.ReadAsync(cts.Token);

        Assert.Multiple(() =>
        {
            Assert.That(evt.WorkspaceId, Is.EqualTo(workspace.Id));
            Assert.That(evt.State, Is.EqualTo("Stopped"));
            Assert.That(evt.Applications, Is.Empty);
        });
    }

    [Test]
    public async Task Remove_ReturnsFalse_WhenNotFound()
    {
        var result = await _registry.RemoveAsync("ghost");

        Assert.That(result, Is.False);
    }

    [Test]
    public async Task MultipleWorkspaces_HaveIsolated_Fields()
    {
        var a = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Alpha")
            .WithRepositoryPath("/repos/app")
            .WithWorktreePath("/repos/app/.worktrees/alpha")
            .OnBranch("feature/alpha")
            .AtCommit("aaa0001")
            .Build());
        var b = await _registry.RegisterAsync(ServerDomain.Workspace()
            .Named("Beta")
            .WithRepositoryPath("/repos/app")
            .WithWorktreePath("/repos/app/.worktrees/beta")
            .OnBranch("feature/beta")
            .AtCommit("bbb0002")
            .Build());

        Assert.That(_registry.GetById(a.Id)!.WorktreePath, Is.Not.EqualTo(_registry.GetById(b.Id)!.WorktreePath));
        Assert.That(_registry.GetById(a.Id)!.Branch, Is.Not.EqualTo(_registry.GetById(b.Id)!.Branch));
        Assert.That(_registry.GetById(a.Id)!.Commit, Is.Not.EqualTo(_registry.GetById(b.Id)!.Commit));
    }

    [Test]
    public async Task Register_DockerServices_AreIncluded_InApplicationsList()
    {
        var request = ServerDomain.Workspace().WithService(new DockerServiceDefinition("Database", "postgres:16")).Build();

        var workspace = await _registry.RegisterAsync(request);

        Assert.That(workspace.Applications, Has.Count.EqualTo(1));
        Assert.That(workspace.Applications[0].Name, Is.EqualTo("Database"));
        Assert.That(workspace.Applications[0].ServiceType, Is.EqualTo(ServiceType.Docker));
    }

    [Test]
    public async Task Register_DockerService_PreservesImage()
    {
        var request = ServerDomain.Workspace().WithService(new DockerServiceDefinition("Cache", "redis:7")).Build();

        var workspace = await _registry.RegisterAsync(request);

        Assert.That(workspace.Applications[0].Image, Is.EqualTo("redis:7"));
    }

    [Test]
    public async Task Register_DockerService_PreservesPorts_Environment_Volumes()
    {
        var request = ServerDomain.Workspace()
            .WithService(new DockerServiceDefinition(
                    Name: "Database",
                    Image: "postgres:16",
                    Ports: [ServerDomain.Port().Named("DB_PORT").On(5432).Build()],
                    Environment: new Dictionary<string, string> { ["POSTGRES_PASSWORD"] = "not-a-real-value" },
                    Volumes: ["pgdata:/var/lib/postgresql/data"]))
            .Build();

        var workspace = await _registry.RegisterAsync(request);
        var db = workspace.Applications[0];

        Assert.That(db.Ports, Has.Count.EqualTo(1));
        Assert.That(db.Ports[0].DefaultPort, Is.EqualTo(5432));
        Assert.That(db.AllocatedPorts, Has.Count.EqualTo(1));
        Assert.That(db.AllocatedPorts[0].AllocatedPort, Is.GreaterThanOrEqualTo(10000));
        Assert.That(db.Environment!["POSTGRES_PASSWORD"], Is.EqualTo("not-a-real-value"));
        Assert.That(db.Volumes, Is.EqualTo(new[] { "pgdata:/var/lib/postgresql/data" }));
    }

    [Test]
    public async Task Register_MixedApplicationsAndServices_AreAllPresent()
    {
        var request = ServerDomain.Workspace()
            .WithApplication(new ApplicationDefinitionBuilder("API", ServerDomain.ApiCommand).Build())
            .WithService(new DockerServiceDefinition("Database", "postgres:16"))
            .Build();

        var workspace = await _registry.RegisterAsync(request);

        Assert.That(workspace.Applications, Has.Count.EqualTo(2));
        Assert.That(workspace.Applications.Single(a => a.Name == "API").ServiceType, Is.EqualTo(ServiceType.Process));
        Assert.That(workspace.Applications.Single(a => a.Name == "Database").ServiceType, Is.EqualTo(ServiceType.Docker));
    }

    [Test]
    public async Task Register_DockerService_DefaultsStateTo_Stopped()
    {
        var request = ServerDomain.Workspace().WithService(new DockerServiceDefinition("Database", "postgres:16")).Build();

        var workspace = await _registry.RegisterAsync(request);

        Assert.That(workspace.Applications[0].State, Is.EqualTo(ApplicationState.Stopped));
    }

    [Test]
    public async Task Register_TypedDotnet_UsesCapabilityLaunchPlan()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithDotnet(new DotnetApplicationDefinition(
                    "Api",
                    "10.0.x",
                    new DotnetRunDefinition("src/Api/Api.csproj", ["--no-launch-profile"]),
                    [ServerDomain.Port().Named("API_PORT").On(5000).Build()]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.CapabilityId, Is.EqualTo("dotnet"));
        Assert.That(app.CapabilityVersionRequirement, Is.EqualTo("10.0.x"));
        Assert.That(app.Command, Is.EqualTo("dotnet run --project src/Api/Api.csproj --no-launch-profile"));
        Assert.That(app.CapabilityStatus!.CanRun, Is.True);
        Assert.That(app.AllocatedPorts.Single().Variable, Is.EqualTo("API_PORT"));
    }

    [Test]
    public async Task Register_TypedDotnet_PreservesEnvironmentAndEnvironmentFiles()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithDotnet(new DotnetApplicationDefinition(
                    "Api",
                    "10.0.x",
                    new DotnetRunDefinition("src/Api/Api.csproj"),
                    null,
                    new Dictionary<string, string> { ["ASPNETCORE_ENVIRONMENT"] = "Development" },
                    [".env"]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.Environment!["ASPNETCORE_ENVIRONMENT"], Is.EqualTo("Development"));
        Assert.That(app.EnvironmentFiles, Is.EqualTo(new[] { ".env" }));
    }

    [Test]
    public async Task Register_TypedDocker_UsesDockerCapabilityMetadata()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithDocker(new DockerCapabilityDefinition(
                    "Database",
                    "postgres:17",
                    [ServerDomain.Port().Named("DB_PORT").On(5432).Build()]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.ServiceType, Is.EqualTo(ServiceType.Docker));
        Assert.That(app.CapabilityId, Is.EqualTo("docker"));
        Assert.That(app.Image, Is.EqualTo("postgres:17"));
        Assert.That(app.CapabilityStatus!.CanRun, Is.True);
    }

    [Test]
    public async Task Register_TypedDocker_PreservesEnvironmentAndEnvironmentFiles()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithDocker(new DockerCapabilityDefinition(
                    "Database",
                    "postgres:17",
                    null,
                    new Dictionary<string, string> { ["POSTGRES_USER"] = "user" },
                    ["pgdata:/var/lib/postgresql/data"],
                    [".env.database"]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.Environment!["POSTGRES_USER"], Is.EqualTo("user"));
        Assert.That(app.EnvironmentFiles, Is.EqualTo(new[] { ".env.database" }));
        Assert.That(app.Volumes, Is.EqualTo(new[] { "pgdata:/var/lib/postgresql/data" }));
    }

    [Test]
    public async Task Register_TypedDocker_PreservesCommand()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithDocker(new DockerCapabilityDefinition(
                    "Redpanda",
                    "docker.redpanda.com/redpandadata/redpanda:v24.2.4",
                    Command: ["redpanda", "start", "--smp", "1"]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.Args, Is.EqualTo(new[] { "redpanda", "start", "--smp", "1" }));
    }

    [Test]
    public async Task Register_Service_PreservesCommand()
    {
        var workspace = await _registry.RegisterAsync(ServerDomain.Workspace()
            .WithService(new DockerServiceDefinition(
                "Redpanda",
                "docker.redpanda.com/redpandadata/redpanda:v24.2.4",
                Command: ["redpanda", "start", "--smp", "1"]))
            .Build());

        var app = workspace.Applications.Single();
        Assert.That(app.Args, Is.EqualTo(new[] { "redpanda", "start", "--smp", "1" }));
    }

    [Test]
    public async Task Register_rejects_an_unknown_desktop_runtime()
    {
        var request = ServerDomain.Workspace()
            .Named("Desktop")
            .WithDesktopApplication(new DesktopApplicationDefinition("Editor", "dotnet run", ".", Runtime: "wine"))
            .Build();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await _registry.RegisterAsync(request));

        Assert.That(error!.Message, Does.Contain("runtime must currently be 'linux'"));
    }

    [Test]
    public async Task Register_rejects_an_unsafe_desktop_window_size()
    {
        var request = ServerDomain.Workspace()
            .Named("Desktop")
            .WithDesktopApplication(new DesktopApplicationDefinition("Editor", "dotnet run", ".", new DesktopWindowDefinition(10, 800)))
            .Build();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await _registry.RegisterAsync(request));

        Assert.That(error!.Message, Does.Contain("window width must be between 320 and 3840"));
    }

    private static WorkspaceRegistry CreateRegistry(IEnabledCapabilityPackages packages) =>
        ServerTestComposition.CreateRegistry(packages, new WorkspaceEventBus());
}
