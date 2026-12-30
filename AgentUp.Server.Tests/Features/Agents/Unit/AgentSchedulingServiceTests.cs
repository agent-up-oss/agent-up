using System.Security.Claims;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Authentication.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Nodes;
using AgentUp.Server.Features.Capabilities.DTOs;
using System.Text.Json;
using AgentUp.Sdk.Common;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using AgentUp.Server.Features.Capabilities.Controllers;
using AgentUp.Server.Features.Capabilities.Services;
using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Features.Workspaces.DTOs;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class AgentSchedulingServiceTests
{
    private AgentSchedulingService _service = null!;
    private FakeAgentProcessProvider _process = null!;
    private AgentCommandProvider _commands = null!;
    private FakeSubscriptionLoginProvider _login = null!;
    private FakeClaudeCredentialStore _credentials = null!;
    private AgentEventFrameProvider _payloads = null!;
    private AgentEventService _events = null!;
    private Workspace _workspace = null!;
    private WorkspaceRegistry _registry = null!;
    private InMemoryAgentSessionRepository _sessions = null!;
    private FakeAgentProcessFactory _factory = null!;
    private InMemoryAgentWorkspaceSettingsRepository _workspaceSettings = null!;
    private AgentMcpSessionService _mcpSessions = null!;

    [SetUp]
    public async Task SetUp()
    {
        _registry = new WorkspaceRegistry(
            new InMemoryWorkspaceRepository(),
            new PortsController(new InMemoryPortAllocationService()),
            new CapabilitiesController(new CapabilityReconciliationService()),
            new WorkspaceEventBus());
        await _registry.StartAsync(CancellationToken.None);
        _workspace = await _registry.RegisterAsync(ServerDomain.Workspace().Named("Workspace").At("/repo").AtCommit("abc").Build());
        _process = new FakeAgentProcessProvider();
        _payloads = new AgentEventFrameProvider();
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var commands = _commands = new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Agents:Codex:Command"] = command,
                ["Agents:Cursor:Command"] = command,
                ["Agents:Claude:Command"] = command
            }).Build());
        _events = new AgentEventService(_payloads);
        _login = new FakeSubscriptionLoginProvider();
        _credentials = new FakeClaudeCredentialStore();
        _sessions = new InMemoryAgentSessionRepository();
        _factory = new FakeAgentProcessFactory(_process);
        _workspaceSettings = new InMemoryAgentWorkspaceSettingsRepository();
        _mcpSessions = new AgentMcpSessionService();
        _service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), _factory, commands,
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, null, _sessions,
            settings: _workspaceSettings, mcpSessions: _mcpSessions);
    }

    [Test]
    public async Task Coordination_reusesBoundSession_retriesBlock_andReconciles()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn" });
        _process.BeforePromptCompletes = _ => _process.SendNotificationAsync("session/update",
            _payloads.Payload(new { update = new { sessionUpdate = "agent_message_chunk",
                content = new { type = "text", text = _process.Prompts.Count == 1 ? "BLOCKED missing proof" : "Verified" } } }));
        var coordinator = Coordinator();
        coordinator.Start("owner", "Verify the change");
        await WaitUntilAsync(() => coordinator.Get("owner")?.Phase is "Complete" or "Blocked");
        Assert.That(coordinator.Get("owner")!.Phase, Is.EqualTo("Complete"));
        Assert.That(coordinator.Get("owner")!.Steps.Single().Reply, Is.EqualTo("Verified"));
        Assert.That(_process.SessionNewParameters, Has.Count.EqualTo(1));
        Assert.That(_process.Prompts, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Coordination_keepsApprovalsManual_andCancellationScoped()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.BeforePromptCompletes = _ => _process.RequestPermissionAsync(
            JsonSerializer.SerializeToElement(new { options = new[] { new { optionId = "allow-once" } } }));
        var coordinator = Coordinator();
        var owner = OperatorController(coordinator, "owner");
        var other = OperatorController(coordinator, "other");
        Assert.That(owner.Start(new(" Verify ")), Is.TypeOf<AcceptedResult>());
        var run = coordinator.Get("owner")!;
        await WaitUntilAsync(() => coordinator.Get("owner")!.Phase == "Approval needed");
        Assert.That(run.Goal, Is.EqualTo("Verify"));
        Assert.That(coordinator.Get("other"), Is.Null);
        Assert.That(other.Start(new("Compete")), Is.TypeOf<ConflictObjectResult>());
        Assert.That(other.Cancel(run.Id), Is.TypeOf<NotFoundResult>());
        Assert.That((await _service.PromptAsync(_workspace.Id, "unrelated", CancellationToken.None)).Error, Is.Not.Null);
        Assert.That(owner.Cancel(run.Id), Is.TypeOf<AcceptedResult>());
        await WaitUntilAsync(() => coordinator.Get("owner")!.Phase == "Stopped");
        Assert.That(_process.Notifications, Does.Contain("session/cancel"));
        Assert.That(_process.Prompts, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Coordination_rejectsUnlistedWorkspaceBeforeDispatch()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var coordinator = Coordinator("unknown");
        coordinator.Start("owner", "Verify");
        await WaitUntilAsync(() => coordinator.Get("owner")!.Phase == "Blocked");
        Assert.That(_process.Prompts, Is.Empty);
    }

    [Test]
    public async Task Coordination_reportsTheRemainingBlock_afterRetry()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn" });
        _process.BeforePromptCompletes = _ => _process.SendNotificationAsync("session/update",
            _payloads.Payload(new { update = new { sessionUpdate = "agent_message_chunk",
                content = new { type = "text", text = "BLOCKED missing test fixture" } } }));
        var coordinator = Coordinator();
        coordinator.Start("owner", "Verify");
        await WaitUntilAsync(() => coordinator.Get("owner")?.Phase == "Blocked");

        Assert.That(_process.Prompts, Has.Count.EqualTo(2));
        Assert.That(coordinator.Get("owner")!.Detail, Is.EqualTo("Workspace · BLOCKED missing test fixture"));
        Assert.That(coordinator.Get("owner")!.Steps.Single().Reply, Is.EqualTo("BLOCKED missing test fixture"));
    }

    [Test]
    public async Task Coordination_reportsMissingWorkerReply_asBlocked()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn" });
        var coordinator = Coordinator();
        coordinator.Start("owner", "Verify");
        await WaitUntilAsync(() => coordinator.Get("owner")?.Phase == "Blocked");

        Assert.That(coordinator.Get("owner")!.Detail, Does.Contain("No confirmed result from Workspace"));
        Assert.That(coordinator.Get("owner")!.Steps.Single().Reply, Is.Null);
        Assert.That(_service.IsCoordinated(_workspace.Id), Is.False);
    }

    [Test]
    public async Task CoordinateAsync_refusesAChangedChat_withoutStartingATurn()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CoordinateAsync(_workspace.Id, "old-session", "Verify", _ => { }, CancellationToken.None));

        Assert.That(error!.Message, Does.Contain("busy or has changed"));
        Assert.That(_process.Prompts, Is.Empty);
    }

    [Test]
    public async Task CoordinateAsync_refusesNewHostAccess_andLeavesInteractiveChatAvailable()
    {
        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var id = _workspace.Id;
        _workspaceSettings.Save(_workspaceSettings.Get(id) with { HostConnectionAuthorized = true });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CoordinateAsync(id, scheduled.Session!.SessionId!, "Verify", _ => { }, CancellationToken.None));

        Assert.That(error!.Message, Does.Contain("no longer available"));
        Assert.That(_process.Prompts, Is.Empty);
        Assert.That((await _service.PromptWaitAsync(id, "Interactive", CancellationToken.None)).Error, Is.Null);
    }

    [Test]
    public async Task CoordinateAsync_doesNotTakeOverAnExistingReservation()
    {
        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var id = _workspace.Id;
        var credential = _mcpSessions.Issue(id);
        Assert.That(_mcpSessions.Reserve(id), Is.True);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _service.CoordinateAsync(id, scheduled.Session!.SessionId!, "Verify", _ => { }, CancellationToken.None));

            Assert.That(error!.Message, Does.Contain("previous delegation is still stopping"));
            Assert.That(_mcpSessions.WorkspaceFor(credential), Is.Null);
            Assert.That(_process.Prompts, Is.Empty);
        }
        finally
        {
            _mcpSessions.Release(id);
        }

        Assert.That((await _service.PromptWaitAsync(id, "Interactive", CancellationToken.None)).Error, Is.Null);
    }

    [Test]
    public async Task CoordinateAsync_preservesReservationUntilTheTurnExits_whenCancelNotificationFails()
    {
        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var id = _workspace.Id;
        var session = scheduled.Session!.SessionId!;
        var credential = _mcpSessions.Issue(id);
        var pendingReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _process.BeforePromptCompletes = _ => pendingReply.Task;
        _process.NotifyFailure = new IOException("Cancellation was not delivered.");
        using var cancellation = new CancellationTokenSource();

        var turn = _service.CoordinateAsync(id, session, "Verify", _ => { }, cancellation.Token);
        await WaitUntilAsync(() => _service.IsCoordinated(id));
        try
        {
            await cancellation.CancelAsync();
            var error = await Assert.ThrowsAsync<IOException>(async () => await turn);
            Assert.That(error!.Message, Is.EqualTo("Cancellation was not delivered."));
            Assert.That(_mcpSessions.WorkspaceFor(credential), Is.Null);
            Assert.That((await _service.PromptAsync(id, "Compete", CancellationToken.None)).Error,
                Does.Contain("owns this turn"));
        }
        finally
        {
            pendingReply.TrySetResult();
        }

        await WaitUntilAsync(() => !_service.IsCoordinated(id));
        Assert.That(_mcpSessions.WorkspaceFor(credential), Is.EqualTo(id));
    }

    private static CoordinationHttpController OperatorController(CoordinationService service, string name)
    {
        var claims = OperationPermissions.All.Select(permission => new Claim("permissions", permission))
            .Append(new Claim(ClaimTypes.Name, name));
        return new CoordinationHttpController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) }
            }
        };
    }

    private CoordinationService Coordinator(string? target = null) =>
        new(new WorkspaceQueryController(_registry), _workspaceSettings,
            new TaskQueueService(new MemoryTaskQueueStore()), _service, new Planner(target ?? _workspace.Id),
            new Lifetime(), NullLogger<CoordinationService>.Instance);

    private sealed class Planner(string id) : IInProcessChatModel
    {
        public bool Configured => true;
        public Task<InProcessChatMessage> ChatAsync(IReadOnlyList<InProcessChatMessage> messages,
            IReadOnlyList<InProcessTool> tools, CancellationToken token) =>
            Task.FromResult(new InProcessChatMessage("assistant", messages[0].Content.StartsWith("Plan")
                ? JsonSerializer.Serialize(new[] { new Assignment(id, "Verify") }) : "DONE verified"));
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() { }
    }

    [TearDown]
    public async Task TearDown()
    {
        await _service.DisposeAsync();
    }

    [Test]
    public async Task GetAsync_lists_agents_from_enabled_modules()
    {
        var packages = new FakeEnabledCapabilityPackages(FakeEnabledCapabilityPackages.Codex())
            .WithBuiltIn(FakeEnabledCapabilityPackages.Cursor(), FakeEnabledCapabilityPackages.Claude());
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Agents:codex:Command"] = command }).Build(), packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            var codex = session!.Agents.Single(agent => agent.Agent == "codex");
            var cursor = session.Agents.Single(agent => agent.Agent == "cursor");

            Assert.Multiple(() =>
            {
                Assert.That(session.Agents.Select(agent => agent.Agent), Is.EqualTo(new[] { "codex", "cursor", "claude" }));
                Assert.That(codex.Available, Is.True);
                Assert.That(codex.DisplayName, Is.EqualTo("Codex"));
                Assert.That(cursor.Available, Is.False);
                Assert.That(cursor.Unavailability, Is.EqualTo(AgentUnavailability.CapabilityNotEnabled));
                Assert.That(cursor.Remedy, Is.EqualTo(AgentUnavailability.CapabilityNotEnabledRemedy("cursor")));
            });
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task HasAvailableAgentAsync_isTrueWhenAnEnabledModuleCanRun()
    {
        var packages = new FakeEnabledCapabilityPackages(FakeEnabledCapabilityPackages.Codex())
            .WithBuiltIn(FakeEnabledCapabilityPackages.Cursor(), FakeEnabledCapabilityPackages.Claude());
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Agents:codex:Command"] = command }).Build(), packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            Assert.That(await service.HasAvailableAgentAsync(CancellationToken.None), Is.True);
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task HasAvailableAgentAsync_isFalseWhenNoEnabledModuleCanRun()
    {
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection().Build()),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance);
        try
        {
            Assert.That(await service.HasAvailableAgentAsync(CancellationToken.None), Is.False);
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_lists_unknown_agent_module_ids()
    {
        var packages = FakeEnabledCapabilityPackages.FirstParty()
            .WithAgents(new StubAgentCapability { Identity = new("windsurf", "1.0.0", "Windsurf", "agent-up") });
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build(), packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);

            Assert.That(session!.Agents.Select(agent => agent.Agent), Is.EqualTo(new[] { "codex", "cursor", "claude", "windsurf" }));
            Assert.That(session.Agents.Single(agent => agent.Agent == "windsurf").DisplayName, Is.EqualTo("Windsurf"));
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_reportsExecutableNotFoundWhenThePackageIsEnabledButTheCliIsMissing()
    {
        var packages = new FakeEnabledCapabilityPackages(MissingClaude());
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build(), packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            var claude = session!.Agents.Single(agent => agent.Agent == "claude");

            Assert.Multiple(() =>
            {
                Assert.That(claude.Available, Is.False);
                Assert.That(claude.Unavailability, Is.EqualTo(AgentUnavailability.ExecutableNotFound));
                Assert.That(claude.Detail, Is.EqualTo(AgentUnavailability.ExecutableNotFoundDetail("claude")));
                Assert.That(claude.Remedy, Does.Contain("agent-up-missing-claude-acp"));
            });
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_listsScriptedTestAgentWhenTheHostIsDevelopment()
    {
        var commands = new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Agents:test-agent-scripted:Command"] = $"/definitely-missing/{AgentUnavailability.ScriptedTestAgent}"
            }).Build());
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            commands,
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance,
            host: new StubHostEnvironment(Environments.Development));
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            var scripted = session!.Agents.Single(agent => agent.Agent == AgentUnavailability.ScriptedTestAgent);

            Assert.Multiple(() =>
            {
                Assert.That(scripted.DisplayName, Is.EqualTo(AgentUnavailability.ScriptedTestAgentDisplayName));
                Assert.That(scripted.Available, Is.False);
                Assert.That(scripted.Unavailability, Is.EqualTo(AgentUnavailability.ExecutableNotFound));
                Assert.That(scripted.Remedy, Does.Contain("test-agent-scripted"));
            });
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_omitsScriptedTestAgentWhenTheHostIsProduction()
    {
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build()),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance,
            host: new StubHostEnvironment(Environments.Production));
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);

            Assert.That(session!.Agents.Select(agent => agent.Agent), Does.Not.Contain(AgentUnavailability.ScriptedTestAgent));
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_marksScriptedTestAgentAvailableWhenItsCommandExists()
    {
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var commands = new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Agents:test-agent-scripted:Command"] = command }).Build());
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            commands, _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance,
            host: new StubHostEnvironment(Environments.Development));
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            var scripted = session!.Agents.Single(agent => agent.Agent == AgentUnavailability.ScriptedTestAgent);

            Assert.That(scripted.Available, Is.True);
            Assert.That(scripted.Unavailability, Is.Null);
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_listsScriptedTestAgentWhenTheHostIsTesting()
    {
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build()),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance,
            host: new StubHostEnvironment("Testing"));
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);

            Assert.That(session!.Agents.Select(agent => agent.Agent), Does.Contain(AgentUnavailability.ScriptedTestAgent));
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_reportsSettingsRequiredWhenAnEnabledModuleLacksARequiredSetting()
    {
        var packages = new FakeEnabledCapabilityPackages(FakeEnabledCapabilityPackages.Codex())
            .WithReadiness(new CapabilityReadinessDto("codex", "Codex", true, [], ["Endpoint", "Model"]));
        var codex = await DescribeAsync(packages, "codex");

        Assert.Multiple(() =>
        {
            Assert.That(codex.Available, Is.False);
            Assert.That(codex.Unavailability, Is.EqualTo(AgentUnavailability.SettingsRequired));
            Assert.That(codex.Detail, Is.EqualTo("Codex needs Endpoint and Model before it can start."));
            Assert.That(codex.Remedy, Does.Contain("Settings"));
        });
    }

    [Test]
    public async Task GetAsync_reportsSoftwareNotFoundBeforeNotEnabledForABuiltInAgent()
    {
        var packages = new FakeEnabledCapabilityPackages()
            .WithBuiltIn(FakeEnabledCapabilityPackages.Codex())
            .WithReadiness(new CapabilityReadinessDto("codex", "Codex", false, ["nix"], []));
        var codex = await DescribeAsync(packages, "codex");

        Assert.Multiple(() =>
        {
            Assert.That(codex.Unavailability, Is.EqualTo(AgentUnavailability.SoftwareNotFound));
            Assert.That(codex.Detail, Does.Contain("nix"));
            Assert.That(codex.Remedy, Does.Contain("https://nixos.org/download"));
        });
    }

    [Test]
    public async Task GetAsync_reportsCapabilityNotEnabledForABuiltInAgentWhoseSoftwareIsFound()
    {
        var packages = new FakeEnabledCapabilityPackages().WithBuiltIn(FakeEnabledCapabilityPackages.Codex());
        var codex = await DescribeAsync(packages, "codex");

        Assert.That(codex.Unavailability, Is.EqualTo(AgentUnavailability.CapabilityNotEnabled));
        Assert.That(codex.DisplayName, Is.EqualTo("Codex"));
    }

    [Test]
    public async Task GetAsync_offersAnAgentWhoseCommandOverrideResolvesWhateverItsCapabilityState()
    {
        // The test agents take a vendor's slot through Agents:<id>:Command on hosts that have
        // none of the vendor's software, so a resolving override must make the agent available.
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var missing = new FakeEnabledCapabilityPackages(FakeEnabledCapabilityPackages.Codex())
            .WithReadiness(new CapabilityReadinessDto("codex", "Codex", false, ["codex-acp"], []));
        var disabled = new FakeEnabledCapabilityPackages(FakeEnabledCapabilityPackages.Codex())
            .WithReadiness(new CapabilityReadinessDto("codex", "Codex", false, [], []));

        var withoutSoftware = await DescribeAsync(missing, "codex", ("Agents:Codex:Command", command));
        var off = await DescribeAsync(disabled, "codex", ("Agents:Codex:Command", command));
        var noOverride = await DescribeAsync(disabled, "codex");

        Assert.That(withoutSoftware.Available, Is.True);
        Assert.That(off.Available, Is.True);
        Assert.That((noOverride.Available, noOverride.Unavailability), Is.EqualTo((false, AgentUnavailability.CapabilityNotEnabled)));
    }

    private async Task<AgentDescriptor> DescribeAsync(FakeEnabledCapabilityPackages packages, string agent, params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(configuration, packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            return session!.Agents.Single(descriptor => descriptor.Agent == agent);
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_usesEnabledPackageDisplayNameWhenNoAgentModuleIsLoaded()
    {
        var packages = new FakeEnabledCapabilityPackages(MissingClaude());
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build(), packages),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, packages);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);
            var claude = session!.Agents.Single(agent => agent.Agent == "claude");

            Assert.Multiple(() =>
            {
                Assert.That(claude.DisplayName, Is.EqualTo("claude"));
                Assert.That(claude.Available, Is.False);
                Assert.That(claude.Unavailability, Is.EqualTo(AgentUnavailability.ExecutableNotFound));
                Assert.That(claude.Remedy, Does.Contain("agent-up-missing-claude-acp"));
            });
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task GetAsync_sendsTheKindDefaultRoleWhenNoneIsStored()
    {
        var settings = new InMemoryAgentWorkspaceSettingsRepository();
        settings.Save(settings.Get(_workspace.Id) with { Member = TeamMemberKind.EpicManager });
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry),
            new FakeAgentProcessFactory(_process),
            _commands,
            _login,
            new FakeProcessEnvironmentProvider(),
            _credentials,
            new AgentSubscriptionAuth(),
            _payloads,
            _events,
            NullLogger<AgentSchedulingService>.Instance,
            null,
            _sessions,
            settings);
        try
        {
            var session = await service.GetAsync(_workspace.Id, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(session!.Role, Is.Not.Null);
                Assert.That(session.Role!.Trigger, Is.EqualTo(RoleTriggerKind.EpicTicketMerged));
                Assert.That(session.Role.Termination, Is.EqualTo(RoleTerminationKind.EpicAssessed));
            });
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task ScheduleAsync_reportsWhenTheExecutableIsMissing()
    {
        var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process),
            new AgentCommandProvider(new ConfigurationBuilder().Build()),
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance);
        try
        {
            var scheduled = await service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

            Assert.That(scheduled.Error, Does.Contain("not installed"));
            Assert.That(scheduled.Session, Is.Null);
        }
        finally
        {
            await service.DisposeAsync();
        }
    }

    [Test]
    public async Task Schedule_initializesAcpInWorktreeAndKeepsTheLiveSession()
    {
        var first = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var second = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.Multiple(() => {
            Assert.That(first.Session!.SessionId, Is.EqualTo("session-1"));
            Assert.That(_process.WorkingDirectory, Is.EqualTo("/repo"));
            Assert.That(_process.Environment!["HOME"], Is.EqualTo("/data/agent-cli-home/workspaces/test"));
            Assert.That(_process.Methods, Is.EqualTo(new[] { "initialize", "session/new" }));
            Assert.That(_process.StopCalls, Is.EqualTo(0));
            Assert.That(second.Session!.SessionId, Is.EqualTo("session-1"));
        });
    }

    [Test]
    public async Task Schedule_refusesADifferentLiveAgentAndNamesTheSession()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var second = await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(second.Error, Does.Contain("live"));
            Assert.That(second.Error, Does.Contain("session-1"));
            Assert.That(_process.StopCalls, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task Schedule_persistsWorkspaceScopedSessionSummary()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var session = _service.Get(_workspace.Id)!;
        Assert.Multiple(() =>
        {
            Assert.That(session.Sessions, Has.Count.EqualTo(1));
            Assert.That(session.Sessions![0].SessionId, Is.EqualTo("session-1"));
            Assert.That(session.Sessions[0].Agent, Is.EqualTo("codex"));
            Assert.That(session.Sessions[0].Description, Is.EqualTo("New Codex session"));
            Assert.That(session.Sessions[0].Branch, Is.EqualTo(_workspace.Branch));
        });
    }

    [Test]
    public async Task Resume_restartsAStoppedMatchingSession()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.Exit(null);

        var resumed = await _service.ResumeAsync(_workspace.Id, "session-1", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resumed.Error, Is.Null);
            Assert.That(resumed.Session!.State, Is.EqualTo("ready"));
            Assert.That(_process.Methods.Count(method => method == "session/load"), Is.EqualTo(1));
            Assert.That(_process.StartCalls, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Resume_returnsTheLiveSessionWithoutRestartingIt()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var resumed = await _service.ResumeAsync(_workspace.Id, "session-1", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resumed.Session!.SessionId, Is.EqualTo("session-1"));
            Assert.That(_process.StartCalls, Is.EqualTo(1), "a session already running is not restarted");
            Assert.That(_process.Methods, Does.Not.Contain("session/load"));
        });
    }

    [Test]
    public async Task EnsureLifecycleSession_replacesExhaustedContextWithoutDeletingItsHistory()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None);
        _process.SessionNewResult = JsonSerializer.SerializeToElement(new { sessionId = "recovered-session" });

        var recovered = await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None, fresh: true);

        Assert.That(recovered.Error, Is.Null);
        Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#1")!.SessionId, Is.EqualTo("recovered-session"));
        Assert.That(_sessions.Find(_workspace.Id, "session-1"), Is.Not.Null);
    }

    [Test]
    public async Task EnsureLifecycleSession_keepsTheSameSessionForTheSameWork()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var first = await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None);
        var created = _process.Methods.Count(method => method == "session/new");

        var again = await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Error, Is.Null);
            Assert.That(again.Error, Is.Null);
            Assert.That(_process.Methods.Count(method => method == "session/new"), Is.EqualTo(created));
            Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#1")!.SessionId, Is.EqualTo("session-1"));
        });
    }

    [Test]
    public async Task EnsureLifecycleSession_bindsTheLiveSessionOnFirstActivation()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var created = _process.Methods.Count(method => method == "session/new");

        var first = await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Error, Is.Null);
            Assert.That(_process.Methods.Count(method => method == "session/new"), Is.EqualTo(created));
            Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#1")!.SessionId, Is.EqualTo("session-1"));
        });
    }

    [Test]
    public async Task EnsureLifecycleSession_opensANewSessionWhenTheWorkChanges()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#1", "#1 Say Ahoy", CancellationToken.None);
        var afterFirst = _process.Methods.Count(method => method == "session/new");

        var next = await _service.EnsureLifecycleSessionAsync(_workspace.Id, "ticket:acme/widgets#2", "#2 Restock", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(next.Error, Is.Null);
            Assert.That(_process.Methods.Count(method => method == "session/new"), Is.EqualTo(afterFirst + 1));
            Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#2"), Is.Not.Null);
        });
    }

    [Test]
    public async Task EnsureLifecycleSession_loadsTheSavedSessionWhenTheLiveOneIsDifferent()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _sessions.Upsert(new PersistedAgentSession(
            _workspace.Id,
            "prior-session",
            "codex",
            "Checkout",
            "main",
            DateTimeOffset.UtcNow,
            "ticket:acme/widgets#1"));

        var loaded = await _service.EnsureLifecycleSessionAsync(
            _workspace.Id,
            "ticket:acme/widgets#1",
            "#1 Say Ahoy",
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.Error, Is.Null);
            Assert.That(_process.Methods, Does.Contain("session/load"));
            Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#1")!.SessionId, Is.EqualTo("prior-session"));
        });
    }

    [Test]
    public async Task EnsureLifecycleSession_keepsTheLiveSessionWhenTheSavedOneCannotLoad()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _sessions.Upsert(new PersistedAgentSession(
            _workspace.Id,
            "prior-session",
            "codex",
            "Checkout",
            "main",
            DateTimeOffset.UtcNow,
            "ticket:acme/widgets#1"));
        _process.SessionLoadFailure = new InvalidOperationException("The session is gone.");

        var kept = await _service.EnsureLifecycleSessionAsync(
            _workspace.Id,
            "ticket:acme/widgets#1",
            "#1 Say Ahoy",
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(kept.Error, Is.Null);
            Assert.That(_process.Methods, Does.Contain("session/load"));
            Assert.That(_sessions.FindByLifecycle(_workspace.Id, "ticket:acme/widgets#1")!.SessionId, Is.EqualTo("session-1"));
        });
    }

    [Test]
    public async Task Resume_releasesTheWorkspaceWhenLoadingTheSessionFails()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.Exit(null);
        _process.SessionLoadFailure = new UnauthorizedAccessException("The agent home is not readable.");

        var resumed = await _service.ResumeAsync(_workspace.Id, "session-1", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resumed.Error, Is.EqualTo("The agent home is not readable."));
            Assert.That(resumed.Session, Is.Null);
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("idle"), "the failed resume leaves no session behind");
            Assert.That(_service.Get(_workspace.Id)!.Sessions, Has.Count.EqualTo(1), "the saved session stays resumable");
        });
    }

    [Test]
    public async Task Resume_rekeysWhenAgentReturnsANewSessionId()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.SessionLoadResult = JsonSerializer.SerializeToElement(new { sessionId = "replacement" });
        _process.Exit(null);

        var resumed = await _service.ResumeAsync(_workspace.Id, "session-1", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resumed.Session!.SessionId, Is.EqualTo("replacement"));
            Assert.That(resumed.Session.Sessions!.Select(item => item.SessionId), Is.EqualTo(new[] { "replacement" }));
            Assert.That(_sessions.Find(_workspace.Id, "session-1"), Is.Null);
        });
    }

    [Test]
    public async Task SessionTitleUpdatePersistsGeneratedDescription()
    {
        await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);

        await _process.SendNotificationAsync("session/update", JsonSerializer.SerializeToElement(new
        {
            sessionUpdate = "session_info_update",
            title = "Fix the session picker"
        }));

        Assert.That(_service.Get(_workspace.Id)!.Sessions!.Single().Description, Is.EqualTo("Fix the session picker"));
    }

    [Test]
    public async Task SessionTitleFromAReplacedProcessDoesNotRetitleTheLiveSession()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var replaced = _process;
        await _service.StopAsync(_workspace.Id, CancellationToken.None);
        _process = new FakeAgentProcessProvider { SessionNewResult = JsonSerializer.SerializeToElement(new { sessionId = "session-2" }) };
        _factory.Next = _process;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        await replaced.SendNotificationAsync("session/update", JsonSerializer.SerializeToElement(new
        {
            sessionUpdate = "session_info_update",
            title = "Title from the old process"
        }));

        var saved = _service.Get(_workspace.Id)!.Sessions!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.Select(item => item.Description), Does.Not.Contain("Title from the old process"));
            Assert.That(_sessions.Find(_workspace.Id, "session-2")!.Description, Is.EqualTo("New Codex session"));
        });
    }

    [Test]
    public async Task BindAsync_recordsTheWorkspaceAgent()
    {
        var bound = await _service.BindAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(bound.Error, Is.Null);
            Assert.That(bound.Session!.BoundAgent, Is.EqualTo("codex"));
            Assert.That(_registry.GetById(_workspace.Id)!.BoundAgentModuleId, Is.EqualTo("codex"));
        });
    }

    [Test]
    public async Task BindAsync_refusesADifferentLiveAgent()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var bound = await _service.BindAsync(_workspace.Id, "claude", CancellationToken.None);

        Assert.That(bound.Error, Does.Contain("live"));
    }

    [Test]
    public async Task UnbindAsync_clearsTheBoundAgentWhenNoLiveSessionRuns()
    {
        await _service.BindAsync(_workspace.Id, "codex", CancellationToken.None);

        var unbound = await _service.UnbindAsync(_workspace.Id, CancellationToken.None);

        Assert.That(unbound.Session!.BoundAgent, Is.Null);
    }

    [Test]
    public async Task UnbindAsync_refusesWhileALiveSessionRuns()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var unbound = await _service.UnbindAsync(_workspace.Id, CancellationToken.None);

        Assert.That(unbound.Error, Does.Contain("live"));
    }

    [Test]
    public async Task ScheduleAsync_refusesADifferentBoundAgent()
    {
        await _service.BindAsync(_workspace.Id, "claude", CancellationToken.None);

        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.That(scheduled.Error, Does.Contain("bound to 'claude'"));
    }

    [Test]
    public async Task PromptAsync_enqueuesSteeringWhenAPolicyIsAttachedAndAPromptIsRunning()
    {
        _process.HoldPrompt = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _service.AttachPolicy(_workspace.Id, new AllowListedPermissionPolicy("allow-once", "allow-all"));
        var first = _service.PromptAsync(_workspace.Id, "original", CancellationToken.None);
        await WaitUntilAsync(() => _process.Methods.Contains("session/prompt"));

        var steered = await _service.PromptAsync(_workspace.Id, "steer left", CancellationToken.None);
        _process.CompletePrompt();
        await first;
        await WaitForStateAsync("ready");

        Assert.Multiple(() =>
        {
            Assert.That(steered.Error, Is.Null);
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("ready"));
        });
    }

    [Test]
    public async Task PromptAsync_queuesAnInteractiveMessageAndSendsItWhenTheTurnEnds()
    {
        _process.HoldPrompt = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var first = _service.PromptAsync(_workspace.Id, "original", CancellationToken.None);
        await WaitUntilAsync(() => _process.Prompts.Count == 1);

        var steered = await _service.PromptAsync(_workspace.Id, "steer left", CancellationToken.None);
        _process.CompletePrompt();
        await first;
        await WaitUntilAsync(() => _process.Prompts.Count == 2);
        _process.CompletePrompt();
        await WaitForStateAsync("ready");

        Assert.Multiple(() =>
        {
            Assert.That(steered.Error, Is.Null, "A message sent mid-turn is steering, not a refusal.");
            Assert.That(_process.Prompts[1], Does.Contain("steer left"));
        });
    }

    [Test]
    public async Task ScheduleAsync_offersAgentUpMcpServersToAnAgentThatSpeaksHttpMcp()
    {
        _process = new FakeAgentProcessProvider { AdvertiseHttpMcp = true };
        await using var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process), _commands,
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, null, _sessions,
            mcp: new AgentMcpServerProvider(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["urls"] = "http://0.0.0.0:5001" }).Build()));

        await service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.That(_process.SessionNewParameters.Single(), Does.Contain("http://127.0.0.1:5001/mcp/orchestration").And.Contain("\"type\":\"http\""));
    }

    [Test]
    public async Task ScheduleAsync_givesTheAgentAnMcpCredentialForItsOwnWorkspaceAndStopRevokesIt()
    {
        _process = new FakeAgentProcessProvider { AdvertiseHttpMcp = true };
        var credentials = new AgentMcpSessionService();
        await using var service = new AgentSchedulingService(
            new WorkspaceQueryController(_registry), new FakeAgentProcessFactory(_process), _commands,
            _login, new FakeProcessEnvironmentProvider(), _credentials, new AgentSubscriptionAuth(),
            _payloads, _events, NullLogger<AgentSchedulingService>.Instance, null, _sessions,
            mcp: new AgentMcpServerProvider(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["urls"] = "http://0.0.0.0:5001" }).Build()),
            mcpSessions: credentials);

        await service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var offered = JsonNode.Parse(_process.SessionNewParameters.Single())!["mcpServers"]![0]!["headers"]![0]!;
        var token = offered["value"]!.GetValue<string>();
        var before = credentials.WorkspaceFor(token);
        await service.StopAsync(_workspace.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(offered["name"]!.GetValue<string>(), Is.EqualTo(AgentMcpServerProvider.SessionHeader));
            Assert.That(before, Is.EqualTo(_workspace.Id));
            Assert.That(credentials.WorkspaceFor(token), Is.Null, "A stopped agent's credential stops working.");
        });
    }

    [Test]
    public async Task ResumeAsync_refusesASessionFromADifferentBoundAgent()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.Exit(null);
        await _registry.UpdateBoundAgentAsync(_workspace.Id, "claude");

        var resumed = await _service.ResumeAsync(_workspace.Id, "session-1", CancellationToken.None);

        Assert.That(resumed.Error, Does.Contain("bound to 'claude'"));
    }

    [Test]
    public async Task AuthenticatingPersistsTheSessionItCreates()
    {
        _process.RequireAuthentication = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        Assert.That(_service.Get(_workspace.Id)!.Sessions, Is.Empty, "nothing exists to save before sign-in succeeds");

        _service.Authenticate(_workspace.Id, "chatgpt");
        await WaitForStateAsync("ready");

        var saved = _service.Get(_workspace.Id)!.Sessions!;
        Assert.Multiple(() =>
        {
            Assert.That(saved, Has.Count.EqualTo(1));
            Assert.That(saved[0].SessionId, Is.EqualTo("session-1"));
            Assert.That(saved[0].Description, Is.EqualTo("New Codex session"));
        });
    }

    [Test]
    public async Task ConcurrentResumesSerializeWorkspaceLifecycleTransitions()
    {
        var timestamp = DateTimeOffset.UtcNow;
        _sessions.Upsert(new PersistedAgentSession(_workspace.Id, "first", "codex", "First", "main", timestamp));
        _sessions.Upsert(new PersistedAgentSession(_workspace.Id, "second", "codex", "Second", "main", timestamp));
        _process.HoldSessionLoad = true;

        var first = _service.ResumeAsync(_workspace.Id, "first", CancellationToken.None);
        await _process.SessionLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = _service.ResumeAsync(_workspace.Id, "second", CancellationToken.None);
        await Task.Delay(50);
        Assert.That(_process.StartCalls, Is.EqualTo(1), "the second resume must wait for the first transition");

        _process.CompleteSessionLoad();
        await Task.WhenAll(first, second);

        Assert.Multiple(() =>
        {
            Assert.That(_process.StartCalls, Is.EqualTo(2));
            Assert.That(_service.Get(_workspace.Id)!.SessionId, Is.EqualTo("second"));
        });
    }

    [Test]
    [TestCaseSource(nameof(MissingSessionIds))]
    public async Task Schedule_disposesTheProcessWhenSessionIdIsMissing(object payload)
    {
        _process.SessionNewResult = JsonSerializer.SerializeToElement(payload);

        var result = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Does.Contain("session ID"));
            Assert.That(_process.DisposeCalls, Is.EqualTo(1));
            Assert.That(_service.Get(_workspace.Id)!.SessionId, Is.Null);
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("idle"));
        });
    }

    [Test]
    public async Task Schedule_doesNotTreatAMissingSessionIdAsAuthentication()
    {
        _process.AdvertiseAuthMethods = true;
        _process.SessionNewResult = JsonSerializer.SerializeToElement(new { });

        var result = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Does.Contain("session ID"));
            Assert.That(_process.DisposeCalls, Is.EqualTo(1));
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("idle"));
        });
    }

    private static StubAgentCapability MissingClaude() => new()
    {
        Identity = new("claude", "1.0.0", "claude", "agent-up"),
        LaunchResult = new AgentUp.Sdk.Agent.AgentLaunchResult("agent-up-missing-claude-acp", [], null)
    };

    private static object[] MissingSessionIds =>
    [
        new object(),
        new { sessionId = 12 },
        new { sessionId = "  " }
    ];

    [Test]
    public async Task Prompt_isAcceptedImmediatelyAndAConcurrentPromptWaitsAsSteering()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.HoldPrompt = true;

        var first = await _service.PromptAsync(_workspace.Id, "first", CancellationToken.None);
        await WaitUntilAsync(() => _process.Prompts.Count == 1);
        var second = await _service.PromptAsync(_workspace.Id, "second", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Error, Is.Null);
            Assert.That(second.Error, Is.Null);
            Assert.That(_process.Prompts, Has.Count.EqualTo(1), "Only one turn runs at a time; the second waits for it.");
        });
        _process.CompletePrompt();
    }

    [Test]
    public async Task Prompt_isRejectedUntilTheAcpSessionIsReady()
    {
        _process.RequireAuthentication = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var result = await _service.PromptAsync(_workspace.Id, "hello", CancellationToken.None);

        Assert.That(result.Error, Does.Contain("not ready"));
    }

    [Test]
    public async Task Cancel_isRejectedWhenTheAcpSessionHasNotBeenCreated()
    {
        _process.RequireAuthentication = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var result = await _service.CancelAsync(_workspace.Id, CancellationToken.None);

        Assert.That(result.Error, Does.Contain("no ACP session"));
    }

    [Test]
    public async Task Authenticate_acceptsOnlyAdvertisedMethodAndCreatesSession()
    {
        _process.RequireAuthentication = true;
        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var invalid = _service.Authenticate(_workspace.Id, "unknown");
        var accepted = _service.Authenticate(_workspace.Id, "chatgpt");
        await WaitForStateAsync("ready");

        Assert.Multiple(() => {
            Assert.That(scheduled.Session!.State, Is.EqualTo("authentication_required"));
            Assert.That(scheduled.Session.AuthMethods.Single().Name, Is.EqualTo("ChatGPT subscription"));
            Assert.That(invalid.Error, Does.Contain("not offered"));
            Assert.That(accepted.Error, Is.Null);
            Assert.That(_login.MethodId, Is.EqualTo("chatgpt"));
            Assert.That(_process.Methods, Does.Not.Contain("authenticate"));
            Assert.That(_service.Get(_workspace.Id)!.SessionId, Is.EqualTo("session-1"));
        });
    }

    [Test]
    public async Task PromptWaitAsync_returnsAfterThePromptGateIsReleased()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn", completed = true });

        var queued = await _service.PromptWaitAsync(_workspace.Id, "hello", CancellationToken.None);
        var snapshot = _service.InspectLoop(_workspace.Id);

        Assert.Multiple(() =>
        {
            Assert.That(queued.Error, Is.Null);
            Assert.That(snapshot.PromptGateReleased, Is.True);
            Assert.That(snapshot.CompletedTask, Is.True);
            Assert.That(snapshot.StopReason, Is.EqualTo("end_turn"));
        });
    }

    [Test]
    public async Task PromptWaitAsync_returnsThePromptFailure()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptFailure = new InvalidOperationException("agent crashed");

        var queued = await _service.PromptWaitAsync(_workspace.Id, "hello", CancellationToken.None);

        Assert.That(queued.Error, Does.Contain("agent crashed"));
    }

    [Test]
    public async Task PromptWaitAsync_returnsWhenTheAgentEmitsInvalidJson()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptFailure = new JsonException("Truncated JSON mid-message.");

        var queued = await _service.PromptWaitAsync(_workspace.Id, "hello", CancellationToken.None);

        Assert.That(queued.Error, Does.Contain("Truncated JSON"));
    }

    [Test]
    public void InspectLoop_reportsNotFoundWhenTheWorkspaceHasNoSession()
    {
        var snapshot = _service.InspectLoop("missing-workspace");

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.StopReason, Is.Null);
            Assert.That(snapshot.BlockReason, Is.EqualTo("not-found"));
            Assert.That(snapshot.PermissionsDrained, Is.True);
        });
    }

    [Test]
    public async Task AttachPolicy_recordsTheRuleIdWhenTheAgentAsksForPermission()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        Assert.That(_service.AttachPolicy(_workspace.Id, new AllowListedPermissionPolicy("allow-once", "allow-all")), Is.True);
        _process.BeforePromptCompletes = _ => _process.RequestPermissionAsync(
            JsonSerializer.SerializeToElement(new { options = new[] { new { optionId = "allow-once" } } }));
        _process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn" });

        await _service.PromptWaitAsync(_workspace.Id, "hello", CancellationToken.None);
        var snapshot = _service.InspectLoop(_workspace.Id);

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.PermissionRuleIds, Is.EqualTo(new[] { "allow-all" }));
            Assert.That(snapshot.PermissionsDrained, Is.True);
            Assert.That(snapshot.BlockReason, Is.Null);
        });
    }

    [Test]
    public async Task PermissionDecision_returnsSelectedAcpOutcome()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var requestTask = _process.RequestPermissionAsync(_payloads.Payload(new { options = new[] { new { optionId = "allow" } } }));
        var requestId = await ReadPermissionRequestIdAsync();

        var invalid = _service.Decide(_workspace.Id, new AgentPermissionResponse(requestId, "not-offered"));
        var decided = _service.Decide(_workspace.Id, new AgentPermissionResponse(requestId, "allow"));
        var result = await requestTask;

        Assert.Multiple(() => { Assert.That(invalid, Is.False); Assert.That(decided, Is.True); Assert.That(result.GetProperty("outcome").GetProperty("optionId").GetString(), Is.EqualTo("allow")); });
    }

    [Test]
    public async Task PermissionDecision_isPublishedWithItsRequestIdSoEveryClientClosesThePrompt()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        var requestTask = _process.RequestPermissionAsync(_payloads.Payload(new { options = new[] { new { optionId = "allow" } } }));
        var requestId = await ReadPermissionRequestIdAsync();

        _service.Decide(_workspace.Id, new AgentPermissionResponse(requestId, "allow"));
        await requestTask;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var decision = await _events.SubscribeAsync(_workspace.Id, 0, timeout.Token)
            .FirstAsync(item => item.Type == "permission_decision", timeout.Token);
        Assert.That(decision.Payload.GetProperty("requestId").GetString(), Is.EqualTo(requestId));
        Assert.That(decision.Payload.GetProperty("optionId").GetString(), Is.EqualTo("allow"));
    }

    [Test]
    public async Task SessionUpdate_isForwardedWithoutChangingPayload()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        await _process.SendNotificationAsync("session/update", _payloads.Payload(new { update = new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "hello" } } }));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await using var stream = _events.SubscribeAsync(_workspace.Id, 0, timeout.Token).GetAsyncEnumerator(timeout.Token);
        await stream.MoveNextAsync();
        await stream.MoveNextAsync();
        Assert.That(await stream.MoveNextAsync(), Is.True);
        Assert.That(stream.Current.Payload.GetProperty("update").GetProperty("content").GetProperty("text").GetString(), Is.EqualTo("hello"));
    }

    [Test]
    public async Task RemovingWorkspace_stopsItsScheduledAgent()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        await _registry.RemoveAsync(_workspace.Id);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        while (_process.StopCalls == 0) await Task.Delay(10, timeout.Token);

        Assert.That(_process.StopCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task Prompt_reachesReadyAfterTheAgentFinishes()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.HoldPrompt = true;

        Assert.That((await _service.PromptAsync(_workspace.Id, "hello", CancellationToken.None)).Error, Is.Null);
        _process.CompletePrompt();
        await WaitForStateAsync("ready");

        Assert.That(_service.Get(_workspace.Id)!.Error, Is.Null);
    }

    [Test]
    public async Task Prompt_reportsAgentFailuresWithoutLeavingTheSessionBusy()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.PromptFailure = new InvalidOperationException("prompt exploded");

        Assert.That((await _service.PromptAsync(_workspace.Id, "hello", CancellationToken.None)).Error, Is.Null);
        await WaitForStateAsync("ready");

        Assert.That(_service.Get(_workspace.Id)!.Error, Does.Contain("prompt exploded"));
        Assert.That((await _service.PromptAsync(_workspace.Id, "again", CancellationToken.None)).Error, Is.Null);
    }

    [Test]
    public async Task Cancel_succeedsWhenTheSessionIsNotRunning()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var result = await _service.CancelAsync(_workspace.Id, CancellationToken.None);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task Cancel_notifiesTheRunningPrompt()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.HoldPrompt = true;
        Assert.That((await _service.PromptAsync(_workspace.Id, "hello", CancellationToken.None)).Error, Is.Null);

        var result = await _service.CancelAsync(_workspace.Id, CancellationToken.None);

        Assert.That(result.Error, Is.Null);
        Assert.That(_process.Notifications, Does.Contain("session/cancel"));
        Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("ready"));
        _process.CompletePrompt();
    }

    [Test]
    public async Task Cancel_reportsNotifyFailures()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.HoldPrompt = true;
        _process.NotifyFailure = new InvalidOperationException("cancel rejected");
        Assert.That((await _service.PromptAsync(_workspace.Id, "hello", CancellationToken.None)).Error, Is.Null);

        var result = await _service.CancelAsync(_workspace.Id, CancellationToken.None);

        Assert.That(result.Error, Does.Contain("cancel rejected"));
        _process.CompletePrompt();
    }

    [Test]
    public async Task Authenticate_returnsToAuthenticationRequiredWhenTheAgentFails()
    {
        _process.RequireAuthentication = true;
        _login.Succeeded = false;
        _login.Error = "auth failed";
        _login.Challenge = new AgentLoginChallengeDto(
            "https://cursor.com/loginDeepControl?challenge=abc",
            null,
            "Open this link and sign in with your subscription.");
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var accepted = _service.Authenticate(_workspace.Id, "chatgpt");
        await WaitForStateAsync("authentication_required");

        Assert.That(accepted.Error, Is.Null);
        Assert.That(_service.Get(_workspace.Id)!.Error, Does.Contain("auth failed"));
        Assert.That(_service.Get(_workspace.Id)!.LoginChallenge!.Url, Does.Contain("loginDeepControl"));
    }

    [Test]
    public async Task Authenticate_rejectsApiKeyMethods()
    {
        _process.RequireAuthentication = true;
        _process.AdvertiseApiKey = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var rejected = _service.Authenticate(_workspace.Id, "api-key");

        Assert.That(rejected.Error, Does.Contain("not offered"));
        Assert.That(_service.Get(_workspace.Id)!.AuthMethods.Select(method => method.Id), Does.Not.Contain("api-key"));
    }

    [Test]
    public async Task Authenticate_publishesTheSubscriptionLoginLinkWhileWaiting()
    {
        _process.RequireAuthentication = true;
        _login.Hold = true;
        _login.Challenge = new AgentLoginChallengeDto(
            "https://cursor.com/loginDeepControl?challenge=abc",
            null,
            "Open this link and sign in with your subscription.");
        await _service.ScheduleAsync(_workspace.Id, "cursor", CancellationToken.None);

        var accepted = _service.Authenticate(_workspace.Id, "chatgpt");
        await WaitUntilAsync(() => _service.Get(_workspace.Id)!.LoginChallenge?.Url is not null);

        Assert.Multiple(() =>
        {
            Assert.That(accepted.Error, Is.Null);
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("authenticating"));
            Assert.That(_service.Get(_workspace.Id)!.LoginChallenge!.Url, Does.Contain("loginDeepControl"));
        });

        _login.Release();
        await WaitForStateAsync("ready");
        Assert.That(_service.Get(_workspace.Id)!.LoginChallenge, Is.Null);
    }

    [Test]
    public async Task SubmitLoginCode_reachesTheSignInThatIsWaitingForIt()
    {
        _process.RequireAuthentication = true;
        _login.Hold = true;
        _login.ClaudeToken = "sk-ant-oat-test-token";
        _login.Challenge = new AgentLoginChallengeDto(
            "https://claude.ai/oauth/authorize?code=true",
            null,
            "Open this link, sign in, then paste the code it gives you back here.",
            AgentLoginTransport.Code,
            CanSubmitCode: true);
        await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);
        // The fake agent advertises the chatgpt method id for every kind; Authenticate validates
        // the id against what was advertised, not against the kind.
        var started = _service.Authenticate(_workspace.Id, "chatgpt");
        Assert.That(started.Error, Is.Null);
        await WaitForStateAsync("authenticating");

        var accepted = _service.SubmitLoginCode(_workspace.Id, "code-from-the-browser#state");
        await WaitUntilAsync(() => _login.Submissions.Count > 0);

        Assert.Multiple(() =>
        {
            Assert.That(accepted.Error, Is.Null);
            Assert.That(_login.Submissions[0].Kind, Is.EqualTo(AgentLoginSubmissionKind.Code));
            Assert.That(_login.Submissions[0].Value, Is.EqualTo("code-from-the-browser#state"));
        });

        _login.Release();
        await WaitForStateAsync("ready");
    }

    [Test]
    public async Task SubmitLoginCallback_reachesTheSignInThatIsWaitingForIt()
    {
        _process.RequireAuthentication = true;
        _login.Hold = true;
        _login.Challenge = new AgentLoginChallengeDto(
            "https://auth.openai.com/oauth/authorize",
            null,
            "Open this link and sign in.",
            AgentLoginTransport.Redirect,
            RedirectUri: "http://localhost:1455/auth/callback");
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _service.Authenticate(_workspace.Id, "chatgpt");
        await WaitForStateAsync("authenticating");

        var accepted = _service.SubmitLoginCallback(_workspace.Id, "http://localhost:1455/auth/callback?code=abc");
        await WaitUntilAsync(() => _login.Submissions.Count > 0);

        Assert.Multiple(() =>
        {
            Assert.That(accepted.Error, Is.Null);
            Assert.That(_login.Submissions[0].Kind, Is.EqualTo(AgentLoginSubmissionKind.Callback));
            Assert.That(_login.Submissions[0].Value, Does.Contain("code=abc"));
        });

        _login.Release();
        await WaitForStateAsync("ready");
    }

    [Test]
    public async Task SubmitLoginCode_isRefusedWhenNoSignInIsRunning()
    {
        _process.RequireAuthentication = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        var refused = _service.SubmitLoginCode(_workspace.Id, "ABCD-EFGHI");

        Assert.That(refused.Error, Does.Contain("not signing in"));
    }

    [Test]
    public void SubmitLoginCode_isNotFoundForAWorkspaceWithNoAgent()
    {
        Assert.That(_service.SubmitLoginCode(_workspace.Id, "ABCD-EFGHI").Found, Is.False);
    }

    [Test]
    public async Task Schedule_keepsANonAcpLoginErrorOnTheSession()
    {
        _process.RequireAuthentication = true;
        _process.UnauthenticatedSessionError = "Please sign in to continue.";

        var scheduled = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(scheduled.Session!.State, Is.EqualTo("authentication_required"));
            Assert.That(scheduled.Session.Error, Does.Contain("Please sign in"));
        });
    }

    [Test]
    public async Task Schedule_offersClaudeSubscriptionLoginWhenInitializeOmitsMethods()
    {
        _process.RequireAuthentication = true;
        _process.OmitAuthMethods = true;
        var scheduled = await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(scheduled.Session!.State, Is.EqualTo("authentication_required"));
            Assert.That(scheduled.Session.Error, Is.Null);
            Assert.That(scheduled.Session.AuthMethods.Single().Id, Is.EqualTo("claude-login"));
            Assert.That(scheduled.Session.AuthMethods.Single().Name, Is.EqualTo("Claude Pro"));
        });
    }

    [Test]
    public async Task Authenticate_failsClosedWhenPastedCodeSignInLeavesNoToken()
    {
        _process.RequireAuthentication = true;
        _process.OmitAuthMethods = true;
        _login.Challenge = new AgentLoginChallengeDto(
            "https://claude.ai/oauth/authorize",
            null,
            "Open this link, sign in, then paste the code it gives you back here.",
            AgentLoginTransport.Code,
            true);
        await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);

        Assert.That(_service.Authenticate(_workspace.Id, "claude-login").Error, Is.Null);
        await WaitUntilAsync(() => _service.Get(_workspace.Id)!.Error is not null);

        Assert.Multiple(() =>
        {
            Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("authentication_required"));
            Assert.That(_service.Get(_workspace.Id)!.Error, Does.Contain("subscription token"));
            Assert.That(_process.StartCalls, Is.EqualTo(1));
            Assert.That(_credentials.Token, Is.Null);
        });
    }

    [Test]
    public async Task Authenticate_storesTheClaudeSubscriptionToken()
    {
        _process.RequireAuthentication = true;
        _process.OmitAuthMethods = true;
        _login.ClaudeToken = "sk-ant-oat-test-token";
        await _service.ScheduleAsync(_workspace.Id, "claude", CancellationToken.None);

        Assert.That(_service.Authenticate(_workspace.Id, "claude-login").Error, Is.Null);
        await WaitForStateAsync("ready");

        Assert.That(_credentials.Token, Is.EqualTo("sk-ant-oat-test-token"));
        Assert.That(_process.StartCalls, Is.EqualTo(2));
    }

    [Test]
    public async Task Authenticate_ignoresStopFailuresWhenRestartingAfterLogin()
    {
        _process.RequireAuthentication = true;
        _process.StopFailure = new InvalidOperationException("could not stop");
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.That(_service.Authenticate(_workspace.Id, "chatgpt").Error, Is.Null);
        await WaitForStateAsync("ready");

        Assert.That(_process.StartCalls, Is.EqualTo(2));
    }

    [Test]
    public async Task Authenticate_returnsToAuthenticationRequiredWhenLoginThrows()
    {
        _process.RequireAuthentication = true;
        _login.Failure = new IOException("disk");
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.That(_service.Authenticate(_workspace.Id, "chatgpt").Error, Is.Null);
        await WaitForStateAsync("authentication_required");

        Assert.That(_service.Get(_workspace.Id)!.Error, Does.Contain("disk"));
    }

    [Test]
    public async Task Authenticate_stopsWaitingWhenTheSessionIsCancelled()
    {
        _process.RequireAuthentication = true;
        _login.Hold = true;
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        Assert.That(_service.Authenticate(_workspace.Id, "chatgpt").Error, Is.Null);
        await WaitUntilAsync(() => _service.Get(_workspace.Id)!.State == "authenticating");

        Assert.That((await _service.StopAsync(_workspace.Id, CancellationToken.None)).Error, Is.Null);
        Assert.That(_service.Get(_workspace.Id)!.State, Is.EqualTo("idle"));
    }

    [Test]
    public async Task Schedule_rejectsAnUnsupportedProtocolVersion()
    {
        _process.ProtocolVersion = 2;

        var result = await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        Assert.That(result.Error, Does.Contain("protocol version"));
    }

    [Test]
    public async Task ProcessExit_marksTheSessionStopped()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);

        _process.Exit("killed");
        await WaitForStateAsync("stopped");

        Assert.That(_service.Get(_workspace.Id)!.Error, Is.EqualTo("killed"));
    }

    [Test]
    public async Task Stop_reportsProcessStopFailures()
    {
        await _service.ScheduleAsync(_workspace.Id, "codex", CancellationToken.None);
        _process.StopFailure = new InvalidOperationException("could not stop");

        var result = await _service.StopAsync(_workspace.Id, CancellationToken.None);

        Assert.That(result.Error, Does.Contain("could not stop"));
    }

    private async Task<string> ReadPermissionRequestIdAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await using var stream = _events.SubscribeAsync(_workspace.Id, 0, timeout.Token).GetAsyncEnumerator(timeout.Token);
        await stream.MoveNextAsync();
        await stream.MoveNextAsync();
        if (!await stream.MoveNextAsync()) throw new InvalidOperationException("Permission request event was not published.");
        return stream.Current.Payload.GetProperty("requestId").GetString()!;
    }

    private async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private async Task WaitForStateAsync(string expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        while (_service.Get(_workspace.Id)!.State != expected) await Task.Delay(10, timeout.Token);
    }
}

internal sealed class FakeAgentProcessFactory(IAgentProcessProvider process) : IAgentProcessFactory
{
    /// <summary>The process the next Create() hands out, for a test that replaces the running one.</summary>
    public IAgentProcessProvider? Next { get; set; }

    public IAgentProcessProvider Create()
    {
        if (Next is null) return process;
        var next = Next;
        Next = null;
        return next;
    }
}

internal sealed class FakeAgentProcessProvider : IAgentProcessProvider
{
    private TaskCompletionSource<JsonElement>? _prompt;
    private TaskCompletionSource<JsonElement>? _sessionLoad;
    public event Func<string, JsonElement, Task>? Notification;
    public event Func<string, JsonElement, Task<JsonElement>>? Request;
    public event Action<string?>? Exited;
    public List<string> Methods { get; } = [];
    public List<string> Prompts { get; } = [];
    public List<string> Notifications { get; } = [];
    public string? WorkingDirectory { get; private set; }
    public IReadOnlyDictionary<string, string>? Environment { get; private set; }
    public int StartCalls { get; private set; }
    public bool HoldPrompt { get; set; }
    public bool AdvertiseHttpMcp { get; set; }
    public List<string> SessionNewParameters { get; } = [];
    public bool HoldSessionLoad { get; set; }
    public TaskCompletionSource SessionLoadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool RequireAuthentication { get; set; }
    public string UnauthenticatedSessionError { get; set; } = "Authentication required.";
    public bool AdvertiseAuthMethods { get; set; }
    public bool AdvertiseApiKey { get; set; }
    public bool OmitAuthMethods { get; set; }
    public bool Authenticated { get; private set; }
    public int StopCalls { get; private set; }
    public int DisposeCalls { get; private set; }
    public JsonElement? SessionNewResult { get; set; }
    public JsonElement? SessionLoadResult { get; set; }
    public int ProtocolVersion { get; set; } = 1;
    public Exception? AuthenticateFailure { get; set; }
    public Exception? PromptFailure { get; set; }
    public JsonElement? PromptResult { get; set; }
    public Func<CancellationToken, Task>? BeforePromptCompletes { get; set; }
    public Exception? NotifyFailure { get; set; }
    public Exception? StopFailure { get; set; }
    public Exception? SessionLoadFailure { get; set; }

    public Task StartAsync(
        string agent,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        CancellationToken cancellationToken)
    {
        StartCalls++;
        WorkingDirectory = workingDirectory;
        Environment = environment;
        return Task.CompletedTask;
    }
    public async Task<JsonElement> CallAsync(string method, object? parameters, CancellationToken cancellationToken)
    {
        Methods.Add(method);
        if (method == "authenticate")
        {
            if (AuthenticateFailure is not null) throw AuthenticateFailure;
            Authenticated = true;
            return JsonSerializer.SerializeToElement(new { });
        }
        if (method == "session/new" && RequireAuthentication && !Authenticated && StartCalls < 2)
            throw new InvalidOperationException(UnauthenticatedSessionError);
        if (method == "session/prompt")
        {
            Prompts.Add(JsonSerializer.Serialize(parameters));
            if (PromptFailure is not null) throw PromptFailure;
            if (BeforePromptCompletes is not null)
                await BeforePromptCompletes(cancellationToken);
            if (HoldPrompt)
            {
                _prompt = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return await _prompt.Task.WaitAsync(cancellationToken);
            }
            if (PromptResult is not null)
                return PromptResult.Value;
        }
        if (method == "initialize" && AdvertiseHttpMcp)
            return JsonSerializer.SerializeToElement(new { protocolVersion = ProtocolVersion, agentCapabilities = new { mcpCapabilities = new { http = true } } });
        if (method == "session/new")
            SessionNewParameters.Add(JsonSerializer.Serialize(parameters));
        if (method == "session/new")
            return SessionNewResult ?? JsonSerializer.SerializeToElement(new { sessionId = "session-1" });
        if (method == "session/load")
        {
            SessionLoadStarted.TrySetResult();
            if (SessionLoadFailure is not null) throw SessionLoadFailure;
            if (HoldSessionLoad)
            {
                _sessionLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return await _sessionLoad.Task.WaitAsync(cancellationToken);
            }
            return SessionLoadResult ?? JsonSerializer.SerializeToElement(new { });
        }
        return AuthMethodsPayload();
    }

    private JsonElement AuthMethodsPayload()
    {
        if (OmitAuthMethods)
            return JsonSerializer.SerializeToElement(new { protocolVersion = ProtocolVersion });
        if (AdvertiseApiKey)
            return JsonSerializer.SerializeToElement(new { protocolVersion = ProtocolVersion, authMethods = new[] { new { id = "api-key", name = "API Key", description = "Use an API key to authenticate" } } });
        if (RequireAuthentication || AdvertiseAuthMethods)
            return JsonSerializer.SerializeToElement(new { protocolVersion = ProtocolVersion, authMethods = new[] { new { id = "chatgpt", name = "ChatGPT subscription", description = "Use an existing subscription." } } });
        return JsonSerializer.SerializeToElement(new { protocolVersion = ProtocolVersion });
    }

    public Task NotifyAsync(string method, object? parameters, CancellationToken cancellationToken)
    {
        Notifications.Add(method);
        return NotifyFailure is null ? Task.CompletedTask : Task.FromException(NotifyFailure);
    }
    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        return StopFailure is null ? Task.CompletedTask : Task.FromException(StopFailure);
    }
    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return ValueTask.CompletedTask;
    }
    public void CompletePrompt() => _prompt!.TrySetResult(JsonSerializer.SerializeToElement(new { stopReason = "end_turn" }));
    public void CompleteSessionLoad()
    {
        HoldSessionLoad = false;
        _sessionLoad!.TrySetResult(JsonSerializer.SerializeToElement(new { }));
    }
    public Task SendNotificationAsync(string method, JsonElement payload) => Notification?.Invoke(method, payload) ?? Task.CompletedTask;
    public void Exit(string? error) => Exited?.Invoke(error);
    public async Task<JsonElement> RequestPermissionAsync(JsonElement payload)
    {
        var handler = Request ?? throw new InvalidOperationException("Permission request handler was not registered.");
        return await handler("session/request_permission", payload);
    }
}

internal sealed class FakeSubscriptionLoginProvider : IAgentSubscriptionLoginProvider
{
    private TaskCompletionSource? _hold;

    public string? MethodId { get; private set; }
    public bool Hold { get; set; }
    public bool Succeeded { get; set; } = true;
    public string? Error { get; set; }
    public string? ClaudeToken { get; set; }
    public AgentLoginChallengeDto? Challenge { get; set; }
    public Exception? Failure { get; set; }
    public List<AgentLoginSubmission> Submissions { get; } = [];

    public async Task<AgentSubscriptionLoginResult> LoginAsync(
        string agent,
        AgentCommand acpCommand,
        string methodId,
        Action<AgentLoginChallengeDto> onChallenge,
        AgentLoginInbox inbox,
        string worktree,
        CancellationToken cancellationToken)
    {
        MethodId = methodId;
        if (Failure is not null)
            throw Failure;
        if (Challenge is not null)
            onChallenge(Challenge);
        if (Hold)
        {
            _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var draining = DrainAsync(inbox, cancellationToken);
            await _hold.Task.WaitAsync(cancellationToken);
            inbox.Complete();
            await draining;
        }

        if (!Succeeded)
            return AgentSubscriptionLoginResult.Failed(Error ?? "auth failed", Challenge);
        return AgentSubscriptionLoginResult.SucceededResult(
            Challenge ?? new AgentLoginChallengeDto(null, null, null),
            ClaudeToken);
    }

    public void Release() => _hold?.TrySetResult();

    private async Task DrainAsync(AgentLoginInbox inbox, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var submission in inbox.ReadAllAsync(cancellationToken))
                Submissions.Add(submission);
        }
        catch (OperationCanceledException)
        {
            return;
        }
    }
}

internal sealed class FakeProcessEnvironmentProvider : IAgentProcessEnvironmentProvider
{
    public IReadOnlyDictionary<string, string> EnvironmentFor(string agent, string worktree) =>
        new Dictionary<string, string>(StringComparer.Ordinal) { ["HOME"] = "/data/agent-cli-home/workspaces/test" };
}

internal sealed class FakeClaudeCredentialStore : IAgentClaudeCredentialStore
{
    public string? Token { get; private set; }
    public string? Read() => Token;
    public void Write(string token) => Token = token;
}

internal sealed class StubHostEnvironment(string name) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "AgentUp.Server.Tests";
    public string ContentRootPath { get; set; } = "/";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
