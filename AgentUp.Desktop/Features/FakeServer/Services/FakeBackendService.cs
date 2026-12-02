using System.Text.Json;
using System.Text.Json.Nodes;
using AgentUp.Desktop.Features.FakeServer.DTOs;
using AgentUp.Desktop.Features.FakeServer.Models;
using AgentUp.Desktop.Features.FakeServer.Providers;

namespace AgentUp.Desktop.Features.FakeServer.Services;

public sealed class FakeBackendService
{
    private readonly FakeServerDefinition _template;
    private readonly FakeApplicationPageProvider _pages;
    private readonly Action<int, Action> _schedule;
    private readonly Lock _gate = new();
    private FakeServerDefinition _state;
    private readonly Dictionary<string, List<FakeServerEvent>> _agentEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Action<FakeServerEvent>>> _agentListeners = new(StringComparer.Ordinal);
    private readonly List<Action<string>> _workspaceListeners = [];
    private readonly Dictionary<string, JsonArray> _appTemplates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _steering = new(StringComparer.Ordinal);
    /// <summary>Permission policy rules saved in this session, per workspace.</summary>
    private readonly Dictionary<string, JsonArray> _permissionPolicies = new(StringComparer.Ordinal);
    /// <summary>Files edited by hand in this session, per workspace.</summary>
    private readonly Dictionary<string, Dictionary<string, string>> _fileEdits = new(StringComparer.Ordinal);
    private int _lifecycleGeneration;
    private int _loopGeneration;
    private bool _autonomyEnabled;
    /// <summary>Team member kind per workspace. Missing is Author.</summary>
    private readonly Dictionary<string, string> _memberKinds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _memberSystemPrompts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _memberCustomizations = new(StringComparer.OrdinalIgnoreCase);
    private long _agentSequence;

    public const int StartPhaseMilliseconds = 10000;

    public FakeBackendService(
        FakeServerDefinition definition,
        FakeApplicationPageProvider? pages = null,
        Action<int, Action>? schedule = null)
    {
        _template = definition;
        _state = definition.Clone();
        _pages = pages ?? new FakeApplicationPageProvider();
        _schedule = schedule ?? ((delay, work) =>
        {
            _ = Task.Delay(TimeSpan.FromMilliseconds(delay)).ContinueWith(_ => work(), TaskScheduler.Default);
        });
        CaptureTemplates();
        SeedAgentHistory();
    }

    public FakeServerConnectionDto Catalog(string? activeServerId)
        => new(FakeServerIdentity.Id, FakeServerIdentity.Url, FakeServerIdentity.DisplayName,
            string.Equals(activeServerId, FakeServerIdentity.Id, StringComparison.Ordinal));

    public bool Matches(Uri? uri) => FakeServerIdentity.Matches(uri);

    public bool Matches(string? url) => FakeServerIdentity.Matches(url);

    public void Reset()
    {
        lock (_gate)
        {
            _state = _template.Clone();
            _fileEdits.Clear();
            _permissionPolicies.Clear();
            _agentEvents.Clear();
            // The sequence keeps climbing across a reset: a chat still holding a cursor from before
            // it must not skip the reseeded history or anything after it.
            _autonomyEnabled = false;
            _loopGeneration++;
            _tokens.Clear();
            _memberKinds.Clear();
            _memberSystemPrompts.Clear();
            _memberCustomizations.Clear();
            _tokens["bob"] = ("github", "https://github.com", "demo");
            CancelLifecycle();
            CaptureTemplates();
            SeedAgentHistory();
        }
    }

    public string? ApplicationHtml(int allocatedPort)
    {
        lock (_gate)
        {
            var page = FindPageName(allocatedPort);
            return page is null ? null : _state.Pages?[page]?.GetValue<string>();
        }
    }

    public string? ApplicationHtml(string page)
    {
        lock (_gate)
            return _state.Pages?[page]?.GetValue<string>();
    }

    public Uri WriteApplicationPage(string workspaceId, string tabKey, string html)
        => _pages.Write(workspaceId, tabKey, html);

    public FakeBackendResponseDto Handle(FakeBackendRequestDto request)
    {
        var method = request.Method.ToUpperInvariant();
        var path = request.Path.TrimEnd('/');
        if (path.Length == 0)
            path = "/";

        if (method == "GET" && path == "/api/auth/status")
            return Json(_state.Authentication);
        if (method == "POST" && path == "/api/auth/login")
            return Json(new JsonObject { ["authenticationRequired"] = false, ["accessToken"] = "fake-token" });
        if (method == "GET" && path == "/api/connection")
            return Json(_state.Connection);
        if (method == "GET" && path == "/api/entitlements")
            return Json(_state.Entitlements);
        if (method == "GET" && path == "/api/workspaces")
            return ListWorkspaces();
        if (method == "GET" && path == "/api/workspaces/events")
            return new FakeBackendResponseDto(200, "text/event-stream", WorkspaceSnapshotSse(), KeepOpen: true);
        if (method == "POST" && path == "/api/workspaces/tutorial/cleanup")
            return new FakeBackendResponseDto(204, "application/json");
        if (method == "POST" && path == "/api/source-clones")
            return CloneWorkspace(request.Body);
        if (method == "POST" && path.StartsWith("/api/source-clones/", StringComparison.Ordinal)
            && path.EndsWith("/refresh", StringComparison.Ordinal))
            return RefreshClone(path, request.Body);
        if (method == "POST" && path == "/api/apps/tickets")
            return IssueTicket(request.Body);
        if (method == "POST" && path == "/api/audit/record")
            return new FakeBackendResponseDto(204, "application/json");
        if (method == "GET" && path == "/api/autonomy")
            return AutonomyStatus();
        if (method == "PUT" && path == "/api/autonomy")
            return SetAutonomy(request.Body);
        if (method == "GET" && path == "/api/capabilities")
            return Json(Capabilities());
        if (method == "POST" && path == "/api/capabilities/enable")
            return EnableCapability(request.Body);
        if (method == "POST" && path.StartsWith("/api/capabilities/disable/", StringComparison.Ordinal))
            return DisableCapability(Uri.UnescapeDataString(path["/api/capabilities/disable/".Length..]));
        if (method == "PUT" && path.StartsWith("/api/capabilities/", StringComparison.Ordinal)
            && path.EndsWith("/settings", StringComparison.Ordinal))
            return UpdateCapabilitySettings(
                Uri.UnescapeDataString(path["/api/capabilities/".Length..^"/settings".Length]),
                request.Body);
        if (method == "GET" && path == "/api/tasks")
            return Json(TaskQueue());
        if (method == "POST" && path == "/api/tasks")
            return EnqueueTask(request.Body);
        if (path.StartsWith("/api/tasks/", StringComparison.Ordinal))
            return TaskMutation(method, path["/api/tasks/".Length..], request.Body);
        if (path.StartsWith("/api/task-source", StringComparison.Ordinal))
            return TaskSourceRoute(method, path["/api/task-source".Length..], request.Body, request.Query);
        if (path.StartsWith("/api/training", StringComparison.Ordinal))
            return TrainingRoute(method, path["/api/training".Length..], request);
        if (method == "GET" && path.StartsWith("/apps/", StringComparison.Ordinal))
            return AppPage(path);

        if (TryWorkspacePath(path, out var workspaceId, out var rest))
            return HandleWorkspace(method, workspaceId, rest, request);

        return NotFound();
    }

    public IReadOnlyList<FakeServerEvent> AgentEventsAfter(string workspaceId, long after)
    {
        lock (_gate)
        {
            if (!_agentEvents.TryGetValue(workspaceId, out var events))
                return [];
            return events.Where(item => item.Sequence > after).Select(CloneEvent).ToArray();
        }
    }

    public IDisposable SubscribeAgent(string workspaceId, Action<FakeServerEvent> listener)
    {
        lock (_gate)
        {
            if (!_agentListeners.TryGetValue(workspaceId, out var listeners))
            {
                listeners = [];
                _agentListeners[workspaceId] = listeners;
            }

            listeners.Add(listener);
        }

        return new FakeServerSubscription(() => RemoveAgentListener(workspaceId, listener));
    }

    public IDisposable SubscribeWorkspaces(Action<string> listener)
    {
        lock (_gate)
            _workspaceListeners.Add(listener);
        return new FakeServerSubscription(() => RemoveWorkspaceListener(listener));
    }

    private void RemoveAgentListener(string workspaceId, Action<FakeServerEvent> listener)
    {
        lock (_gate)
        {
            if (_agentListeners.TryGetValue(workspaceId, out var listeners))
                listeners.Remove(listener);
        }
    }

    private void RemoveWorkspaceListener(Action<string> listener)
    {
        lock (_gate)
            _workspaceListeners.Remove(listener);
    }

    public string WorkspaceSnapshotSse()
    {
        lock (_gate)
            return string.Concat(_state.Workspaces.Select(WorkspaceEventFrame));
    }

    private FakeBackendResponseDto HandleWorkspace(string method, string workspaceId, string rest, FakeBackendRequestDto request)
    {
        if (method == "GET" && rest.Length == 0)
            return WorkspaceJson(workspaceId);
        if (method == "DELETE" && rest.Length == 0)
            return DeleteWorkspace(workspaceId);
        if (method == "POST" && rest == "start")
            return StartWorkspace(workspaceId);
        if (method == "POST" && rest == "stop")
            return StopWorkspace(workspaceId);
        if (method == "GET" && rest == "overview")
            return Overview(workspaceId);
        if (method == "GET" && rest == "review-snapshot")
            return ReviewSnapshot(workspaceId);
        if (method == "GET" && rest == "git/changes")
            return GitNode(workspaceId, "changes");
        if (method == "GET" && rest == "git/head")
            return GitHead(workspaceId);
        if (method == "GET" && rest == "git/log")
            return GitNode(workspaceId, "log");
        if (method == "GET" && rest == "commit-queue")
            return GitNode(workspaceId, "queue");
        if (method == "GET" && rest == "forge")
            return Json(Forge(workspaceId));
        if (method == "GET" && rest == "forge/issues")
            return Json(OpenIssues(workspaceId));
        if (method == "GET" && rest == "files/directory")
            return FilesDirectory(workspaceId, QueryValue(request.Query, "path"));
        if (method == "GET" && rest == "files/file")
            return FilesFile(workspaceId, QueryValue(request.Query, "path"));
        if (method == "PUT" && rest == "files/file")
            return FilesWrite(workspaceId, request.Body);
        if (method == "GET" && rest.StartsWith("git/file", StringComparison.Ordinal))
            return GitDiff(workspaceId, request.Query);
        if (method == "POST" && rest.StartsWith("git/", StringComparison.Ordinal))
            return GitMutation(workspaceId, rest["git/".Length..], request.Body);
        if (method == "GET" && rest == "agent/loop")
            return AgentLoop(workspaceId);
        if (method == "GET" && rest == "agent/member")
            return MemberKind(workspaceId);
        if (method == "PUT" && rest == "agent/member")
            return SetMemberKind(workspaceId, request.Body);
        if (method == "GET" && rest == "agent/autonomy")
            return Json(AutonomyDto(workspace: true));
        if (method == "PUT" && rest == "agent/autonomy")
            return SetLoopActivation(workspaceId, request.Body);
        if (method == "GET" && rest == "agent")
            return AgentSession(workspaceId);
        if (method == "POST" && rest == "agent")
            return ScheduleAgent(workspaceId, request.Body);
        if (method == "PUT" && rest == "agent/binding")
            return BindAgent(workspaceId, request.Body);
        if (method == "GET" && rest == "agent/policy")
            return PermissionPolicy(workspaceId);
        if (method == "PUT" && rest == "agent/policy")
            return SetPermissionPolicy(workspaceId, request.Body);
        if (method is "PUT" && rest is "agent/host-connection" or "agent/role" or "agent/queue-order")
            return new FakeBackendResponseDto(204, "application/json");
        if (method == "POST" && rest == "agent/messages")
            return SendAgentMessage(workspaceId, request.Body);
        if (method == "GET" && rest == "agent/events")
            return AgentEventStream(workspaceId, request.Query);
        if (method == "POST" && rest.StartsWith("agent/sessions/", StringComparison.Ordinal) && rest.EndsWith("/resume", StringComparison.Ordinal))
            return ResumeAgent(workspaceId, rest);
        if (method is "POST" or "DELETE" && rest.StartsWith("agent/", StringComparison.Ordinal))
            return new FakeBackendResponseDto(204, "application/json");
        if (method == "DELETE" && rest == "agent")
            return new FakeBackendResponseDto(204, "application/json");
        if (method == "GET" && rest.EndsWith("/output", StringComparison.Ordinal))
            return ConsoleOutput(workspaceId, rest);
        if (method == "GET" && rest.EndsWith("/metrics", StringComparison.Ordinal))
            return Json(new JsonArray());
        if (method == "GET" && rest.StartsWith("validation-flows/", StringComparison.Ordinal))
            return ValidationFlow(workspaceId, Uri.UnescapeDataString(rest["validation-flows/".Length..]));
        if (method == "GET" && (rest == "validation-flows" || rest.EndsWith("/validation-flows", StringComparison.Ordinal)))
            return ValidationFlows(workspaceId, rest, request.Query);
        if (method == "POST" && rest.Contains("/viewer-ticket", StringComparison.Ordinal))
            return ViewerTicket(workspaceId, rest);
        if (TryParseDatabasePath(rest, out var application, out var action))
            return DatabaseRoute(workspaceId, application, action, method, request);

        return NotFound();
    }

    private FakeBackendResponseDto ListWorkspaces()
    {
        lock (_gate)
            return Json(new JsonArray([.. _state.Workspaces.OfType<JsonObject>().Select(PublicWorkspace)]));
    }

    private FakeBackendResponseDto WorkspaceJson(string workspaceId)
    {
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            return workspace is null ? NotFound() : Json(PublicWorkspace(workspace));
        }
    }

    private FakeBackendResponseDto DeleteWorkspace(string workspaceId)
    {
        lock (_gate)
        {
            for (var index = _state.Workspaces.Count - 1; index >= 0; index--)
            {
                if (string.Equals(_state.Workspaces[index]?["id"]?.GetValue<string>(), workspaceId, StringComparison.Ordinal))
                    _state.Workspaces.RemoveAt(index);
            }

            _appTemplates.Remove(workspaceId);
        }

        PublishWorkspaces();
        return new FakeBackendResponseDto(204, "application/json");
    }

    private FakeBackendResponseDto StartWorkspace(string workspaceId)
    {
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            if (workspace is null)
                return NotFound();
            var generation = CancelLifecycle();
            ApplyWorkspacePhase(workspace, "Starting", null, "Starting");
            _schedule(StartPhaseMilliseconds, () => ContinueStart(workspaceId, generation, checking: true));
        }

        PublishWorkspaces();
        return new FakeBackendResponseDto(204, "application/json");
    }

    private void ContinueStart(string workspaceId, int generation, bool checking)
    {
        lock (_gate)
        {
            if (generation != _lifecycleGeneration)
                return;
            var workspace = FindWorkspace(workspaceId);
            if (workspace is null)
                return;
            if (checking)
            {
                if (!string.Equals(workspace["state"]?.GetValue<string>(), "Starting", StringComparison.Ordinal))
                    return;
                ApplyWorkspacePhase(workspace, "Running", "Checking", "Checking");
                _schedule(StartPhaseMilliseconds, () => ContinueStart(workspaceId, generation, checking: false));
            }
            else
            {
                if (!string.Equals(workspace["state"]?.GetValue<string>(), "Running", StringComparison.Ordinal))
                    return;
                ApplyWorkspacePhase(workspace, "Running", "Healthy", "Running");
            }
        }

        PublishWorkspaces();
    }

    private FakeBackendResponseDto StopWorkspace(string workspaceId)
    {
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            if (workspace is null)
                return NotFound();
            CancelLifecycle();
            ApplyWorkspacePhase(workspace, "Stopped", null, "Stopped");
        }

        PublishWorkspaces();
        return new FakeBackendResponseDto(204, "application/json");
    }

    private FakeBackendResponseDto ReviewSnapshot(string workspaceId)
    {
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            return workspace is null
                ? NotFound()
                : new FakeBackendResponseDto(200, "text/html; charset=utf-8", FakeReviewReportHtml.Render(workspaceId, workspace));
        }
    }

    private FakeBackendResponseDto Overview(string workspaceId)
    {
        var workspace = FindWorkspace(workspaceId);
        if (workspace is null)
            return NotFound();

        var overview = _state.Overview?[workspaceId] as JsonObject ?? new JsonObject();
        var applications = workspace["applications"] as JsonArray;
        var payload = new JsonObject
        {
            ["id"] = workspace["id"]?.DeepClone(),
            ["displayName"] = workspace["displayName"]?.DeepClone(),
            ["repositoryPath"] = workspace["repositoryPath"]?.DeepClone(),
            ["worktreePath"] = workspace["worktreePath"]?.DeepClone(),
            ["branch"] = workspace["branch"]?.DeepClone(),
            ["commit"] = workspace["commit"]?.DeepClone(),
            ["state"] = workspace["state"]?.DeepClone(),
            ["cpuPercent"] = overview["cpuPercent"]?.DeepClone() ?? 0,
            ["memoryBytes"] = overview["memoryBytes"]?.DeepClone() ?? 0,
            ["storageBytes"] = overview["storageBytes"]?.DeepClone() ?? 0,
            ["processCount"] = overview["processCount"]?.DeepClone() ?? 0,
            ["applicationCount"] = applications?.Count ?? 0
        };
        return Json(payload);
    }

    private FakeBackendResponseDto GitNode(string workspaceId, string name)
    {
        lock (_gate)
        {
            var node = GitState(workspaceId)?[name];
            return node is null ? NotFound() : Json(node);
        }
    }

    private FakeBackendResponseDto GitHead(string workspaceId)
    {
        lock (_gate)
        {
            var git = GitState(workspaceId);
            return git is null ? NotFound() : Json(FakeGitProvider.Head(git));
        }
    }

    private FakeBackendResponseDto FilesDirectory(string workspaceId, string? path)
    {
        lock (_gate)
        {
            if (FindWorkspace(workspaceId) is null)
                return NotFound();
            return Answer(FakeFilesProvider.Directory(workspaceId, _state.Files, FileEdits(workspaceId), FileChanges(workspaceId), path));
        }
    }

    private FakeBackendResponseDto FilesFile(string workspaceId, string? path)
    {
        lock (_gate)
        {
            if (FindWorkspace(workspaceId) is null)
                return NotFound();
            return Answer(FakeFilesProvider.File(_state.Files, FileEdits(workspaceId), FileChanges(workspaceId), path));
        }
    }

    private FakeBackendResponseDto FilesWrite(string workspaceId, string? body)
    {
        lock (_gate)
        {
            if (FindWorkspace(workspaceId) is null)
                return NotFound();
            var result = FakeFilesProvider.Write(
                _state.Files,
                FileEdits(workspaceId),
                FileChanges(workspaceId),
                ReadJsonString(body, "path"),
                ReadJsonString(body, "content"),
                ReadJsonString(body, "version"));
            if (result.Change is not null && GitState(workspaceId) is { } git)
                FakeGitProvider.RecordEdit(git, result.Change);
            return Answer(result);
        }
    }

    private Dictionary<string, string> FileEdits(string workspaceId)
    {
        if (!_fileEdits.TryGetValue(workspaceId, out var edits))
        {
            edits = new Dictionary<string, string>(StringComparer.Ordinal);
            _fileEdits[workspaceId] = edits;
        }
        return edits;
    }

    private IReadOnlyList<FakeGitFile> FileChanges(string workspaceId)
        => GitState(workspaceId) is { } git ? FakeGitProvider.Changes(git) : [];

    private static FakeBackendResponseDto Answer(FakeFilesResult result)
        => new(result.Status, result.Status == 200 ? "application/json" : "application/problem+json", result.Body.ToJsonString(WebOptions()));

    private FakeBackendResponseDto GitDiff(string workspaceId, string query)
    {
        var path = QueryValue(query, "path");
        if (string.IsNullOrWhiteSpace(path))
            return NotFound();
        lock (_gate)
        {
            var git = GitState(workspaceId);
            var diff = git is null ? null : FakeGitProvider.Diff(git, path);
            return diff is null ? NotFound() : Json(diff);
        }
    }

    private FakeBackendResponseDto GitMutation(string workspaceId, string action, string? body)
    {
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            var git = GitState(workspaceId);
            if (workspace is null || git is null)
                return NotFound();

            var result = action switch
            {
                "commit" => FakeGitProvider.Commit(git, ReadJsonStringArray(body, "files"), ReadJsonString(body, "message") ?? ""),
                "discard" => FakeGitProvider.Discard(git, ReadJsonStringArray(body, "files")),
                "fetch" => FakeGitProvider.Fetch(git),
                "pull" => FakeGitProvider.Pull(git),
                "push" => FakeGitProvider.Push(git),
                "branch" => FakeGitProvider.SwitchBranch(git, ReadJsonString(body, "name") ?? "", ReadJsonBoolean(body, "create")),
                "checkout" => FakeGitProvider.CheckoutRemote(git, ReadJsonString(body, "name") ?? ""),
                _ => new JsonObject { ["found"] = true, ["succeeded"] = true, ["error"] = null }
            };
            if (result["succeeded"]?.GetValue<bool>() == true)
            {
                workspace["commit"] = git["changes"]?["commit"]?.DeepClone();
                workspace["branch"] = git["changes"]?["branch"]?.DeepClone();
            }

            return Json(result);
        }
    }

    private FakeBackendResponseDto AutonomyStatus()
    {
        lock (_gate)
            return Json(AutonomyDto());
    }

    private FakeBackendResponseDto SetAutonomy(string? body)
    {
        lock (_gate)
        {
            _autonomyEnabled = ReadJsonBoolean(body, "enabled");
            return new FakeBackendResponseDto(204, "application/json");
        }
    }

    private FakeBackendResponseDto AgentLoop(string workspaceId)
    {
        lock (_gate)
        {
            var loop = _state.Agents?[workspaceId]?["session"]?["loop"];
            return loop is null ? NotFound() : Json(loop.DeepClone());
        }
    }

    private FakeBackendResponseDto PermissionPolicy(string workspaceId)
    {
        lock (_gate)
        {
            var rules = _permissionPolicies.TryGetValue(workspaceId, out var saved) ? saved.DeepClone() : new JsonArray();
            return Json(new JsonObject { ["rules"] = rules });
        }
    }

    /// <summary>Keeps the rules a client saves, so reading the policy back shows them, as on a Server.</summary>
    private FakeBackendResponseDto SetPermissionPolicy(string workspaceId, string? body)
    {
        JsonArray rules;
        try
        {
            rules = (string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body)?["rules"] as JsonArray)?.DeepClone().AsArray() ?? [];
        }
        catch (JsonException)
        {
            rules = [];
        }

        lock (_gate)
            _permissionPolicies[workspaceId] = rules;
        return new FakeBackendResponseDto(204, "application/json");
    }

    private FakeBackendResponseDto SetLoopActivation(string workspaceId, string? body)
    {
        JsonObject snapshot;
        lock (_gate)
        {
            var stored = _state.Agents?[workspaceId] as JsonObject;
            var session = stored?["session"] as JsonObject;
            if (session is null)
                return NotFound();
            var generation = ++_loopGeneration;
            if (ReadJsonBoolean(body, "active"))
            {
                session["loop"] = LoopSnapshot(true, "running", null, null);
                _schedule(StartPhaseMilliseconds, () => CompleteLoop(workspaceId, generation));
            }
            else
                session["loop"] = LoopSnapshot(false, "stopped", "Cancelled", "cancelled");
            snapshot = LiveAgentSession(session);
        }

        PublishAgent(workspaceId, "state", snapshot);
        return new FakeBackendResponseDto(204, "application/json");
    }

    private void CompleteLoop(string workspaceId, int generation)
    {
        JsonObject snapshot;
        lock (_gate)
        {
            if (generation != _loopGeneration)
                return;
            var session = _state.Agents?[workspaceId]?["session"] as JsonObject;
            if (session is null || session["loop"]?["active"]?.GetValue<bool>() != true)
                return;
            session["loop"] = LoopSnapshot(false, "idle", "Completed", "queue_empty");
            snapshot = LiveAgentSession(session);
        }

        PublishAgent(workspaceId, "state", snapshot);
    }

    private JsonObject AutonomyDto(bool workspace = false)
    {
        var agentAvailable = AgentCatalogDescriptors()
            .OfType<JsonObject>()
            .Any(item => item["available"]?.GetValue<bool>() == true);
        var preconditions = new JsonArray(
            Precondition("forgeCapabilityEnabled", true, "Run: agent-up capabilities bootstrap"),
            Precondition("hostConnectionAuthorized", true, "Sign in to your repository host."),
            Precondition("agentAvailable", agentAvailable, "Enable an agent capability"),
            Precondition("autonomyEnabled", _autonomyEnabled, "Enable autonomy for this Server"));
        if (workspace)
        {
            preconditions.Add(Precondition("workspaceRegistered", true, "Register the workspace before activating the loop."));
            preconditions.Add(Precondition("boundAgent", true, "Bind an agent to the workspace."));
            preconditions.Add(Precondition("permissionRequests", true, "Bind an agent that supports permission requests."));
            preconditions.Add(Precondition("permissionPolicy", true, "Add a permission policy before activating the loop."));
            preconditions.Add(Precondition("gitBranch", true, "Check out a git branch before activating the loop."));
            preconditions.Add(Precondition("unpushedCommits", true, "Push or remove unpushed commits before activating the loop."));
            preconditions.Add(Precondition("commitQueueEdit", true, "Finish or abort the commit queue edit session."));
            preconditions.Add(Precondition("unassignedChanges", true, "Assign working-tree changes to a queued proposal."));
        }
        return new JsonObject
        {
            ["enabled"] = _autonomyEnabled,
            ["preconditions"] = preconditions
        };
    }

    /// <summary>Until a kind is chosen, a Demo member is the kind its role's review says it supplies.</summary>
    private string DefinedMemberKind(string workspaceId)
    {
        var review = _state.Agents?[workspaceId]?["session"]?["role"]?["review"]?.GetValue<string>() ?? "";
        return review.ToLowerInvariant() switch
        {
            "dev" => "DevReviewer",
            "pm" => "PmReviewer",
            "epic" => "EpicManager",
            _ => "Author"
        };
    }

    private FakeBackendResponseDto MemberKind(string workspaceId)
    {
        lock (_gate)
        {
            if (FindWorkspace(workspaceId) is null)
                return NotFound();
            return Json(MemberDocument(workspaceId, _memberKinds.GetValueOrDefault(workspaceId) ?? DefinedMemberKind(workspaceId)));
        }
    }

    private FakeBackendResponseDto SetMemberKind(string workspaceId, string? body)
    {
        lock (_gate)
        {
            if (FindWorkspace(workspaceId) is null)
                return NotFound();
            var kind = ReadJsonString(body, "kind")?.Trim();
            if (kind is not ("Author" or "DevReviewer" or "PmReviewer" or "EpicManager"))
                return new FakeBackendResponseDto(409, "application/json", """{"detail":"Choose Author, Dev reviewer, PM reviewer, or Epic manager."}""");
            var previous = _memberKinds.GetValueOrDefault(workspaceId) ?? DefinedMemberKind(workspaceId);
            _memberKinds[workspaceId] = kind;
            if (previous != kind)
                _memberSystemPrompts.Remove(workspaceId);
            else
            {
                var prompt = ReadJsonString(body, "systemPrompt");
                if (prompt is not null)
                {
                    if (prompt == DefaultSystemPrompt(kind))
                        _memberSystemPrompts.Remove(workspaceId);
                    else
                        _memberSystemPrompts[workspaceId] = prompt;
                }
            }
            var customization = ReadJsonString(body, "customizationPrompt");
            if (customization is not null)
            {
                if (customization.Length == 0)
                    _memberCustomizations.Remove(workspaceId);
                else
                    _memberCustomizations[workspaceId] = customization;
            }
            return Json(MemberDocument(workspaceId, kind));
        }
    }

    private JsonObject MemberDocument(string workspaceId, string kind)
    {
        var defaults = DefaultSystemPrompt(kind);
        return new JsonObject
        {
            ["kind"] = kind,
            ["systemPrompt"] = _memberSystemPrompts.GetValueOrDefault(workspaceId, defaults),
            ["customizationPrompt"] = _memberCustomizations.GetValueOrDefault(workspaceId, ""),
            ["defaultSystemPrompt"] = defaults,
        };
    }

    private static string DefaultSystemPrompt(string kind) => kind switch
    {
        "DevReviewer" =>
            "Check that the change does what the issue asks and nothing else, and look for bugs. The diff above is the whole change, so you can review it directly; you cannot change files. " +
            "You may start the workspace with start_workspace to check that it runs. " +
            "Submit your review with submit_review: verdict approve or request_changes, a summary, and a finding at the file and line of each problem. " +
            "Without that tool, reply with your review and a last line that is exactly VERDICT: APPROVE or VERDICT: REQUEST_CHANGES.",
        "PmReviewer" =>
            "You are the product reviewer on this team. You review what a user would see, not the code. " +
            "The revision under review is already running: open it in the browser, try what the issue asks for, and judge whether it does it. " +
            "Take a browser_screenshot of anything wrong. If you cannot do what the issue asks through the interface, request changes. " +
            "Submit your review with submit_review: verdict approve or request_changes, what you tried and saw, and the screenshot artifact ids. " +
            "Without that tool, finish with your review and a last line that is exactly VERDICT: APPROVE or VERDICT: REQUEST_CHANGES.",
        "EpicManager" =>
            "You are the epic manager on this team. You do not read or change source code. " +
            "A ticket in your epic just landed on the default branch. Open the running product in the browser, " +
            "compare what a user can do now against the epic, and decide whether more tickets are needed. " +
            "Call get_epic first. Open follow-up tickets with create_ticket. When the epic is fully covered, " +
            "or when you have opened the next tickets, call submit_epic_assessment. " +
            "Without that tool, finish with ASSESSMENT: COMPLETE or ASSESSMENT: MORE_TICKETS.",
        _ =>
            "Edit the files in this repository to make this change, and update the tests to match. " +
            "Agent-Up commits, pushes and proposes your change for review, so never commit or push yourself. " +
            "When you are done, call submit_work with a short summary of what you changed, or reply with that summary.",
    };

    private static JsonObject Precondition(string id, bool satisfied, string remedy) => new()
    {
        ["id"] = id,
        ["satisfied"] = satisfied,
        ["remedy"] = satisfied ? null : remedy
    };

    private static JsonObject LoopSnapshot(bool active, string phase, string? terminal, string? stopReason) => new()
    {
        ["active"] = active,
        ["phase"] = phase,
        ["taskId"] = "12",
        ["taskNumber"] = 12,
        ["taskTitle"] = "Restock featured products",
        ["terminal"] = terminal,
        ["stopReason"] = stopReason,
        ["blockReason"] = null,
        ["permissionRuleIds"] = new JsonArray()
    };

    private FakeBackendResponseDto AgentSession(string workspaceId)
    {
        lock (_gate)
        {
            var session = _state.Agents?[workspaceId]?["session"];
            return session is null ? NotFound() : Json(LiveAgentSession(session));
        }
    }

    private FakeBackendResponseDto ScheduleAgent(string workspaceId, string? body)
    {
        lock (_gate)
        {
            var stored = _state.Agents?[workspaceId] as JsonObject;
            if (stored is null)
                return NotFound();
            var requested = ReadJsonString(body, "agent");
            if (string.IsNullOrWhiteSpace(requested))
                return Json(LiveAgentSession(stored["session"]));

            var match = AgentCatalogDescriptors()
                .OfType<JsonObject>()
                .FirstOrDefault(item =>
                    string.Equals(item["agent"]?.GetValue<string>(), requested, StringComparison.OrdinalIgnoreCase)
                    && item["available"]?.GetValue<bool>() == true);
            if (match is null)
            {
                var problem = new JsonObject
                {
                    ["title"] = "Agent could not be scheduled",
                    ["detail"] = $"{requested} is not enabled."
                };
                return new FakeBackendResponseDto(409, "application/json", problem.ToJsonString(WebOptions()));
            }

            var next = stored["session"] is JsonObject existing
                ? existing.DeepClone().AsObject()
                : new JsonObject();
            next["agent"] = match["agent"]?.DeepClone();
            next["boundAgent"] = match["agent"]?.DeepClone();
            next["state"] = "ready";
            next["sessionId"] = "demo-agent";
            next["error"] = null;
            stored["session"] = next;
            return Json(LiveAgentSession(next));
        }
    }

    private FakeBackendResponseDto ResumeAgent(string workspaceId, string rest)
    {
        lock (_gate)
        {
            var stored = _state.Agents?[workspaceId] as JsonObject;
            if (stored is null)
                return NotFound();
            const string prefix = "agent/sessions/";
            const string suffix = "/resume";
            if (rest.Length <= prefix.Length + suffix.Length)
                return NotFound();
            var sessionId = Uri.UnescapeDataString(rest[prefix.Length..^suffix.Length]);
            var saved = (stored["session"]?["sessions"] as JsonArray)?
                .OfType<JsonObject>()
                .FirstOrDefault(item =>
                    string.Equals(item["sessionId"]?.GetValue<string>(), sessionId, StringComparison.Ordinal));
            if (saved is null)
                return NotFound();

            var next = stored["session"] is JsonObject existing
                ? existing.DeepClone().AsObject()
                : new JsonObject();
            next["agent"] = saved["agent"]?.DeepClone();
            next["sessionId"] = saved["sessionId"]?.DeepClone();
            next["state"] = "ready";
            next["error"] = null;
            stored["session"] = next;
            return Json(LiveAgentSession(next));
        }
    }

    private FakeBackendResponseDto BindAgent(string workspaceId, string? body)
    {
        lock (_gate)
        {
            var stored = _state.Agents?[workspaceId] as JsonObject;
            if (stored is null)
                return NotFound();
            var requested = ReadJsonString(body, "agent");
            if (string.IsNullOrWhiteSpace(requested))
                return Json(LiveAgentSession(stored["session"]));
            var next = stored["session"] is JsonObject existing
                ? existing.DeepClone().AsObject()
                : new JsonObject();
            next["boundAgent"] = requested;
            stored["session"] = next;
            return Json(LiveAgentSession(next));
        }
    }

    private FakeBackendResponseDto SendAgentMessage(string workspaceId, string? body)
    {
        string? path;
        bool reviewing;
        JsonObject snapshot;
        lock (_gate)
        {
            var session = _state.Agents?[workspaceId] as JsonObject;
            var git = GitState(workspaceId);
            if (session is null)
                return NotFound();
            // A reviewer has the author's branch checked out to read it. Writing a file into it
            // would put their name on work that is not theirs, so only a role that opens its own
            // proposal touches the tree.
            path = git is null || ReviewsOthersWork(session["session"]) ? null : FakeGitProvider.AddAgentFile(git);
            reviewing = ReviewsOthersWork(session["session"]);
            snapshot = LiveAgentSession(session["session"]);
        }

        var message = ReadJsonString(body, "message") ?? "";
        if (Steer(workspaceId, message))
            return new FakeBackendResponseDto(204, "application/json");
        var running = snapshot.DeepClone().AsObject();
        running["state"] = "running";
        PublishAgent(workspaceId, "user_message", new JsonObject { ["text"] = message });
        PublishAgent(workspaceId, "state", running);
        var run = reviewing ? null : _state.AgentRun;
        if (run is { Count: > 0 })
        {
            RecordAgentState(workspaceId, "running");
            lock (_gate)
                _steering[workspaceId] = [];
            PlayAgentRun(workspaceId, run, snapshot);
            return new FakeBackendResponseDto(204, "application/json");
        }

        var text = path is not null
            ? $"I added `{path}` so the storefront can show the weekly harbor special. It is uncommitted in the working tree."
            : reviewing
                ? "I have read the branch for this proposal and left my notes on the thread. The review is submitted."
                : "Harbor is running locally.";
        PublishAgent(workspaceId, "session_update", new JsonObject
        {
            ["sessionUpdate"] = "agent_message_chunk",
            ["content"] = new JsonObject { ["type"] = "text", ["text"] = text }
        });
        var ready = snapshot.DeepClone().AsObject();
        ready["state"] = "ready";
        PublishAgent(workspaceId, "state", ready);
        return new FakeBackendResponseDto(204, "application/json");
    }

    /// <summary>
    /// Plays the definition's agent turn at its own pace, then ends the turn the way a Server does:
    /// a prompt result and the session back to ready.
    /// </summary>
    private void PlayAgentRun(string workspaceId, JsonArray run, JsonObject snapshot)
    {
        var at = 0;
        foreach (var step in run.OfType<JsonObject>())
        {
            at += step["delayMs"]?.GetValue<int>() ?? 0;
            var type = step["type"]?.GetValue<string>() ?? "session_update";
            var payload = step["payload"]?.DeepClone() ?? new JsonObject();
            _schedule(at, () => PublishAgent(workspaceId, type, payload));
        }

        _schedule(at + 300, () =>
        {
            RecordAgentState(workspaceId, "ready");
            foreach (var note in EndSteering(workspaceId))
                PublishAgent(workspaceId, "session_update", new JsonObject
                {
                    ["sessionUpdate"] = "agent_message_chunk",
                    ["content"] = new JsonObject { ["type"] = "text", ["text"] = $"Noted for the next pass: {note}" }
                });
            PublishAgent(workspaceId, "prompt_result", new JsonObject { ["stopReason"] = "end_turn" });
            var ready = snapshot.DeepClone().AsObject();
            ready["state"] = "ready";
            PublishAgent(workspaceId, "state", ready);
        });
    }

    /// <summary>
    /// A message sent while the run plays is steering, as on a real Server: it is recorded now and
    /// answered when the turn ends, never started as a second turn over the first.
    /// </summary>
    private bool Steer(string workspaceId, string message)
    {
        lock (_gate)
        {
            if (!_steering.TryGetValue(workspaceId, out var notes))
                return false;
            notes.Add(message);
        }
        PublishAgent(workspaceId, "user_message", new JsonObject { ["text"] = message });
        return true;
    }

    private List<string> EndSteering(string workspaceId)
    {
        lock (_gate)
        {
            var notes = _steering.GetValueOrDefault(workspaceId) ?? [];
            _steering.Remove(workspaceId);
            return notes;
        }
    }

    /// <summary>The session a client reads while the run plays, so one that reconnects mid-turn sees it running.</summary>
    private void RecordAgentState(string workspaceId, string state)
    {
        lock (_gate)
        {
            if ((_state.Agents?[workspaceId] as JsonObject)?["session"] is JsonObject session)
                session["state"] = state;
        }
    }

    /// <summary>
    /// Whether this workspace's agent reviews somebody else's work. The role's trigger and
    /// termination say so: a proposal awaiting review in, a review out.
    /// </summary>
    private static bool ReviewsOthersWork(JsonNode? session)
    {
        var role = session?["role"];
        return string.Equals(role?["trigger"]?.GetValue<string>(), "ProposalAwaitingReview", StringComparison.OrdinalIgnoreCase)
               && string.Equals(role?["termination"]?.GetValue<string>(), "ReviewSubmitted", StringComparison.OrdinalIgnoreCase);
    }

    private FakeBackendResponseDto AgentEventStream(string workspaceId, string query)
    {
        var after = 0L;
        _ = long.TryParse(QueryValue(query, "after"), out after);
        var frames = string.Concat(AgentEventsAfter(workspaceId, after).Select(item => item.ToSseFrame()));
        return new FakeBackendResponseDto(200, "text/event-stream", frames, KeepOpen: true);
    }

    private FakeBackendResponseDto ConsoleOutput(string workspaceId, string rest)
    {
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return Json(new JsonArray());
        var key = $"{workspaceId}/{Uri.UnescapeDataString(parts[1])}";
        var lines = _state.Console?[key] as JsonArray ?? new JsonArray();
        return Json(lines);
    }

    private FakeBackendResponseDto CloneWorkspace(string? body)
    {
        var repository = ReadJsonString(body, "repository") ?? "https://git.example/demo.git";
        var derived = ReadJsonBoolean(body, "derived");
        var revision = ReadJsonString(body, "revision") ?? ReadJsonString(body, "branch") ?? "main";
        var name = repository.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "cloned";
        name = name.Replace(".git", "", StringComparison.OrdinalIgnoreCase);
        var workspace = new JsonObject
        {
            ["id"] = $"cloned-{Guid.NewGuid():N}"[..18],
            ["displayName"] = derived ? $"Review · {revision}" : name,
            ["repositoryPath"] = $"/demo/{name}",
            ["worktreePath"] = $"/demo/{name}",
            ["branch"] = revision,
            ["commit"] = "cloned01",
            ["state"] = "Stopped",
            ["derived"] = derived,
            ["sourceRepository"] = derived ? repository : null,
            ["sourceRevision"] = derived ? revision : null,
            ["applications"] = new JsonArray()
        };
        lock (_gate)
        {
            _state.Workspaces.Add(workspace);
            _appTemplates[workspace["id"]!.GetValue<string>()] = new JsonArray();
        }
        PublishWorkspaces();
        return new FakeBackendResponseDto(201, "application/json", workspace.ToJsonString(WebOptions()));
    }

    private FakeBackendResponseDto RefreshClone(string path, string? body)
    {
        var workspaceId = path["/api/source-clones/".Length..];
        if (workspaceId.EndsWith("/refresh", StringComparison.Ordinal))
            workspaceId = workspaceId[..^"/refresh".Length];
        lock (_gate)
        {
            var workspace = FindWorkspace(workspaceId);
            if (workspace is null || workspace["derived"]?.GetValue<bool>() != true)
                return new FakeBackendResponseDto(400, "application/json", """{"detail":"Only derived review workspaces can be refreshed in place."}""");
            var revision = ReadJsonString(body, "revision");
            if (!string.IsNullOrWhiteSpace(revision))
            {
                workspace["sourceRevision"] = revision;
                workspace["branch"] = revision;
                workspace["displayName"] = $"Review · {revision}";
            }
            workspace["commit"] = "refreshed";
            PublishWorkspaces();
            return new FakeBackendResponseDto(200, "application/json", workspace.ToJsonString(WebOptions()));
        }
    }

    private FakeBackendResponseDto IssueTicket(string? body)
    {
        var workspaceId = ReadJsonString(body, "workspaceId");
        var port = ReadJsonInt(body, "allocatedPort");
        if (workspaceId is null || port is null)
            return NotFound();
        var page = FindPageName(port.Value);
        if (page is null)
            return NotFound();
        var payload = new JsonObject
        {
            ["ticket"] = "fake-ticket",
            ["bootstrapPath"] = $"/apps/{Uri.EscapeDataString(workspaceId)}/{page}",
            ["expiresAt"] = DateTimeOffset.UtcNow.AddMinutes(30).ToString("O")
        };
        return Json(payload);
    }

    private FakeBackendResponseDto AppPage(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var page = parts.Length >= 3 ? Uri.UnescapeDataString(parts[2]) : "";
        var html = ApplicationHtml(page);
        return html is null
            ? NotFound()
            : new FakeBackendResponseDto(200, "text/html; charset=utf-8", html);
    }

    private FakeBackendResponseDto ViewerTicket(string workspaceId, string rest)
    {
        var html = ApplicationHtml("storefront") ?? "<html><body>Demo</body></html>";
        _ = workspaceId;
        _ = rest;
        var payload = new JsonObject
        {
            ["viewerUrl"] = $"{FakeServerIdentity.Url}/apps/{Uri.EscapeDataString(workspaceId)}/storefront",
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(30)
        };
        return Json(payload);
    }

    private JsonObject? FindWorkspace(string workspaceId)
        => _state.Workspaces
            .OfType<JsonObject>()
            .FirstOrDefault(workspace =>
                string.Equals(workspace["id"]?.GetValue<string>(), workspaceId, StringComparison.Ordinal));

    private string? FindPageName(int allocatedPort)
        => _state.Workspaces
            .SelectMany(item => item?["applications"] as JsonArray ?? [])
            .Select(application => (
                Page: application?["page"]?.GetValue<string>(),
                Ports: application?["allocatedPorts"] as JsonArray))
            .Where(item => item.Ports is not null
                && item.Ports.Any(port => port?["allocatedPort"]?.GetValue<int>() == allocatedPort))
            .Select(item => item.Page)
            .FirstOrDefault();

    private void PublishAgent(string workspaceId, string type, JsonNode payload)
    {
        FakeServerEvent added;
        Action<FakeServerEvent>[] listeners;
        lock (_gate)
        {
            _agentSequence++;
            added = new FakeServerEvent(_agentSequence, type, payload, DateTimeOffset.UtcNow);
            if (!_agentEvents.TryGetValue(workspaceId, out var events))
            {
                events = [];
                _agentEvents[workspaceId] = events;
            }

            events.Add(added);
            listeners = _agentListeners.TryGetValue(workspaceId, out var current)
                ? [.. current]
                : [];
        }

        foreach (var listener in listeners)
            listener(CloneEvent(added));
    }

    private void PublishWorkspaces()
    {
        var snapshot = WorkspaceSnapshotSse();
        Action<string>[] listeners;
        lock (_gate)
            listeners = [.. _workspaceListeners];
        foreach (var listener in listeners)
            listener(snapshot);
    }

    private string WorkspaceEventFrame(JsonNode? workspace)
    {
        if (workspace is not JsonObject obj)
            return "";
        var applications = new JsonArray(
            [.. (obj["applications"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Select(app => new JsonObject
                {
                    ["name"] = app["name"]?.DeepClone(),
                    ["state"] = app["state"]?.DeepClone(),
                    ["portHealth"] = new JsonArray(
                        [.. (app["allocatedPorts"] as JsonArray ?? [])
                            .Where(port => port?["allocatedPort"] is not null)
                            .Select(port => new JsonObject
                            {
                                ["allocatedPort"] = port!["allocatedPort"]!.DeepClone(),
                                ["healthState"] = obj["healthState"]?.DeepClone() ?? app["state"]?.DeepClone()
                            })])
                })]);

        var payload = new JsonObject
        {
            ["workspaceId"] = obj["id"]?.DeepClone(),
            ["state"] = obj["state"]?.DeepClone(),
            ["healthState"] = obj["healthState"]?.DeepClone(),
            ["applications"] = applications
        };
        return $"data: {payload.ToJsonString(WebOptions())}\n\n";
    }

    private static FakeServerEvent CloneEvent(FakeServerEvent item)
        => item with { Payload = item.Payload.DeepClone() };

    private static bool TryWorkspacePath(string path, out string workspaceId, out string rest)
    {
        workspaceId = "";
        rest = "";
        const string prefix = "/api/workspaces/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var remaining = path[prefix.Length..];
        if (remaining.Length == 0 || remaining == "events" || remaining.StartsWith("tutorial/", StringComparison.Ordinal))
            return false;
        var slash = remaining.IndexOf('/');
        if (slash < 0)
        {
            workspaceId = Uri.UnescapeDataString(remaining);
            return true;
        }

        workspaceId = Uri.UnescapeDataString(remaining[..slash]);
        rest = remaining[(slash + 1)..];
        return workspaceId.Length > 0;
    }

    private static string? QueryValue(string query, string name)
    {
        var trimmed = query.StartsWith('?') ? query[1..] : query;
        return trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length > 0
                && string.Equals(Uri.UnescapeDataString(parts[0]), name, StringComparison.Ordinal))
            .Select(parts => parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : "")
            .FirstOrDefault();
    }

    private static string? ReadJsonString(string? body, string name)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            return JsonNode.Parse(body)?[name]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static int? ReadJsonInt(string? body, string name)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            return JsonNode.Parse(body)?[name]?.GetValue<int>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private FakeBackendResponseDto EnableCapability(string? body)
    {
        lock (_gate)
        {
            var module = FindCapability(ReadJsonString(body, "id"));
            if (module is null)
                return NotFound();
            if (module["available"]?.GetValue<bool>() == false)
                return new FakeBackendResponseDto(409, "application/json", """{"title":"Capability software not found","detail":"The software this capability runs was not found on the Server host."}""");
            SetCapability(module, enabled: true);
            return Json(module);
        }
    }

    private FakeBackendResponseDto DisableCapability(string id)
    {
        lock (_gate)
        {
            var module = FindCapability(id);
            if (module is null)
                return NotFound();
            SetCapability(module, enabled: false);
            return Json(module);
        }
    }


    /// <summary>
    /// The Demo's one repository. Every demo workspace is a worktree of it, which is why one queue
    /// serves them all.
    /// </summary>
    private const string DemoOwner = "example";
    private const string DemoRepository = "repository";

    /// <summary>
    /// The Demo's per-member forge connections. Bob starts with a GitHub token at github.com, so
    /// the Tasks page can list the example repository without asking for one. A token that cannot
    /// read pull requests is refused, as is a save without a host URL.
    /// </summary>
    private FakeBackendResponseDto TaskSourceRoute(string method, string rest, string? body, string query)
    {
        lock (_gate)
        {
            if (method == "GET" && rest is "" or "/")
                return Json(DescribeSource());

            if (method == "PUT")
            {
                var workspaceId = ReadJsonString(body, "workspaceId")?.Trim() ?? "";
                var module = ReadJsonString(body, "moduleId")?.Trim() ?? "";
                var token = ReadJsonString(body, "token")?.Trim() ?? "";
                var endpoint = ReadJsonString(body, "endpointUrl")?.Trim() ?? "";
                if (FindWorkspace(workspaceId) is null
                    || module is not ("github" or "forgejo")
                    || token.Length == 0
                    || token == "denied"
                    || !LooksLikeHostUrl(endpoint))
                {
                    return new FakeBackendResponseDto(
                        409,
                        "application/json",
                        """{"title":"Task source","detail":"The token needs access to repositories and pull requests."}""");
                }

                _tokens[workspaceId] = (module, endpoint, token);
                return Json(DescribeSource());
            }

            if (method == "DELETE" && rest is "" or "/")
            {
                _tokens.Clear();
                return Json(DescribeSource());
            }

            if (method == "DELETE" && rest.Length > 1)
            {
                _tokens.Remove(Uri.UnescapeDataString(rest[1..]));
                return Json(DescribeSource());
            }

            if (method == "GET" && rest.StartsWith("/repositories", StringComparison.Ordinal))
                return Json(Repositories());

            if (method == "GET" && rest.StartsWith("/issues", StringComparison.Ordinal))
            {
                var first = _state.Workspaces.OfType<JsonObject>().FirstOrDefault()?["id"]?.GetValue<string>();
                return Json(AnyForgeConnected && first is not null ? OpenIssues(first) : new JsonArray());
            }

            if (method == "GET" && rest.StartsWith("/comments", StringComparison.Ordinal))
                return Json(Comments(QueryValue(query, "moduleId"), QueryValue(query, "owner"), QueryValue(query, "repository"), QueryValue(query, "number")));

            if (method == "GET" && rest.StartsWith("/pulls", StringComparison.Ordinal))
                return Json(Pulls());

            if (method == "GET" && rest.StartsWith("/epics/", StringComparison.Ordinal) && rest.Contains("/tickets", StringComparison.Ordinal))
                return Json(EpicNumber(rest) == 1 && AnyForgeConnected ? DemoTickets() : new JsonArray());

            if (method == "GET" && rest.StartsWith("/epics", StringComparison.Ordinal))
                return Json(Epics());

            return NotFound();
        }
    }

    private JsonObject DescribeSource()
    {
        var identities = new JsonArray();
        foreach (var workspace in _state.Workspaces.OfType<JsonObject>())
        {
            var id = workspace["id"]?.GetValue<string>();
            var name = workspace["displayName"]?.GetValue<string>() ?? id ?? "";
            if (id is null)
                continue;
            var stored = _tokens.TryGetValue(id, out var credential);
            identities.Add(new JsonObject
            {
                ["workspaceId"] = id,
                ["displayName"] = name,
                ["initials"] = InitialsOf(name),
                ["moduleId"] = stored ? credential.Module : null,
                ["connected"] = stored,
                ["detail"] = stored
                    ? $"Reading repositories and pull requests from {(credential.Module == "forgejo" ? "Forgejo" : "GitHub")} at {credential.Endpoint}."
                    : $"Paste the host URL and a personal access token for {name}. It needs access to repositories and pull requests.",
                ["endpointUrl"] = stored ? credential.Endpoint : null,
            });
        }

        return new JsonObject { ["identities"] = identities };
    }

    private JsonArray Repositories()
    {
        var listed = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (workspaceId, credential) in _tokens)
        {
            var workspace = FindWorkspace(workspaceId);
            var name = workspace?["displayName"]?.GetValue<string>() ?? workspaceId;
            var key = $"{credential.Module}/{DemoOwner}/{DemoRepository}";
            if (!listed.TryGetValue(key, out var repo))
            {
                repo = DemoRepo(credential.Module);
                listed[key] = repo;
            }

            var members = repo["members"]!.AsArray();
            if (members.Any(member => member?["workspaceId"]?.GetValue<string>() == workspaceId))
                continue;
            members.Add(new JsonObject
            {
                ["workspaceId"] = workspaceId,
                ["displayName"] = name,
                ["initials"] = InitialsOf(name),
            });
        }

        return new JsonArray([.. listed.Values]);
    }

    private static JsonObject DemoRepo(string moduleId) => new()
    {
        ["moduleId"] = moduleId,
        ["owner"] = DemoOwner,
        ["name"] = DemoRepository,
        ["members"] = new JsonArray(),
    };

    private bool AnyForgeConnected => _tokens.Count > 0;

    private static string InitialsOf(string name)
    {
        var parts = name.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        // The first text element, not the first UTF-16 unit, so a name outside the BMP keeps its letter.
        static string First(string part) => System.Globalization.StringInfo.GetNextTextElement(part).ToUpperInvariant();
        return parts.Length switch
        {
            0 => "",
            1 => First(parts[0]),
            _ => First(parts[0]) + First(parts[1]),
        };
    }

    /// <summary>The conversation on one issue or pull request of the Demo repository.</summary>
    private JsonArray Comments(string? moduleId, string? owner, string? repository, string? number)
    {
        // A conversation is named by its repository and number; only the Demo repository has any.
        var ours = _tokens.Values.Any(credential => credential.Module == moduleId)
                   && owner == DemoOwner
                   && repository == DemoRepository;
        if (!ours || number is null || _state.IssueComments?[number] is not JsonArray thread)
            return [];
        return (JsonArray)thread.DeepClone();
    }

    private JsonArray Pulls()
    {
        if (!AnyForgeConnected)
            return [];
        return new JsonArray(new JsonObject
        {
            ["id"] = "42",
            ["number"] = 42,
            ["title"] = "Product cards cut off long names",
            ["url"] = "https://example.test/42",
            ["body"] = "Long product names ran past the card edge on narrow screens.\n\n- Clamp the name to two lines\n- Keep the price on its own line\n\nCloses #57.",
            ["labels"] = new JsonArray(
                new JsonObject { ["name"] = "frontend", ["color"] = "1d76db" },
                new JsonObject { ["name"] = "ui", ["color"] = "0e8a16" }),
            ["author"] = "bob",
            ["comments"] = _state.IssueComments?["42"]?.AsArray().Count ?? 0,
            ["reviews"] = new JsonArray(new JsonObject
            {
                ["kind"] = "devReviewer",
                ["standing"] = "reviewing",
                ["login"] = "hector",
                ["verdict"] = null,
            }),
        });
    }

    private JsonArray Epics()
    {
        if (!AnyForgeConnected)
            return [];
        return new JsonArray(new JsonObject
        {
            ["id"] = "M-1",
            ["number"] = 1,
            ["title"] = "Checkout that never forgets",
            ["url"] = "https://example.test/milestones/1",
            ["body"] = "## Checkout that never forgets\n\nA shopper can start a checkout, leave, and come back to the same cart.\n\n### What this covers\n\n- The cart badge stays in step with the cart\n- Order confirmation names the tax\n- The cart survives a leave",
            ["state"] = "open",
            ["openTickets"] = 2,
            ["closedTickets"] = 1,
            ["kind"] = "milestone",
        });
    }

    /// <summary>
    /// The three tickets on the Demo epic: two still open on the board, one already closed.
    /// </summary>
    private static JsonArray DemoTickets() =>
    [
        Ticket("I-57", 57, "Cart badge lags behind the cart", "open", "bob"),
        Ticket("I-61", 61, "Order confirmation email omits tax", "open", null),
        Ticket("I-12", 12, "Remember the cart after leave", "closed", null),
    ];

    private static JsonObject Ticket(string id, int number, string title, string state, string? assignee) => new()
    {
        ["id"] = id,
        ["number"] = number,
        ["title"] = title,
        ["body"] = title + ".",
        ["createdAt"] = "2026-03-01T08:00:00Z",
        ["updatedAt"] = "2026-03-02T08:00:00Z",
        ["url"] = $"https://github.com/example/repository/issues/{number}",
        ["assigneeLogin"] = assignee,
        ["author"] = "mia",
        ["comments"] = number == 57 ? 3 : 0,
        ["state"] = state,
    };

    private static int EpicNumber(string rest)
    {
        var path = rest.Split('?', 2)[0];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[1], out var number) ? number : 0;
    }

    private readonly Dictionary<string, (string Module, string Endpoint, string Token)> _tokens = new(StringComparer.Ordinal)
    {
        ["bob"] = ("github", "https://github.com", "demo"),
    };

    private static bool LooksLikeHostUrl(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
           && uri.Scheme is "http" or "https"
           && !string.IsNullOrWhiteSpace(uri.Host);

    /// <summary>
    /// The decision backlog the Train surface reads.
    ///
    /// Verdicts given here stay for the life of the Demo session, so judging a decision and coming
    /// back to it shows what you said rather than asking again.
    /// </summary>
    private FakeBackendResponseDto TrainingRoute(string method, string rest, FakeBackendRequestDto request)
    {
        if (method == "GET" && rest == "/repositories")
            return Json(DecisionRepositories());
        if (method == "GET" && rest == "/decisions")
            return Json(DecisionsFor(
                QueryValue(request.Query, "owner"),
                QueryValue(request.Query, "repository"),
                QueryValue(request.Query, "category"),
                QueryValue(request.Query, "verdict")));
        if (method == "POST" && rest.StartsWith("/decisions/", StringComparison.Ordinal)
            && rest.EndsWith("/review", StringComparison.Ordinal))
            return ReviewDecision(
                Uri.UnescapeDataString(rest["/decisions/".Length..^"/review".Length]),
                request.Body);
        if (method == "GET" && rest.StartsWith("/evidence/", StringComparison.Ordinal))
            return DecisionEvidence(Uri.UnescapeDataString(rest["/evidence/".Length..]));
        if (method == "GET" && rest == "/export")
            return DecisionExport(QueryValue(request.Query, "includePending") == "true");

        return NotFound();
    }

    private JsonArray DecisionRepositories()
    {
        lock (_gate)
        {
            var groups = _state.ProductDecisions
                .OfType<JsonObject>()
                .GroupBy(decision => $"{Text(decision, "owner")}/{Text(decision, "repository")}", StringComparer.Ordinal)
                .Select(group => new JsonObject
                {
                    ["owner"] = Text(group.First(), "owner"),
                    ["repository"] = Text(group.First(), "repository"),
                    ["pending"] = group.Count(decision => !Judged(decision)),
                    ["reviewed"] = group.Count(Judged),
                    ["categories"] = new JsonArray(
                    [
                        .. DecisionCategories.Select(category => (JsonNode)new JsonObject
                        {
                            ["category"] = category.Key,
                            ["label"] = category.Value,
                            ["pending"] = group.Count(decision =>
                                Text(decision, "category") == category.Key && !Judged(decision)),
                            ["reviewed"] = group.Count(decision =>
                                Text(decision, "category") == category.Key && Judged(decision))
                        })
                    ])
                })
                .OrderByDescending(repository => repository["pending"]!.GetValue<int>())
                .ThenBy(repository => repository["repository"]!.GetValue<string>(), StringComparer.Ordinal);

            return new JsonArray([.. groups.Select(repository => (JsonNode)repository)]);
        }
    }

    private JsonArray DecisionsFor(string? owner, string? repository, string? category, string? verdict)
    {
        lock (_gate)
        {
            var found = _state.ProductDecisions
                .OfType<JsonObject>()
                .Where(decision => owner is null || Same(Text(decision, "owner"), owner))
                .Where(decision => repository is null || Same(Text(decision, "repository"), repository))
                .Where(decision => category is null || Text(decision, "category") == category)
                .Where(decision => verdict is null || Text(decision, "verdict") == verdict)
                // What nobody has judged comes first: that is what a reader opened the surface for.
                .OrderBy(Judged)
                .ThenBy(decision => Text(decision, "recordedAt"), StringComparer.Ordinal);

            return new JsonArray([.. found.Select(decision => decision.DeepClone())]);
        }
    }

    private FakeBackendResponseDto ReviewDecision(string decisionId, string? body)
    {
        var verdict = ReadJsonString(body, "verdict") ?? "pending";
        if (verdict is not ("good" or "bad" or "pending"))
            return NotFound();

        var note = ReadJsonString(body, "note")?.Trim();

        lock (_gate)
        {
            var decision = _state.ProductDecisions
                .OfType<JsonObject>()
                .FirstOrDefault(item => Text(item, "id") == decisionId);
            if (decision is null)
                return NotFound();

            decision["verdict"] = verdict;
            decision["note"] = string.IsNullOrWhiteSpace(note) ? null : note;
            decision["reviewedAt"] = verdict == "pending" ? null : DateTimeOffset.UtcNow.ToString("o");
            return Json(decision.DeepClone());
        }
    }

    private FakeBackendResponseDto DecisionEvidence(string evidenceId)
    {
        lock (_gate)
        {
            var image = _state.DecisionEvidence?[evidenceId];
            if (image is null)
                return NotFound();

            return Json(new JsonObject
            {
                ["evidenceId"] = evidenceId,
                ["mimeType"] = image["mimeType"]?.DeepClone(),
                ["base64"] = image["base64"]?.DeepClone()
            });
        }
    }

    private FakeBackendResponseDto DecisionExport(bool includePending)
    {
        lock (_gate)
        {
            var lines = _state.ProductDecisions
                .OfType<JsonObject>()
                .Where(decision => includePending || Judged(decision))
                .Select(decision => new JsonObject
                {
                    ["id"] = Text(decision, "id"),
                    ["repository"] = $"{Text(decision, "owner")}/{Text(decision, "repository")}",
                    ["agent"] = Text(decision, "agent"),
                    ["category"] = Text(decision, "category"),
                    ["headline"] = Text(decision, "headline"),
                    ["detail"] = Text(decision, "detail"),
                    ["evidence"] = Text(decision, "evidence"),
                    ["recordedAt"] = Text(decision, "recordedAt"),
                    ["verdict"] = Text(decision, "verdict"),
                    ["note"] = decision["note"]?.DeepClone(),
                    ["reviewedAt"] = decision["reviewedAt"]?.DeepClone()
                }.ToJsonString())
                .ToArray();

            var body = lines.Length == 0 ? string.Empty : string.Join("\n", lines) + "\n";
            return new FakeBackendResponseDto(200, "application/x-ndjson", body);
        }
    }

    private static bool Judged(JsonObject decision) => Text(decision, "verdict") != "pending";

    private static string Text(JsonObject node, string name) => node[name]?.GetValue<string>() ?? string.Empty;

    private static bool Same(string left, string right)
        => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>The three categories, in the order both surfaces show them.</summary>
    private static readonly KeyValuePair<string, string>[] DecisionCategories =
    [
        new("product-vision", "Product vision"),
        new("gui-decisions", "GUI"),
        new("code-architecture", "Architecture")
    ];

    /// <summary>
    /// The picked queue, shared by every workspace. The Demo keeps it in the same shape the Server
    /// serves, so the Tasks tab arranges it here exactly as it would against a real Server.
    /// </summary>
    private JsonArray TaskQueue()
    {
        lock (_gate)
            return _state.TaskQueue.DeepClone().AsArray();
    }

    /// <summary>
    /// Open issues on a workspace's repository, minus the ones already queued. A queued issue is
    /// not offered again, which is what the Server's own picker does.
    /// </summary>
    private JsonArray OpenIssues(string workspaceId)
    {
        lock (_gate)
        {
            var queued = _state.TaskQueue
                .OfType<JsonObject>()
                .Select(task => task["id"]?.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal);
            return new JsonArray(
            [
                .. (_state.Issues?[workspaceId]?.AsArray() ?? []).OfType<JsonObject>()
                    .Where(issue => !queued.Contains(issue["id"]?.GetValue<string>()))
                    .Select(issue => issue.DeepClone())
            ]);
        }
    }

    private FakeBackendResponseDto EnqueueTask(string? body)
    {
        var workspaceId = ReadJsonString(body, "workspaceId");
        var issueId = ReadJsonString(body, "issueId");
        var target = ReadJsonString(body, "targetWorkspaceId");
        if (issueId is null)
            return NotFound();

        lock (_gate)
        {
            // No workspace named means the Server's task source, which the Demo reads from the
            // first workspace's repository, the same place GET /api/task-source/issues reads.
            if (workspaceId is null)
            {
                if (!AnyForgeConnected)
                    return NotFound();
                workspaceId = _state.Workspaces.OfType<JsonObject>().FirstOrDefault()?["id"]?.GetValue<string>();
                if (workspaceId is null)
                    return NotFound();
            }

            var issue = (_state.Issues?[workspaceId]?.AsArray() ?? [])
                .OfType<JsonObject>()
                .FirstOrDefault(item => item["id"]?.GetValue<string>() == issueId);
            if (issue is null)
                return NotFound();

            var task = new JsonObject
            {
                ["id"] = issueId,
                ["owner"] = DemoOwner,
                ["repository"] = DemoRepository,
                ["number"] = issue["number"]?.DeepClone(),
                ["title"] = issue["title"]?.DeepClone(),
                ["body"] = issue["body"]?.DeepClone(),
                ["url"] = issue["url"]?.DeepClone(),
                ["queuedAt"] = DateTimeOffset.UtcNow.ToString("o"),
                ["targetWorkspaceId"] = target,
                ["heldByWorkspaceId"] = null
            };
            _state.TaskQueue.Add(task);
            return Json(task.DeepClone());
        }
    }

    /// <summary>
    /// Changes to one queued task. The path carries owner and repository the way the Server's
    /// routes do, so only the trailing id and verb decide what happens.
    /// </summary>
    private FakeBackendResponseDto TaskMutation(string method, string rest, string? body)
    {
        var segments = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3)
            return NotFound();

        var id = Uri.UnescapeDataString(segments[2]);
        var verb = segments.Length > 3 ? segments[3] : null;
        lock (_gate)
        {
            var queue = _state.TaskQueue;
            var task = queue.OfType<JsonObject>().FirstOrDefault(item => item["id"]?.GetValue<string>() == id);
            if (task is null)
                return NotFound();

            if (method == "DELETE" && verb is null)
            {
                // A task a workspace is carrying stays, the same refusal the Server gives.
                if (task["heldByWorkspaceId"] is not null)
                    return new FakeBackendResponseDto(409, "application/json");
                queue.Remove(task);
                return new FakeBackendResponseDto(204, "application/json");
            }

            if (method == "POST" && verb == "release")
            {
                task["heldByWorkspaceId"] = null;
                return new FakeBackendResponseDto(204, "application/json");
            }

            if (method == "PUT" && verb == "position")
                return MoveTask(queue, task, ReadJsonInt(body, "index"));

            if (method == "PUT" && verb == "target")
            {
                task["targetWorkspaceId"] = ReadJsonString(body, "workspaceId");
                return new FakeBackendResponseDto(204, "application/json");
            }

            return NotFound();
        }
    }

    /// <summary>
    /// Lifts one task out of the queue and puts it back at a position, the way the Server rewrites
    /// the order. The position is clamped, so a drag that overshoots either end parks the task
    /// there rather than dropping it out of the queue.
    /// </summary>
    private static FakeBackendResponseDto MoveTask(JsonArray queue, JsonObject task, int? index)
    {
        if (index is null)
            return NotFound();

        var moved = task.DeepClone();
        queue.Remove(task);
        queue.Insert(Math.Clamp(index.Value, 0, queue.Count), moved);
        return new FakeBackendResponseDto(204, "application/json");
    }

    /// <summary>
    /// What the repository host reports for this workspace. The Demo answers the same shape a
    /// real forge capability returns, so a client fills from it without a demo-only path; a
    /// workspace the definition says nothing about reads as no host connected.
    /// </summary>
    private JsonNode Forge(string workspaceId)
        => _state.Forge?[workspaceId]?.DeepClone()
           ?? new JsonObject
           {
               ["availability"] = "notInstalled",
               ["moduleId"] = null,
               ["proposal"] = null,
               ["checks"] = new JsonArray(),
               ["threads"] = new JsonArray(),
               ["mergeability"] = null,
               ["detail"] = "No forge capability is enabled.",
               ["remedy"] = "Run: agent-up capabilities bootstrap"
           };

    private JsonArray Capabilities()
        => _state.Capabilities as JsonArray ?? [];

    private JsonObject? FindCapability(string? id)
        => string.IsNullOrWhiteSpace(id)
            ? null
            : Capabilities()
                .OfType<JsonObject>()
                .FirstOrDefault(module =>
                    string.Equals(module["id"]?.GetValue<string>(), id, StringComparison.Ordinal));

    private FakeBackendResponseDto UpdateCapabilitySettings(string id, string? body)
    {
        lock (_gate)
        {
            var module = FindCapability(id);
            if (module is null)
                return NotFound();
            JsonObject? values;
            try
            {
                values = JsonNode.Parse(body ?? "{}")?["values"] as JsonObject;
            }
            catch (JsonException)
            {
                values = null;
            }

            foreach (var setting in (module["settings"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var key = setting["key"]?.GetValue<string>() ?? "";
                if (values is null || !values.TryGetPropertyValue(key, out var value))
                    continue;
                var text = value?.GetValue<string>()?.Trim() ?? "";
                var secret = setting["kind"]?.GetValue<string>() == "secret";
                setting["hasValue"] = text.Length > 0;
                setting["value"] = secret || text.Length == 0 ? null : text;
            }

            SetCapability(module, module["enabled"]?.GetValue<bool>() == true);
            return Json(module);
        }
    }

    /// <summary>The Server's state rules: missing software first, then disabled, then a required setting with no value.</summary>
    private static void SetCapability(JsonObject module, bool enabled)
    {
        var available = module["available"]?.GetValue<bool>() != false;
        var needsSetup = (module["settings"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Any(setting => setting["required"]?.GetValue<bool>() == true && setting["hasValue"]?.GetValue<bool>() != true);
        var state = !available ? "unavailable" : !enabled ? "disabled" : needsSetup ? "needsSetup" : "ready";
        module["enabled"] = enabled;
        module["state"] = state;
        module["canRun"] = state == "ready";
        module["messages"] = new JsonArray();
    }

    private JsonObject PublicWorkspace(JsonObject workspace)
        => workspace.DeepClone().AsObject();

    private JsonObject LiveAgentSession(JsonNode? session)
    {
        var snapshot = session is JsonObject obj ? obj.DeepClone().AsObject() : new JsonObject();
        var agents = AgentCatalogDescriptors();
        var current = snapshot["agent"]?.GetValue<string>();
        var selected = agents
            .OfType<JsonObject>()
            .FirstOrDefault(item =>
                string.Equals(item["agent"]?.GetValue<string>(), current, StringComparison.OrdinalIgnoreCase)
                && item["available"]?.GetValue<bool>() == true);
        if (selected?["agent"] is JsonNode agent)
            snapshot["agent"] = agent.DeepClone();
        else
            snapshot.Remove("agent");
        snapshot["agents"] = agents;
        return snapshot;
    }

    private JsonArray AgentCatalogDescriptors()
        => new(
            [.. Capabilities()
                .OfType<JsonObject>()
                .Where(module =>
                    string.Equals(module["kind"]?.GetValue<string>(), "agent", StringComparison.Ordinal))
                .Select(DescribeFakeAgent)]);

    private static JsonObject DescribeFakeAgent(JsonObject module)
    {
        var id = module["id"]?.GetValue<string>() ?? string.Empty;
        var displayName = module["displayName"]?.GetValue<string>() ?? id;
        var enabled = module["enabled"]?.GetValue<bool>() == true;
        var canRun = module["canRun"]?.GetValue<bool>() ?? enabled;
        var available = enabled && canRun;
        if (available)
        {
            return new JsonObject
            {
                ["agent"] = id,
                ["available"] = true,
                ["displayName"] = displayName,
                ["unavailability"] = null,
                ["detail"] = null,
                ["remedy"] = null
            };
        }

        if (module["available"]?.GetValue<bool>() == false)
        {
            var missing = string.Join(", ", (module["missing"] as JsonArray ?? []).Select(item => item?.GetValue<string>()));
            return new JsonObject
            {
                ["agent"] = id,
                ["available"] = false,
                ["displayName"] = displayName,
                ["unavailability"] = "softwareNotFound",
                ["detail"] = $"{displayName} needs {missing}, which was not found on the Server host.",
                ["remedy"] = $"Install {missing} and keep it on PATH."
            };
        }

        if (!enabled)
        {
            return new JsonObject
            {
                ["agent"] = id,
                ["available"] = false,
                ["displayName"] = displayName,
                ["unavailability"] = "capabilityNotEnabled",
                ["detail"] = $"{displayName} is not enabled on this Server.",
                ["remedy"] = $"Enable the {id} capability."
            };
        }

        if (module["state"]?.GetValue<string>() == "needsSetup")
        {
            return new JsonObject
            {
                ["agent"] = id,
                ["available"] = false,
                ["displayName"] = displayName,
                ["unavailability"] = "settingsRequired",
                ["detail"] = $"{displayName} needs its endpoint and model before it can start.",
                ["remedy"] = $"Set them under {displayName} in Settings."
            };
        }

        return new JsonObject
        {
            ["agent"] = id,
            ["available"] = false,
            ["displayName"] = displayName,
            ["unavailability"] = "executableNotFound",
            ["detail"] = $"{id} ACP executable is not installed or is not on PATH.",
            ["remedy"] = $"Install the {id} ACP executable and keep it on PATH."
        };
    }

    private JsonObject? GitState(string workspaceId)
        => _state.Git?[workspaceId] as JsonObject;

    /// <summary>
    /// A member with a past conversation shows it when its transcript opens, as a Server replays
    /// its events. Nothing listens yet, so the events are recorded rather than published.
    /// </summary>
    private void SeedAgentHistory()
    {
        lock (_gate)
        {
            foreach (var (workspaceId, agent) in _state.Agents?.AsObject() ?? [])
            {
                if (agent?["history"] is not JsonArray history)
                    continue;
                foreach (var (item, type) in history.OfType<JsonObject>()
                    .Select(item => (item, type: item["type"]?.GetValue<string>()))
                    .Where(entry => entry.type is not null))
                {
                    _agentSequence++;
                    if (!_agentEvents.TryGetValue(workspaceId, out var events))
                    {
                        events = [];
                        _agentEvents[workspaceId] = events;
                    }

                    events.Add(new FakeServerEvent(_agentSequence, type!, item["payload"]?.DeepClone() ?? new JsonObject(), DateTimeOffset.UtcNow));
                }
            }
        }
    }

    private void CaptureTemplates()
    {
        _appTemplates.Clear();
        foreach (var workspace in _state.Workspaces.OfType<JsonObject>())
        {
            var id = workspace["id"]?.GetValue<string>();
            if (id is null)
                continue;
            _appTemplates[id] = (workspace["applications"] as JsonArray)?.DeepClone().AsArray() ?? [];
        }
    }

    private void ApplyWorkspacePhase(JsonObject workspace, string state, string? healthState, string applicationState)
    {
        workspace["state"] = state;
        if (healthState is null)
            workspace.Remove("healthState");
        else
            workspace["healthState"] = healthState;

        var id = workspace["id"]?.GetValue<string>();
        var applications = id is not null && _appTemplates.TryGetValue(id, out var template)
            ? template.DeepClone().AsArray()
            : [];
        foreach (var app in applications.OfType<JsonObject>())
            app["state"] = applicationState;
        workspace["applications"] = applications;
    }

    private int CancelLifecycle()
        => ++_lifecycleGeneration;

    private static string[] ReadJsonStringArray(string? body, string name)
    {
        if (string.IsNullOrWhiteSpace(body))
            return [];
        try
        {
            return (JsonNode.Parse(body)?[name] as JsonArray ?? [])
                .Select(item => item?.GetValue<string>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Cast<string>()
                .ToArray();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static bool ReadJsonBoolean(string? body, string name)
    {
        if (string.IsNullOrWhiteSpace(body))
            return false;
        try
        {
            return JsonNode.Parse(body)?[name]?.GetValue<bool>() ?? false;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private FakeBackendResponseDto ValidationFlows(string workspaceId, string rest, string query)
    {
        var application = NestedValidationApplication(rest, query);
        var flows = ListedValidationFlows(workspaceId)
            .Where(flow =>
                application is null
                || string.Equals(JsonString(flow, "application"), application, StringComparison.Ordinal))
            .Select(flow => flow.DeepClone());
        return Json(new JsonArray(flows.ToArray()));
    }

    private FakeBackendResponseDto ValidationFlow(string workspaceId, string id)
    {
        var flow = ListedValidationFlows(workspaceId)
            .FirstOrDefault(item => string.Equals(JsonString(item, "id"), id, StringComparison.Ordinal));
        return flow is null ? NotFound() : Json(flow.DeepClone());
    }

    private IEnumerable<JsonObject> ListedValidationFlows(string workspaceId)
        => JsonArrayAt(_state.Root, "validationFlows")
            .OfType<JsonObject>()
            .Where(flow => string.Equals(JsonString(flow, "workspaceId"), workspaceId, StringComparison.Ordinal));

    private FakeBackendResponseDto DatabaseRoute(
        string workspaceId,
        string application,
        string action,
        string method,
        FakeBackendRequestDto request)
    {
        if (!JsonTrue(FindApplication(workspaceId, application), "database"))
            return NotFound();
        var catalog = DatabaseCatalog(workspaceId, application);
        if (catalog is null)
            return NotFound();
        if (method == "GET" && action == "databases")
            return Json(new JsonObject { ["databases"] = CloneArray(JsonArrayAt(catalog, "names")) });
        if (method == "GET" && action == "tables")
        {
            var database = QueryValue(request.Query, "database") ?? "";
            return Json(new JsonObject { ["tables"] = CloneArray(JsonIndexArray(catalog["tables"], database)) });
        }

        if (method == "POST" && action == "query")
        {
            var database = ReadJsonString(request.Body, "database") ?? "";
            var table = TableNameFromSql(ReadJsonString(request.Body, "sql") ?? "");
            var data = table is null ? null : JsonIndexObject(JsonIndexObject(catalog["data"], database), table);
            return Json(new JsonObject
            {
                ["columns"] = CloneArray(JsonArrayAt(data, "columns")),
                ["rows"] = CloneArray(JsonArrayAt(data, "rows"))
            });
        }

        return NotFound();
    }

    private JsonObject? FindApplication(string workspaceId, string name)
    {
        var applications = JsonArrayAt(FindWorkspace(workspaceId), "applications");
        return applications.OfType<JsonObject>().FirstOrDefault(item =>
            string.Equals(JsonString(item, "name"), name, StringComparison.Ordinal));
    }

    private JsonObject? DatabaseCatalog(string workspaceId, string application)
        => JsonArrayAt(_state.Root, "databases")
            .OfType<JsonObject>()
            .FirstOrDefault(item =>
                string.Equals(JsonString(item, "workspaceId"), workspaceId, StringComparison.Ordinal)
                && string.Equals(JsonString(item, "application"), application, StringComparison.Ordinal));

    private static string? NestedValidationApplication(string rest, string query)
    {
        var application = QueryValue(query, "application");
        if (!string.IsNullOrEmpty(application))
            return application;
        const string prefix = "applications/";
        const string suffix = "/validation-flows";
        if (!rest.StartsWith(prefix, StringComparison.Ordinal) || rest.Length <= prefix.Length + suffix.Length)
            return null;
        var nested = rest[prefix.Length..^suffix.Length];
        return Uri.UnescapeDataString(nested);
    }

    private static bool TryParseDatabasePath(string rest, out string application, out string action)
    {
        application = "";
        action = "";
        const string prefix = "applications/";
        const string marker = "/database/";
        var markerAt = rest.IndexOf(marker, StringComparison.Ordinal);
        if (!rest.StartsWith(prefix, StringComparison.Ordinal) || markerAt < 0)
            return false;
        application = Uri.UnescapeDataString(rest[prefix.Length..markerAt]);
        action = rest[(markerAt + marker.Length)..];
        return action is "databases" or "tables" or "query";
    }

    private static string? TableNameFromSql(string sql)
    {
        var quoted = System.Text.RegularExpressions.Regex.Match(sql, @"from\s+""((?:[^""]|"""")+)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (quoted.Success)
            return quoted.Groups[1].Value.Replace("\"\"", "\"", StringComparison.Ordinal);
        var bare = System.Text.RegularExpressions.Regex.Match(sql, @"from\s+([A-Za-z_][\w]*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return bare.Success ? bare.Groups[1].Value : null;
    }

    private static JsonArray CloneArray(JsonArray? source)
        => source is null ? [] : source.DeepClone().AsArray();

    private static JsonArray JsonArrayAt(JsonNode? node, string name)
        => node?[name] as JsonArray ?? [];

    private static JsonArray? JsonIndexArray(JsonNode? node, string key)
        => node?[key] as JsonArray;

    private static JsonObject? JsonIndexObject(JsonNode? node, string? key)
    {
        if (key is null || node is null)
            return null;
        return node[key] as JsonObject;
    }

    private static string? JsonString(JsonObject node, string name)
        => node[name]?.GetValue<string>();

    private static bool JsonTrue(JsonObject? node, string name)
        => node?[name]?.GetValue<bool>() == true;

    private static FakeBackendResponseDto Json(JsonNode node)
        => new(200, "application/json", node.ToJsonString(WebOptions()));

    private static FakeBackendResponseDto NotFound()
        => new(404, "application/json", """{"title":"Not Found","detail":"The fake Server has no resource at that path."}""");

    private static JsonSerializerOptions WebOptions()
        => new(JsonSerializerDefaults.Web);
}
