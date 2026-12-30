using System.Collections.Concurrent;
using System.Text.Json;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Sdk.Agent;
using AgentUp.Server.Features.Capabilities.Interfaces;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Shared.Providers;
using Microsoft.Extensions.Hosting;

namespace AgentUp.Server.Features.Agents.Services;

public sealed class AgentSchedulingService : IAsyncDisposable
{
    public event Action<string>? StopRequested;
    private readonly WorkspaceQueryController workspaces;
    private readonly IAgentProcessFactory processes;
    private readonly AgentCommandProvider commands;
    private readonly IAgentSubscriptionLoginProvider login;
    private readonly IAgentProcessEnvironmentProvider environment;
    private readonly IAgentClaudeCredentialStore credentials;
    private readonly AgentSubscriptionAuth auth;
    private readonly AgentEventFrameProvider payloads;
    private readonly AgentEventService events;
    private readonly ILogger<AgentSchedulingService> logger;
    private readonly IEnabledCapabilityPackages? packages;
    private readonly IAgentSessionRepository? sessionRepository;
    private readonly IAgentWorkspaceSettingsRepository? settings;
    private readonly IHostEnvironment? host;
    private readonly AgentMcpServerProvider? mcp;
    private readonly AgentMcpSessionService? mcpSessions;
    private readonly ConcurrentDictionary<string, AgentSessionState> _sessions = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _lifecycleGates = new();
    private IReadOnlyList<AgentDescriptor> _descriptors;

    public AgentSchedulingService(
        WorkspaceQueryController workspaces,
        IAgentProcessFactory processes,
        AgentCommandProvider commands,
        IAgentSubscriptionLoginProvider login,
        IAgentProcessEnvironmentProvider environment,
        IAgentClaudeCredentialStore credentials,
        AgentSubscriptionAuth auth,
        AgentEventFrameProvider payloads,
        AgentEventService events,
        ILogger<AgentSchedulingService> logger,
        IEnabledCapabilityPackages? packages = null,
        IAgentSessionRepository? sessionRepository = null,
        IAgentWorkspaceSettingsRepository? settings = null,
        IHostEnvironment? host = null,
        AgentMcpServerProvider? mcp = null,
        AgentMcpSessionService? mcpSessions = null)
    {
        this.workspaces = workspaces;
        this.processes = processes;
        this.commands = commands;
        this.login = login;
        this.environment = environment;
        this.credentials = credentials;
        this.auth = auth;
        this.payloads = payloads;
        this.events = events;
        this.logger = logger;
        this.packages = packages;
        _descriptors = (packages?.AllAgents() ?? [])
            .Select(agent => new AgentDescriptor(agent.Identity.Id, false, agent.Identity.DisplayName))
            .ToArray();
        this.sessionRepository = sessionRepository;
        this.settings = settings;
        this.host = host;
        this.mcp = mcp;
        this.mcpSessions = mcpSessions;
        workspaces.WorkspaceRemoved += HandleWorkspaceRemoved;
    }

    public bool IsCoordinated(string workspaceId) =>
        _sessions.TryGetValue(workspaceId, out var state) && state.Coordinated;

    public AgentSessionDto? Get(string workspaceId) => SessionDto(workspaceId);

    public async Task<AgentSessionDto?> GetAsync(string workspaceId, CancellationToken cancellationToken)
    {
        _descriptors = await DescriptorsAsync(cancellationToken);
        return SessionDto(workspaceId);
    }

    private AgentSessionDto? SessionDto(string workspaceId)
    {
        if (workspaces.GetById(workspaceId) is null) return null;
        var session = _sessions.GetValueOrDefault(workspaceId);
        var saved = sessionRepository?.List(workspaceId)
            .Select(item => new AgentSessionSummaryDto(item.SessionId, item.Agent, item.Description, item.Branch, item.LastUsedAt)).ToArray()
            ?? [];
        var workspace = workspaces.GetById(workspaceId);
        var current = settings?.Get(workspaceId);
        return new AgentSessionDto(
            workspaceId,
            session?.Agent,
            session?.State ?? "idle",
            session?.AcpSessionId,
            session?.Error,
            _descriptors,
            session?.AuthMethods ?? [],
            session?.LoginChallenge,
            saved,
            workspace?.BoundAgentModuleId,
            LoopDto(current),
            RoleDto(current));
    }

    private static AgentLoopStatusDto? LoopDto(AgentWorkspaceSettings? current)
    {
        if (current?.Loop is null && current is not { AutonomyActive: true })
            return null;
        var loop = current.Loop;
        return new AgentLoopStatusDto(
            current.AutonomyActive,
            loop?.Phase ?? (current.AutonomyActive ? "idle" : "stopped"),
            loop?.CurrentTask?.Id,
            loop?.CurrentTask?.Number,
            loop?.CurrentTask?.Title,
            loop?.Terminal?.ToString(),
            loop?.StopReason,
            loop?.BlockReason,
            loop?.PermissionRuleIds ?? []);
    }

    private static AgentRoleRequest? RoleDto(AgentWorkspaceSettings? current)
    {
        if (current is null)
            return null;
        var role = TeamRoles.For(current.Member, current.Role);
        return new AgentRoleRequest
        {
            Prompt = role.Prompt,
            Tools = role.Tools,
            Trigger = role.Trigger,
            Termination = role.Termination,
            Review = role.Review
        };
    }

    public async Task<AgentScheduleResult> ScheduleAsync(string workspaceId, string agent, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(agent)) return new AgentScheduleResult(null, true, "The requested agent is not supported.");
        try { return await ScheduleCoreAsync(workspaceId, agent, cancellationToken); }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { return new AgentScheduleResult(null, true, exception.Message); }
    }

    /// <summary>
    /// Opens a new ACP session on the agent process already running, so the next prompt starts
    /// with no conversation behind it. The loop does this before each task attempt: what the agent
    /// said about one attempt must not steer the next. The old session stays in saved history.
    /// </summary>
    public async Task<AgentActionResult> StartFreshSessionAsync(string workspaceId, string description, CancellationToken cancellationToken)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
            if (state.State is "running")
                return AgentActionResult.Failed("The agent is in the middle of a turn.");
            if (string.IsNullOrWhiteSpace(state.AcpSessionId))
                return AgentActionResult.Failed("The workspace agent has no ACP session.");
            try
            {
                await CreateSessionAsync(state, cancellationToken);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or JsonException)
            {
                return AgentActionResult.Failed(exception.Message);
            }

            SaveSession(workspaceId, state, workspaces.GetById(workspaceId)?.Branch ?? string.Empty, description);
            events.Publish(workspaceId, "state", (await GetAsync(workspaceId, cancellationToken))!);
            return AgentActionResult.Success();
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Resumes the ACP session for a ticket, proposal, or epic when one was saved. The first
    /// activation keeps the live session the loop just opened and records it under that key;
    /// switching to different work opens a new session. The loop uses this so a later
    /// activation of the same work continues the conversation instead of starting blank.
    /// </summary>
    public async Task<AgentActionResult> EnsureLifecycleSessionAsync(
        string workspaceId,
        string lifecycleKey,
        string description,
        CancellationToken cancellationToken,
        bool fresh = false)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
            if (state.State is "running")
                return AgentActionResult.Failed("The agent is in the middle of a turn.");

            var sessions = sessionRepository;
            var saved = sessions?.FindByLifecycle(workspaceId, lifecycleKey);
            if (!fresh && sessions is not null
                && saved is not null
                && string.Equals(saved.Agent, state.Agent, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(saved.SessionId))
            {
                if (state.AcpSessionId == saved.SessionId)
                {
                    SaveSession(workspaceId, state, workspaces.GetById(workspaceId)?.Branch ?? string.Empty, description, lifecycleKey);
                    return AgentActionResult.Success();
                }

                try
                {
                    var loaded = await state.Process.CallAsync(
                        "session/load",
                        new { sessionId = saved.SessionId, cwd = state.WorkingDirectory, mcpServers = McpServers(state) },
                        cancellationToken);
                    var loadedId = ReadOptionalSessionId(loaded);
                    state.AcpSessionId = string.IsNullOrWhiteSpace(loadedId) ? saved.SessionId : loadedId;
                    state.State = "ready";
                    state.Error = null;
                    sessions.Rekey(
                        new PersistedAgentSession(
                            workspaceId,
                            state.AcpSessionId,
                            saved.Agent,
                            description,
                            workspaces.GetById(workspaceId)?.Branch ?? string.Empty,
                            DateTimeOffset.UtcNow,
                            lifecycleKey),
                        saved.SessionId);
                    events.Publish(workspaceId, "state", (await GetAsync(workspaceId, cancellationToken))!);
                    return AgentActionResult.Success();
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException or JsonException)
                {
                    logger.LogInformation(exception, "Could not load ACP session {SessionId}; opening a new one.", saved.SessionId);
                }
            }

            var live = sessions is not null && !string.IsNullOrWhiteSpace(state.AcpSessionId)
                ? sessions.Find(workspaceId, state.AcpSessionId)
                : null;
            if (!fresh && !string.IsNullOrWhiteSpace(state.AcpSessionId)
                && (live is null
                    || string.IsNullOrWhiteSpace(live.LifecycleKey)
                    || string.Equals(live.LifecycleKey, lifecycleKey, StringComparison.Ordinal)))
            {
                SaveSession(workspaceId, state, workspaces.GetById(workspaceId)?.Branch ?? string.Empty, description, lifecycleKey);
                events.Publish(workspaceId, "state", (await GetAsync(workspaceId, cancellationToken))!);
                return AgentActionResult.Success();
            }

            try
            {
                await CreateSessionAsync(state, cancellationToken);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or JsonException)
            {
                return AgentActionResult.Failed(exception.Message);
            }

            SaveSession(workspaceId, state, workspaces.GetById(workspaceId)?.Branch ?? string.Empty, description, lifecycleKey);
            events.Publish(workspaceId, "state", (await GetAsync(workspaceId, cancellationToken))!);
            return AgentActionResult.Success();
        }
        finally { gate.Release(); }
    }

    public async Task<AgentBindingResult> BindAsync(string workspaceId, string agent, CancellationToken cancellationToken)
    {
        var workspace = workspaces.GetById(workspaceId);
        if (workspace is null) return new AgentBindingResult(null, false, null);
        if (string.IsNullOrWhiteSpace(agent))
            return new AgentBindingResult(null, true, "The requested agent is not supported.");
        var agentId = NormalizeAgentId(agent);
        var fixtureRefusal = FixtureRefusal(workspaceId, agentId);
        if (fixtureRefusal is not null)
            return new AgentBindingResult(await GetAsync(workspaceId, cancellationToken), true, fixtureRefusal, 409);
        if (_sessions.TryGetValue(workspaceId, out var live)
            && !string.Equals(live.Agent, agentId, StringComparison.OrdinalIgnoreCase))
        {
            return new AgentBindingResult(
                await GetAsync(workspaceId, cancellationToken),
                true,
                $"This workspace already has a live {live.Agent} session '{live.AcpSessionId}'.",
                409);
        }

        await workspaces.UpdateBoundAgentAsync(workspaceId, agentId);
        return new AgentBindingResult(await GetAsync(workspaceId, cancellationToken), true, null, 200);
    }

    public async Task<AgentBindingResult> UnbindAsync(string workspaceId, CancellationToken cancellationToken)
    {
        var workspace = workspaces.GetById(workspaceId);
        if (workspace is null) return new AgentBindingResult(null, false, null);
        if (_sessions.TryGetValue(workspaceId, out var live) && live.State is not "stopped" and not "idle")
        {
            return new AgentBindingResult(
                await GetAsync(workspaceId, cancellationToken),
                true,
                $"This workspace already has a live {live.Agent} session '{live.AcpSessionId}'.",
                409);
        }

        await workspaces.UpdateBoundAgentAsync(workspaceId, null);
        return new AgentBindingResult(await GetAsync(workspaceId, cancellationToken), true, null, 200);
    }

    private async Task<AgentScheduleResult> ScheduleCoreAsync(string workspaceId, string agent, CancellationToken cancellationToken)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var workspace = workspaces.GetById(workspaceId);
            if (workspace is null) return new AgentScheduleResult(null, false, null);
            var agentId = NormalizeAgentId(agent);
            var fixtureRefusal = FixtureRefusal(workspaceId, agentId);
            if (fixtureRefusal is not null)
                return new AgentScheduleResult(null, true, fixtureRefusal);
            if (!await commands.IsAvailableAsync(agentId, cancellationToken)) throw new InvalidOperationException($"{agentId} ACP executable is not installed or is not on PATH.");
            if (_sessions.TryGetValue(workspaceId, out var live))
            {
                if (string.Equals(live.Agent, agentId, StringComparison.OrdinalIgnoreCase))
                    return new AgentScheduleResult(await GetAsync(workspaceId, cancellationToken), true, null);
                return new AgentScheduleResult(
                    null,
                    true,
                    $"This workspace already has a live {live.Agent} session '{live.AcpSessionId}'.");
            }
            if (!string.IsNullOrWhiteSpace(workspace.BoundAgentModuleId)
                && !string.Equals(workspace.BoundAgentModuleId, agentId, StringComparison.OrdinalIgnoreCase))
            {
                return new AgentScheduleResult(
                    null,
                    true,
                    $"This workspace is bound to '{workspace.BoundAgentModuleId}'. Unbind or change the bound agent before starting '{agentId}'.");
            }
            await workspaces.UpdateBoundAgentAsync(workspaceId, agentId);

            var state = new AgentSessionState(agentId, workspace.WorktreePath, processes.Create(agentId, workspaceId));
            if (!_sessions.TryAdd(workspaceId, state)) throw new InvalidOperationException("This workspace already has an agent.");
            BindProcess(workspaceId, state, state.Process);
            try
            {
                await state.Process.StartAsync(agentId, workspace.WorktreePath, environment.EnvironmentFor(agentId, workspace.WorktreePath), cancellationToken);
                await InitializeAsync(workspaceId, state, cancellationToken);
                await CreateSessionAsync(state, cancellationToken);
                SaveSession(workspaceId, state, workspace.Branch, $"New {DisplayName(agentId)} session");
                var scheduled = await GetAsync(workspaceId, cancellationToken);
                events.Publish(workspaceId, "state", scheduled!);
                return new AgentScheduleResult(scheduled, true, null);
            }
            catch (InvalidOperationException exception) when (
                state.AcpSessionId is null &&
                state.State != "stopped" &&
                exception.Message != MissingSessionId &&
                ShouldOfferLogin(state, exception))
            {
                if (state.AuthMethods.Count == 0)
                    state.AuthMethods = auth.Defaults(agentId);
                state.State = "authentication_required";
                state.Error = auth.IsExpectedAuthenticationRequired(exception.Message)
                    ? null
                    : exception.Message;
                var pendingAuth = await GetAsync(workspaceId, cancellationToken);
                events.Publish(workspaceId, "state", pendingAuth!);
                return new AgentScheduleResult(pendingAuth, true, null);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                _sessions.TryRemove(workspaceId, out _);
                state.Lifetime.Cancel();
                await state.Process.DisposeAsync();
                state.Lifetime.Dispose();
                state.PromptGate.Dispose();
                throw;
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Restarts the workspace agent against a saved ACP session so the transcript the user
    /// left behind comes back instead of a blank one.
    /// </summary>
    public async Task<AgentScheduleResult> ResumeAsync(string workspaceId, string sessionId, CancellationToken cancellationToken)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var workspace = workspaces.GetById(workspaceId);
            if (workspace is null) return new AgentScheduleResult(null, false, null);
            // No store means no history, so there is nothing for this workspace to resume.
            var repository = sessionRepository;
            if (repository is null) return new AgentScheduleResult(null, false, null);
            var saved = repository.Find(workspaceId, sessionId);
            if (saved is null) return new AgentScheduleResult(null, false, null);
            if (!string.IsNullOrWhiteSpace(workspace.BoundAgentModuleId)
                && !string.Equals(workspace.BoundAgentModuleId, saved.Agent, StringComparison.OrdinalIgnoreCase))
            {
                return new AgentScheduleResult(
                    null,
                    true,
                    $"This workspace is bound to '{workspace.BoundAgentModuleId}'. Session '{sessionId}' belongs to '{saved.Agent}'.");
            }
            var fixtureRefusal = FixtureRefusal(workspaceId, saved.Agent);
            if (fixtureRefusal is not null)
                return new AgentScheduleResult(null, true, fixtureRefusal);
            if (string.IsNullOrWhiteSpace(workspace.BoundAgentModuleId))
                await workspaces.UpdateBoundAgentAsync(workspaceId, saved.Agent);
            if (!await commands.IsAvailableAsync(saved.Agent, cancellationToken))
                return new AgentScheduleResult(null, true, $"{saved.Agent} ACP executable is not installed or is not on PATH.");
            if (_sessions.TryGetValue(workspaceId, out var current) && current.AcpSessionId == sessionId && current.State != "stopped")
                return new AgentScheduleResult(await GetAsync(workspaceId, cancellationToken), true, null);
            if (_sessions.ContainsKey(workspaceId)) await StopCoreAsync(workspaceId, cancellationToken);

            var state = new AgentSessionState(saved.Agent, workspace.WorktreePath, processes.Create(saved.Agent, workspaceId));
            _sessions[workspaceId] = state;
            BindProcess(workspaceId, state, state.Process);
            try
            {
                await state.Process.StartAsync(saved.Agent, workspace.WorktreePath, environment.EnvironmentFor(saved.Agent, workspace.WorktreePath), cancellationToken);
                await InitializeAsync(workspaceId, state, cancellationToken);
                var loaded = await state.Process.CallAsync("session/load", new { sessionId, cwd = workspace.WorktreePath, mcpServers = McpServers(state) }, cancellationToken);
                var loadedSessionId = ReadOptionalSessionId(loaded);
                // The agent may hand back a different id than the one we asked to load, so the
                // saved entry moves to that id rather than leaving a duplicate under the old one.
                state.AcpSessionId = string.IsNullOrWhiteSpace(loadedSessionId) ? sessionId : loadedSessionId;
                state.State = "ready";
                repository.Rekey(
                    new PersistedAgentSession(workspaceId, state.AcpSessionId, saved.Agent, saved.Description, workspace.Branch, DateTimeOffset.UtcNow, saved.LifecycleKey),
                    sessionId);
                var result = await GetAsync(workspaceId, cancellationToken);
                events.Publish(workspaceId, "state", result!);
                return new AgentScheduleResult(result, true, null);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or System.ComponentModel.Win32Exception
                    or IOException
                    or UnauthorizedAccessException
                    or OperationCanceledException)
            {
                _sessions.TryRemove(workspaceId, out _);
                state.Lifetime.Cancel();
                await state.Process.DisposeAsync();
                state.Lifetime.Dispose();
                state.PromptGate.Dispose();
                return new AgentScheduleResult(null, true, exception.Message);
            }
        }
        finally { gate.Release(); }
    }

    public AgentActionResult Authenticate(string workspaceId, string methodId)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
        if (state.State != "authentication_required") return AgentActionResult.Failed("The workspace agent is not waiting for authentication.");
        if (!state.AuthMethods.Any(method => string.Equals(method.Id, methodId, StringComparison.Ordinal)))
            return AgentActionResult.Failed("The requested authentication method was not offered by the agent.");
        var offered = state.AuthMethods.First(method => string.Equals(method.Id, methodId, StringComparison.Ordinal));
        if (auth.IsApiKeyMethod(offered.Id, offered.Name))
            return AgentActionResult.Failed("Agent-Up signs agents in with a ChatGPT, Cursor, or Claude subscription, not an API key.");
        state.State = "authenticating";
        state.Error = null;
        state.LoginInbox = new AgentLoginInbox();
        events.Publish(workspaceId, "state", Get(workspaceId)!);
        _ = RunAuthenticationAsync(workspaceId, state, methodId);
        return AgentActionResult.Success();
    }

    /// <summary>
    /// Hands a code the user copied out of the provider page to the CLI that is waiting on it.
    /// </summary>
    public AgentActionResult SubmitLoginCode(string workspaceId, string code) =>
        Submit(workspaceId, new AgentLoginSubmission(AgentLoginSubmissionKind.Code, code));

    /// <summary>
    /// Hands back a redirect the client intercepted, so it can be replayed against the loopback
    /// address the agent CLI is listening on. This is what lets a phone finish a sign-in whose
    /// callback would otherwise land on the Server host and be lost.
    /// </summary>
    public AgentActionResult SubmitLoginCallback(string workspaceId, string url) =>
        Submit(workspaceId, new AgentLoginSubmission(AgentLoginSubmissionKind.Callback, url));

    private AgentActionResult Submit(string workspaceId, AgentLoginSubmission submission)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
        if (state.LoginInbox is not { } inbox || state.State != "authenticating")
            return AgentActionResult.Failed("The workspace agent is not signing in.");
        return inbox.TrySubmit(submission)
            ? AgentActionResult.Success()
            : AgentActionResult.Failed("The sign-in is no longer accepting input.");
    }

    private async Task RunAuthenticationAsync(string workspaceId, AgentSessionState state, string methodId)
    {
        try
        {
            var acpCommand = await commands.ResolveAsync(state.Agent, state.Lifetime.Token)
                ?? throw new InvalidOperationException($"{state.Agent} ACP executable is not installed or is not on PATH.");
            var inbox = state.LoginInbox ??= new AgentLoginInbox();
            var result = await login.LoginAsync(
                state.Agent,
                acpCommand,
                methodId,
                challenge =>
                {
                    state.LoginChallenge = challenge;
                    var pending = Get(workspaceId);
                    if (pending is not null) events.Publish(workspaceId, "state", pending);
                },
                inbox,
                state.WorkingDirectory,
                state.Lifetime.Token);
            if (!result.Succeeded)
            {
                ReturnToAuthentication(state, result.Error, result.Challenge);
                return;
            }
            if (!string.IsNullOrWhiteSpace(result.ClaudeOAuthToken))
                credentials.Write(result.ClaudeOAuthToken);
            else if (auth.RequiresCapturedOauthToken(result.Challenge)
                     && string.IsNullOrWhiteSpace(credentials.Read()))
            {
                ReturnToAuthentication(
                    state,
                    "Sign-in finished without a subscription token. Paste the code from the page, then try again.",
                    result.Challenge);
                return;
            }
            await RestartProcessAsync(workspaceId, state);
            await InitializeAsync(workspaceId, state, state.Lifetime.Token);
            await CreateSessionAsync(state, state.Lifetime.Token);
            // Scheduling returned at authentication_required before it could save, so this is
            // the first point at which a session created behind sign-in exists to record.
            if (workspaces.GetById(workspaceId) is { } workspace)
                SaveSession(workspaceId, state, workspace.Branch, $"New {DisplayName(state.Agent)} session");
            state.LoginChallenge = null;
        }
        catch (OperationCanceledException) when (state.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            if (!state.Lifetime.IsCancellationRequested)
                ReturnToAuthentication(state, exception.Message, state.LoginChallenge);
        }
        finally
        {
            state.LoginInbox?.Complete();
            state.LoginInbox = null;
            var snapshot = Get(workspaceId);
            if (snapshot is not null) events.Publish(workspaceId, "state", snapshot);
        }
    }

    private static void ReturnToAuthentication(AgentSessionState state, string? error, AgentLoginChallengeDto? challenge)
    {
        state.State = "authentication_required";
        state.Error = error;
        if (challenge is not null && (challenge.Url is not null || challenge.Code is not null))
            state.LoginChallenge = challenge;
    }

    private async Task InitializeAsync(string workspaceId, AgentSessionState state, CancellationToken cancellationToken)
    {
        var initialized = await state.Process.CallAsync("initialize", new {
            protocolVersion = 1,
            clientCapabilities = new { fs = new { readTextFile = false, writeTextFile = false }, terminal = false, auth = new { terminal = false } },
            clientInfo = new { name = "Agent-Up", title = "Agent-Up", version = "1.0" }
        }, cancellationToken);
        if (!initialized.TryGetProperty("protocolVersion", out var version) || version.GetInt32() != 1)
            throw new InvalidOperationException("The configured agent does not support ACP protocol version 1.");
        state.SupportsHttpMcp = AgentMcpServerProvider.SupportsHttp(initialized);
        if (state.SupportsHttpMcp)
            state.McpSessionToken = mcpSessions?.Issue(workspaceId);
        var advertised = payloads.AuthMethods(initialized);
        var subscription = auth.KeepSubscription(advertised);
        state.AuthMethods = subscription.Count > 0 ? subscription : advertised.Count > 0 ? auth.Defaults(state.Agent) : state.AuthMethods;
        events.Publish(workspaceId, "initialized", initialized);
    }

    private async Task RestartProcessAsync(string workspaceId, AgentSessionState state)
    {
        var previous = state.Process;
        try { await previous.StopAsync(state.Lifetime.Token); }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        { logger.LogInformation(exception, "Could not stop the previous ACP process before subscription login restart."); }
        await previous.DisposeAsync();
        var next = processes.Create(state.Agent, workspaceId);
        state.Process = next;
        BindProcess(workspaceId, state, next);
        await next.StartAsync(state.Agent, state.WorkingDirectory, environment.EnvironmentFor(state.Agent, state.WorkingDirectory), state.Lifetime.Token);
    }

    private void BindProcess(string workspaceId, AgentSessionState state, IAgentProcessProvider process)
    {
        process.Notification += (method, payload) => HandleNotificationAsync(workspaceId, state, process, method, payload);
        process.Request += (method, payload) => HandleRequestAsync(workspaceId, state, method, payload, state.Lifetime.Token);
        process.Exited += error => HandleExit(workspaceId, state, process, error);
    }

    private bool ShouldOfferLogin(AgentSessionState state, InvalidOperationException exception) =>
        state.AuthMethods.Count > 0 || auth.LooksLikeAuthenticationFailure(exception.Message);

    private async Task CreateSessionAsync(AgentSessionState state, CancellationToken cancellationToken)
    {
        var session = await state.Process.CallAsync("session/new", new { cwd = state.WorkingDirectory, mcpServers = McpServers(state) }, cancellationToken);
        state.AcpSessionId = ReadSessionId(session);
        state.State = "ready";
        state.Error = null;
    }

    /// <summary>Agent-Up's own MCP servers, offered to an agent that can reach them over HTTP.</summary>
    private IReadOnlyList<object> McpServers(AgentSessionState state) =>
        mcp?.Servers(state.SupportsHttpMcp, state.McpSessionToken) ?? [];

    private static string ReadSessionId(JsonElement session)
    {
        if (!session.TryGetProperty("sessionId", out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException(MissingSessionId);
        var sessionId = value.GetString();
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new InvalidOperationException(MissingSessionId);
        return sessionId;
    }

    private static string? ReadOptionalSessionId(JsonElement session) =>
        session.ValueKind == JsonValueKind.Object && session.TryGetProperty("sessionId", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private void SaveSession(
        string workspaceId,
        AgentSessionState state,
        string branch,
        string description,
        string? lifecycleKey = null)
    {
        if (state.AcpSessionId is null) return;
        sessionRepository?.Upsert(new PersistedAgentSession(
            workspaceId,
            state.AcpSessionId,
            state.Agent,
            description,
            branch,
            DateTimeOffset.UtcNow,
            lifecycleKey));
    }

    // Unlike interactive steering a delegation must own precisely one turn. Never enqueue it
    // behind somebody else's prompt, or cancel the next turn when a cancellation races a reply.
    public async Task<string> CoordinateAsync(string workspaceId, string sessionId, string message,
        Action<bool> approval, CancellationToken token)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(token);
        AgentSessionState state;
        Task<JsonElement> turn;
        try
        {
            if (!_sessions.TryGetValue(workspaceId, out var current) || current.AcpSessionId != sessionId ||
                current.State != "ready" || current.PermissionPolicy != null || !current.Permissions.IsEmpty ||
                current.Coordinated || !current.Steering.IsEmpty || !await current.PromptGate.WaitAsync(0, token))
                throw new InvalidOperationException("The selected chat is busy or has changed.");
            if (settings?.Get(workspaceId) is { AutonomyActive: true } or { HostConnectionAuthorized: true })
            {
                current.PromptGate.Release();
                throw new InvalidOperationException("The selected member is no longer available.");
            }
            if (mcpSessions?.Reserve(workspaceId) == false)
            {
                current.PromptGate.Release();
                throw new InvalidOperationException("The previous delegation is still stopping.");
            }
            state = current;
            state.Coordinated = true;
            var started = false;
            try
            {
                token.ThrowIfCancellationRequested();
                StartPrompt(workspaceId, state, message);
                turn = state.PromptCompletion!.Task;
                started = true;
            }
            finally
            {
                if (!started)
                {
                    mcpSessions?.Release(workspaceId);
                    state.Coordinated = false;
                    state.PromptGate.Release();
                }
            }
        }
        finally { gate.Release(); }

        try
        {
            while (!turn.IsCompleted)
            {
                approval(!state.Permissions.IsEmpty);
                await Task.WhenAny(turn, Task.Delay(500, token));
                token.ThrowIfCancellationRequested();
            }
            var result = await turn;
            token.ThrowIfCancellationRequested();
            if (ReadStopReason(result) != "end_turn" || state.LastReply.Length == 0)
                throw new InvalidOperationException("The chat ended without a final reply.");
            return state.LastReply.ToString(0, Math.Min(4000, state.LastReply.Length));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !turn.IsCompleted)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            foreach (var request in state.Permissions.Values) request.Completion.TrySetCanceled();
            await state.Process.NotifyAsync("session/cancel", new { sessionId }, timeout.Token);
            await turn.WaitAsync(timeout.Token);
            throw;
        }
        finally
        {
            // A cancellation notification can fail. The old turn must remain fenced until it exits.
            if (turn.IsCompleted) Release();
            else _ = turn.ContinueWith(_ => Release(), TaskScheduler.Default);
            void Release()
            {
                mcpSessions?.Release(workspaceId);
                state.Coordinated = false;
            }
        }
    }

    public async Task<AgentActionResult> PromptAsync(string workspaceId, string message, CancellationToken cancellationToken)
    {
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try { return await PromptCoreAsync(workspaceId, message, cancellationToken); }
        finally { gate.Release(); }
    }

    private async Task<AgentActionResult> PromptCoreAsync(string workspaceId, string message, CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
        if (string.IsNullOrWhiteSpace(state.AcpSessionId) || state.State is not "ready" and not "running")
            return AgentActionResult.Failed("The workspace agent is not ready for a prompt.");
        if (state.Coordinated) return AgentActionResult.Failed("The coordinator owns this turn.");
        if (!await state.PromptGate.WaitAsync(0, cancellationToken))
        {
            // A message sent while a turn runs steers the next turn rather than being refused:
            // the unattended loop folds it into its next prompt, and an interactive session sends
            // it as soon as the running turn ends. Either way the running turn is not interrupted.
            state.Steering.Enqueue(message);
            events.Publish(workspaceId, "user_message", new { text = message, steering = true });
            return AgentActionResult.Success();
        }
        StartPrompt(workspaceId, state, message);
        return AgentActionResult.Success();
    }

    /// <summary>Runs one turn; the caller already holds the prompt gate.</summary>
    private void StartPrompt(string workspaceId, AgentSessionState state, string message, bool announce = true)
    {
        state.State = "running";
        state.Error = null;
        // Queued steering was already shown to every client when it arrived.
        if (announce)
            events.Publish(workspaceId, "user_message", new { text = message });
        events.Publish(workspaceId, "state", Get(workspaceId)!);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        state.PromptCompletion = completion;
        state.LoopBlock = null;
        _ = RunPromptAsync(workspaceId, state, message, completion);
    }

    /// <summary>
    /// After an interactive turn, sends the steering that arrived while it ran. The loop drives
    /// its own next turn and drains steering into it, so a session under a policy is left alone.
    /// </summary>
    private async Task ContinueWithSteeringAsync(string workspaceId, AgentSessionState state)
    {
        if (state.PermissionPolicy is not null || state.Lifetime.IsCancellationRequested || state.Steering.IsEmpty)
            return;
        if (!await state.PromptGate.WaitAsync(TimeSpan.Zero))
            return;
        if (!state.Steering.TryDequeue(out var next))
        {
            state.PromptGate.Release();
            return;
        }

        StartPrompt(workspaceId, state, next, announce: false);
    }

    public async Task<AgentActionResult> PromptWaitAsync(string workspaceId, string message, CancellationToken cancellationToken)
    {
        var queued = await PromptAsync(workspaceId, message, cancellationToken);
        if (!queued.Found || queued.Error is not null) return queued;
        if (!_sessions.TryGetValue(workspaceId, out var state) || state.PromptCompletion is null)
            return queued;
        try
        {
            await state.PromptCompletion.Task.WaitAsync(cancellationToken);
            return AgentActionResult.Success();
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or OperationCanceledException or JsonException)
        {
            return AgentActionResult.Failed(exception.Message);
        }
    }

    public bool AttachPolicy(string workspaceId, IAgentPermissionPolicy? policy)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state)) return false;
        if (state.Coordinated && policy != null) return false;
        state.PermissionPolicy = policy;
        if (policy is null)
            state.LoopBlock = null;
        return true;
    }

    public void BeginLoopTask(string workspaceId)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state))
            return;
        state.TranscriptEvents = 0;
        state.PermissionRuleIds.Clear();
        state.LoopBlock = null;
        state.ConsecutiveNoProgress = 0;
        state.LastPromptResult = null;
        state.SawToolCall = false;
    }

    public LoopInspection InspectLoop(string workspaceId)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state))
            return new LoopInspection([], true, true, 0, false, null, "not-found", false);
        var stop = ReadStopReason(state.LastPromptResult);
        var completed = ReadCompleted(state.LastPromptResult);
        return new LoopInspection(
            [.. state.PermissionRuleIds],
            state.Permissions.IsEmpty,
            state.PromptGate.CurrentCount == 1,
            state.TranscriptEvents,
            completed,
            stop,
            state.LoopBlock,
            state.SawToolCall,
            state.LastReply.ToString(),
            state.RepeatedFailures);
    }

    private async Task RunPromptAsync(
        string workspaceId, AgentSessionState state, string message, TaskCompletionSource<JsonElement> completion)
    {
        Exception? failure = null;
        JsonElement result = default;
        var succeeded = false;
        try
        {
            state.SawToolCall = false;
            state.LastReply.Clear();
            state.LastFailure = null;
            state.RepeatedFailures = 0;
            state.ToolCalls.Clear();
            var delivered = DrainSteering(state, message);
            result = await state.Process.CallAsync("session/prompt", new {
                sessionId = state.AcpSessionId,
                prompt = new[] { new { type = "text", text = delivered } }
            }, state.Lifetime.Token);
            if (result.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                result = JsonSerializer.SerializeToElement(new { });
            state.LastPromptResult = result;
            events.Publish(workspaceId, "prompt_result", result);
            state.State = "ready";
            events.Publish(workspaceId, "state", Get(workspaceId)!);
            succeeded = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or OperationCanceledException or JsonException)
        {
            var text = auth.PromptFailure(exception.Message, DisplayName(state.Agent), packages?.GetAgent(state.Agent) is not { Login: null });
            failure = text == exception.Message ? exception : new InvalidOperationException(text, exception);
            if (!state.Lifetime.IsCancellationRequested)
            {
                state.State = "ready";
                state.Error = text;
                events.Publish(workspaceId, "state", Get(workspaceId)!);
            }
        }
        finally
        {
            try { state.PromptGate.Release(); }
            catch (ObjectDisposedException) { completion.TrySetCanceled(); }
        }

        if (succeeded)
        {
            completion.TrySetResult(result);
            await ContinueWithSteeringAsync(workspaceId, state);
        }
        else if (failure is not null)
            completion.TrySetException(failure);
        else
            completion.TrySetCanceled();
    }

    public async Task<AgentActionResult> CancelAsync(string workspaceId, CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(workspaceId, out var state)) return AgentActionResult.NotFound();
        if (string.IsNullOrWhiteSpace(state.AcpSessionId))
            return AgentActionResult.Failed("The workspace agent has no ACP session.");
        if (state.State is not "running")
            return AgentActionResult.Success();
        try
        {
            await state.Process.NotifyAsync("session/cancel", new { sessionId = state.AcpSessionId }, cancellationToken);
            state.State = "ready";
            events.Publish(workspaceId, "state", Get(workspaceId)!);
            return AgentActionResult.Success();
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            return AgentActionResult.Failed(exception.Message);
        }
    }

    public bool Decide(string workspaceId, AgentPermissionResponse response)
    {
        return _sessions.TryGetValue(workspaceId, out var state)
            && state.Permissions.TryGetValue(response.RequestId, out var permission)
            && permission.OptionIds.Contains(response.OptionId)
            && state.Permissions.TryRemove(response.RequestId, out _)
            && permission.Completion.TrySetResult(response.OptionId);
    }

    public async Task<AgentActionResult> StopAsync(string workspaceId, CancellationToken cancellationToken)
    {
        StopRequested?.Invoke(workspaceId);
        var gate = LifecycleGate(workspaceId);
        await gate.WaitAsync(cancellationToken);
        try { return await StopCoreAsync(workspaceId, cancellationToken); }
        finally { gate.Release(); }
    }

    /// <summary>Stops the workspace agent for a caller that already holds the lifecycle gate.</summary>
    private async Task<AgentActionResult> StopCoreAsync(string workspaceId, CancellationToken cancellationToken)
    {
        if (!_sessions.TryRemove(workspaceId, out var state)) return AgentActionResult.NotFound();
        mcpSessions?.Revoke(workspaceId);
        state.Lifetime.Cancel();
        foreach (var permission in state.Permissions.Values) permission.Completion.TrySetCanceled(cancellationToken);
        string? error = null;
        try { await state.Process.StopAsync(cancellationToken); }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        { error = exception.Message; }
        await state.Process.DisposeAsync();
        state.Lifetime.Dispose();
        state.PromptGate.Dispose();
        events.Publish(workspaceId, "state", Get(workspaceId)!);
        events.Remove(workspaceId);
        return error is null ? AgentActionResult.Success() : AgentActionResult.Failed(error);
    }

    private SemaphoreSlim LifecycleGate(string workspaceId) => _lifecycleGates.GetOrAdd(workspaceId, _ => new SemaphoreSlim(1, 1));

    private Task HandleNotificationAsync(
        string workspaceId, AgentSessionState state, IAgentProcessProvider process, string method, JsonElement payload)
    {
        var update = payload.TryGetProperty("update", out var nested) ? nested : payload;
        // A replaced process can still emit a title for the session it used to serve, and
        // writing that onto whatever runs now would retitle a different session.
        if (method == "session/update" && IsCurrent(workspaceId, state, process)
            && update.TryGetProperty("sessionUpdate", out var kind)
            && (kind.GetString()?.Contains("session_info", StringComparison.OrdinalIgnoreCase) == true
                || string.Equals(kind.GetString(), "title", StringComparison.OrdinalIgnoreCase))
            && update.TryGetProperty("title", out var title) && !string.IsNullOrWhiteSpace(title.GetString())
            && workspaces.GetById(workspaceId) is { } workspace)
            SaveSession(workspaceId, state, workspace.Branch, title.GetString()!);
        if (method == "session/update"
            && update.TryGetProperty("sessionUpdate", out var updateKind)
            && (updateKind.GetString()?.Contains("tool", StringComparison.OrdinalIgnoreCase) == true
                || updateKind.GetString()?.Contains("function", StringComparison.OrdinalIgnoreCase) == true))
            state.SawToolCall = true;
        if (method == "session/update")
        {
            CountRepeatedFailure(state, update);
            if (update.TryGetProperty("toolCallId", out var toolCallId) && toolCallId.ValueKind == JsonValueKind.String)
                state.ToolCalls[toolCallId.GetString()!] = update.Clone();
        }
        if (method == "session/update"
            && update.TryGetProperty("sessionUpdate", out var replyKind)
            && replyKind.GetString() == "agent_message_chunk"
            && update.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Object
            && content.TryGetProperty("text", out var text))
            state.LastReply.Append(text.GetString());
        state.TranscriptEvents++;
        events.Publish(workspaceId, method == "session/update" ? "session_update" : method, payload);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Counts a tool call failing the same way again. A finished tool call of any other outcome
    /// breaks the run, so only an agent repeating one mistake accumulates.
    /// </summary>
    private static void CountRepeatedFailure(AgentSessionState state, JsonElement update)
    {
        if (!update.TryGetProperty("sessionUpdate", out var kind) || kind.GetString() != "tool_call_update"
            || !update.TryGetProperty("status", out var status))
            return;
        var outcome = status.GetString();
        if (outcome == "failed")
        {
            var title = update.TryGetProperty("title", out var named) ? named.GetString() : null;
            var output = update.TryGetProperty("rawOutput", out var raw) ? raw.GetRawText() : string.Empty;
            var failure = $"{title}\n{output}";
            state.RepeatedFailures = string.Equals(failure, state.LastFailure, StringComparison.Ordinal) ? state.RepeatedFailures + 1 : 1;
            state.LastFailure = failure;
        }
        else if (outcome == "completed")
        {
            state.LastFailure = null;
            state.RepeatedFailures = 0;
        }
    }

    private static string DrainSteering(AgentSessionState state, string message)
    {
        var extras = new List<string>();
        while (state.Steering.TryDequeue(out var item))
            extras.Add(item);
        if (extras.Count == 0)
            return message;
        return message
               + "\n\nSteering from the operator (advisory; do not rewrite the task):\n"
               + string.Join("\n", extras);
    }

    private async Task<JsonElement> HandleRequestAsync(
        string workspaceId, AgentSessionState state, string method, JsonElement payload, CancellationToken cancellationToken)
    {
        if (method != "session/request_permission") throw new InvalidOperationException($"ACP client method '{method}' is not supported.");
        var optionIds = payloads.PermissionOptionIds(payload);
        if (optionIds.Count == 0) throw new InvalidOperationException("The ACP agent requested permission without valid options.");
        if (state.PermissionPolicy is { } policy)
            return ResolvePolicy(workspaceId, state, payload, policy);
        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!state.Permissions.TryAdd(requestId, new PendingAgentPermission(optionIds, completion))) throw new InvalidOperationException("Could not register permission request.");
        events.Publish(workspaceId, "permission_request", new { requestId, request = payload });
        string? decided = null;
        try
        {
            decided = await completion.Task.WaitAsync(cancellationToken);
            return payloads.Payload(new { outcome = new { outcome = "selected", optionId = decided } });
        }
        finally
        {
            state.Permissions.TryRemove(requestId, out _);
            // Every client replaying the stream needs to see the request close, not only the one
            // that answered it; a null option means the turn ended before anyone decided.
            events.Publish(workspaceId, "permission_decision", new { requestId, blocked = false, ruleId = (string?)null, optionId = decided });
        }
    }

    private JsonElement ResolvePolicy(
        string workspaceId,
        AgentSessionState state,
        JsonElement payload,
        IAgentPermissionPolicy policy)
    {
        var request = AgentPermissionRequestProvider.WithAnnouncedToolCall(payload, state.ToolCalls);
        var decision = policy.Decide(request);
        if (decision is null)
        {
            state.LoopBlock = "blocked:policy";
            logger.LogInformation("The permission policy for workspace {WorkspaceId} refused {ToolCall}.", workspaceId,
                request.TryGetProperty("toolCall", out var refused) ? refused.GetRawText() : request.GetRawText());
            events.Publish(workspaceId, "permission_decision", new { blocked = true, ruleId = (string?)null, request });
            return AgentPermissionRequestProvider.RejectOption(payload) is { } reject
                ? payloads.Payload(new { outcome = new { outcome = "selected", optionId = reject } })
                : payloads.Payload(new { outcome = new { outcome = "cancelled" } });
        }

        state.PermissionRuleIds.Add(decision.RuleId);
        events.Publish(workspaceId, "permission_decision", new { blocked = false, ruleId = decision.RuleId, optionId = decision.OptionId });
        return payloads.Payload(new { outcome = new { outcome = "selected", optionId = decision.OptionId } });
    }

    private static string? ReadStopReason(JsonElement? result)
    {
        if (result is not { } payload || payload.ValueKind != JsonValueKind.Object) return null;
        return payload.TryGetProperty("stopReason", out var stop) && stop.ValueKind == JsonValueKind.String
            ? stop.GetString()
            : null;
    }

    private static bool ReadCompleted(JsonElement? result)
    {
        if (result is not { } payload || payload.ValueKind != JsonValueKind.Object) return false;
        return payload.TryGetProperty("completed", out var completed)
               && completed.ValueKind == JsonValueKind.True;
    }

    /// <summary>Whether this session and process are still the ones serving the workspace.</summary>
    private bool IsCurrent(string workspaceId, AgentSessionState state, IAgentProcessProvider process) =>
        _sessions.TryGetValue(workspaceId, out var current)
        && ReferenceEquals(current, state)
        && ReferenceEquals(current.Process, process);

    private void HandleExit(string workspaceId, AgentSessionState state, IAgentProcessProvider process, string? error)
    {
        if (!IsCurrent(workspaceId, state, process)) return;
        state.State = "stopped"; state.Error = error;
        if (error is null)
            logger.LogInformation("Agent for workspace {WorkspaceId} exited.", LogSafeIdentifier.Of(workspaceId));
        else
            logger.LogInformation("Agent for workspace {WorkspaceId} exited with an error.", LogSafeIdentifier.Of(workspaceId));
        var snapshot = Get(workspaceId);
        if (snapshot is not null) events.Publish(workspaceId, "state", snapshot);
    }

    private void HandleWorkspaceRemoved(string workspaceId) => _ = StopRemovedWorkspaceAsync(workspaceId);

    private async Task StopRemovedWorkspaceAsync(string workspaceId)
    {
        try
        {
            await StopAsync(workspaceId, CancellationToken.None);
            sessionRepository?.RemoveWorkspace(workspaceId);
            settings?.Remove(workspaceId);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        { logger.LogWarning(exception, "Could not stop the agent for removed workspace {WorkspaceId}.", LogSafeIdentifier.Of(workspaceId)); }
    }

    public async Task<bool> HasAvailableAgentAsync(CancellationToken cancellationToken)
    {
        var descriptors = await DescriptorsAsync(cancellationToken);
        return descriptors.Any(descriptor => descriptor.Available);
    }

    private async Task<IReadOnlyList<AgentDescriptor>> DescriptorsAsync(CancellationToken cancellationToken)
    {
        var builtIn = packages?.AllAgents() ?? [];
        var listed = builtIn.Select(agent => agent.Identity.Id)
            .Concat(IncludeDevelopmentAgents ? [AgentUnavailability.ScriptedTestAgent] : [])
            .Concat(commands.InProcessConfigured(InProcessAgents.Ollama) ? [InProcessAgents.Ollama] : [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var descriptors = new AgentDescriptor[listed.Count];
        for (var index = 0; index < listed.Count; index++)
            descriptors[index] = await DescribeAsync(listed[index], builtIn, cancellationToken);
        return descriptors;
    }

    /// <summary>
    /// One agent row, with the first gap that keeps it from starting: missing software before a
    /// disabled capability, because enabling is refused until the software is found, and a
    /// disabled capability before missing settings, because settings appear once it is enabled.
    /// </summary>
    private async Task<AgentDescriptor> DescribeAsync(
        string agentId,
        IReadOnlyList<IAgentCapability> builtIn,
        CancellationToken cancellationToken)
    {
        var module = builtIn.FirstOrDefault(agent =>
            agent.Identity.Id.Equals(agentId, StringComparison.OrdinalIgnoreCase));
        var readiness = packages?.Readiness(agentId);
        var developmentAgent = agentId.Equals(AgentUnavailability.ScriptedTestAgent, StringComparison.OrdinalIgnoreCase)
            || InProcessAgents.IsInProcess(agentId);
        var displayName = module?.Identity.DisplayName ?? DisplayName(agentId);
        var supportsPermissionRequests = module?.SupportsPermissionRequests ?? true;
        // A command that resolves is offered, configured override included: that override is how
        // the test agents take a vendor's slot on a host without the vendor's CLI.
        if (await commands.IsAvailableAsync(agentId, cancellationToken))
            return new AgentDescriptor(agentId, true, displayName, supportsPermissionRequests);

        if (readiness is { Available: false })
        {
            return new AgentDescriptor(
                agentId,
                false,
                displayName,
                supportsPermissionRequests,
                AgentUnavailability.SoftwareNotFound,
                AgentUnavailability.SoftwareNotFoundDetail(displayName, readiness.MissingSoftware),
                AgentUnavailability.SoftwareNotFoundRemedy(readiness.MissingSoftware));
        }

        if (readiness is { Enabled: false } || (readiness is null && !developmentAgent))
        {
            return new AgentDescriptor(
                agentId,
                false,
                displayName,
                supportsPermissionRequests,
                AgentUnavailability.CapabilityNotEnabled,
                AgentUnavailability.CapabilityNotEnabledDetail(displayName),
                AgentUnavailability.CapabilityNotEnabledRemedy(agentId));
        }

        if (readiness is { MissingSettings.Count: > 0 })
        {
            return new AgentDescriptor(
                agentId,
                false,
                displayName,
                supportsPermissionRequests,
                AgentUnavailability.SettingsRequired,
                AgentUnavailability.SettingsRequiredDetail(displayName, readiness.MissingSettings),
                AgentUnavailability.SettingsRequiredRemedy(displayName));
        }

        return new AgentDescriptor(
            agentId,
            false,
            displayName,
            supportsPermissionRequests,
            AgentUnavailability.ExecutableNotFound,
            AgentUnavailability.ExecutableNotFoundDetail(agentId),
            AgentUnavailability.ExecutableNotFoundRemedy(commands.LaunchCommandName(agentId), agentId));
    }

    /// <summary>
    /// Authors and dev reviewers work on code through an ACP coding CLI; PM reviewers skip that
    /// layer and run in-process. Binding the other kind would hand a PM a filesystem or strip a
    /// developer of one, so it is refused with the member kind named.
    /// </summary>
    private string? FixtureRefusal(string workspaceId, string agentId)
    {
        var member = settings?.Get(workspaceId).Member ?? TeamMemberKind.Author;
        var grants = TeamMemberGrants.For(member);
        var fixture = InProcessAgents.FixtureOf(agentId);
        return grants.AllowsFixture(fixture)
            ? null
            : $"A {member} team member runs {FixtureName(grants.Fixture)} agent; '{agentId}' is {FixtureName(fixture)} agent.";
    }

    private static string FixtureName(AgentFixtureKind fixture) => fixture switch
    {
        AgentFixtureKind.InProcess => "an in-process",
        _ => "an ACP coding"
    };

    private bool IncludeDevelopmentAgents =>
        host is not null && (host.IsDevelopment() || host.IsEnvironment("Testing"));

    private string NormalizeAgentId(string agent)
    {
        var listed = _descriptors.FirstOrDefault(descriptor =>
            descriptor.Agent.Equals(agent, StringComparison.OrdinalIgnoreCase));
        if (listed is not null)
            return listed.Agent;
        return packages?.AllAgents()
                   .FirstOrDefault(module => module.Identity.Id.Equals(agent, StringComparison.OrdinalIgnoreCase))?.Identity.Id
               ?? agent;
    }

    private const string MissingSessionId = "The ACP agent did not return a session ID.";

    private static string DisplayName(string agent) => agent.ToLowerInvariant() switch
    {
        "codex" => "Codex",
        "cursor" => "Cursor",
        "claude" => "Claude",
        "opencode" => "OpenCode",
        AgentUnavailability.ScriptedTestAgent => AgentUnavailability.ScriptedTestAgentDisplayName,
        InProcessAgents.Ollama => InProcessAgents.OllamaDisplayName,
        _ => agent
    };

    public async ValueTask DisposeAsync()
    {
        workspaces.WorkspaceRemoved -= HandleWorkspaceRemoved;
        foreach (var state in _sessions.Values)
        {
            state.Lifetime.Cancel();
            await state.Process.DisposeAsync();
            state.Lifetime.Dispose();
            state.PromptGate.Dispose();
        }
        _sessions.Clear();
        foreach (var gate in _lifecycleGates.Values) gate.Dispose();
        _lifecycleGates.Clear();
    }
}
