using System.Reactive.Linq;
using AgentUp.Desktop.Features.Agents.DTOs;
using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.ViewModels;

namespace AgentUp.Desktop.Features.Interface.Services;

/// <summary>
/// The Tasks page's forge connections and the repository currently open on that page.
/// The view holds one of these and applies it; it does not decide the rows or the host URL.
/// Each team member has their own token; the board remembers which member's Settings tab is open.
/// </summary>
public sealed class CommandCenterTaskSourceBoard
{
    public const int RefreshSeconds = 30;

    public string AuthTab { get; private set; } = "";

    public string ForgeTab { get; private set; } = "github";

    public string TasksTab { get; private set; } = "issues";

    public string? OpenModule { get; private set; }

    public string? OpenOwner { get; private set; }

    public string? OpenName { get; private set; }

    public IReadOnlyList<TaskSourceRepository> Repositories { get; private set; } = [];

    public IReadOnlyList<CommandCenterTaskSlot> DevPulls { get; private set; } = [];

    public IReadOnlyList<CommandCenterTaskSlot> PmPulls { get; private set; } = [];

    public IReadOnlyList<CommandCenterTaskSlot> Epics { get; private set; } = [];

    public IReadOnlyList<TaskSourceEpic> LoadedEpics { get; private set; } = [];

    public IReadOnlyList<TaskSourcePull> LoadedPulls { get; private set; } = [];

    public IReadOnlyList<string> TaskStack { get; private set; } = [];

    public bool SourceRequested { get; private set; }

    public string? OpenRepositoryLabel => OpenOwner is null ? null : $"{OpenOwner}/{OpenName}";

    public IReadOnlyList<CommandCenterTaskSlot> VisibleDevPulls => OpenOwner is null ? [] : DevPulls;

    public IReadOnlyList<CommandCenterTaskSlot> VisiblePmPulls => OpenOwner is null ? [] : PmPulls;

    public IReadOnlyList<CommandCenterTaskSlot> VisibleEpics => OpenOwner is null ? [] : Epics;

    public IReadOnlyList<CommandCenterRepositorySlot> RepositorySlots()
        => Repositories.Select(repository => new CommandCenterRepositorySlot(
            $"{repository.ModuleId}/{repository.Owner}/{repository.Name}",
            $"{repository.Owner}/{repository.Name}",
            repository.ModuleId == "forgejo" ? "Forgejo" : "GitHub",
            (repository.Members ?? []).Select(member => new CommandCenterMemberSlot(
                member.WorkspaceId,
                member.DisplayName,
                member.Initials)).ToArray())).ToArray();

    public void ShowAuthTab(string? id)
    {
        if (!string.IsNullOrEmpty(id))
            AuthTab = id;
    }

    public void ShowForgeTab(string? id)
    {
        if (!string.IsNullOrEmpty(id))
            ForgeTab = id;
    }

    public void ShowTasksTab(string tab) => TasksTab = tab;

    public void CloseRepository(TaskQueueViewModel? tasks)
    {
        OpenModule = null;
        OpenOwner = null;
        OpenName = null;
        DevPulls = [];
        PmPulls = [];
        Epics = [];
        LoadedEpics = [];
        LoadedPulls = [];
        TaskStack = [];
        tasks?.SelectRepository(null, null, null);
    }

    public bool OpenRepository(string? id, TaskQueueViewModel? tasks)
    {
        var parsed = CommandCenterScene.ParseRepositoryKey(id);
        if (parsed is null)
            return false;
        OpenModule = parsed.Value.ModuleId;
        OpenOwner = parsed.Value.Owner;
        OpenName = parsed.Value.Name;
        TasksTab = "issues";
        tasks?.SelectRepository(OpenModule, OpenOwner, OpenName);
        return true;
    }

    public IReadOnlyList<CommandCenterTaskSlot> TasksOf(TaskQueueViewModel? tasks, IReadOnlyList<TeamStanding> team)
    {
        if (tasks is null || OpenOwner is null)
            return [];
        var repo = $"{OpenOwner}/{OpenName}";
        bool Mine(string label) => string.Equals(label, repo, StringComparison.OrdinalIgnoreCase);
        string Holder(string? id) => team.FirstOrDefault(standing => standing.WorkspaceId == id)?.DisplayName ?? "";
        string Face(string? workspaceId, string? login = null)
        {
            var name = workspaceId is { Length: > 0 } ? Holder(workspaceId) : null;
            var source = name is { Length: > 0 } ? name : login;
            return source is { Length: > 0 } ? TaskSourceMember.InitialsFrom(source) : "";
        }

        return
        [
            .. tasks.Working.Where(row => Mine(row.RepositoryLabel)).Select(row => new CommandCenterTaskSlot(
                row.Id, row.TaskLabel, row.RepositoryLabel, Holder(row.HeldByWorkspaceId), "stop", Face(row.HeldByWorkspaceId))),
            .. tasks.Queue.Where(row => Mine(row.RepositoryLabel)).Select(row => new CommandCenterTaskSlot(
                row.Id, row.TaskLabel, row.RepositoryLabel, "", "dequeue", Face(row.TargetWorkspaceId))),
            .. tasks.Offered.Select(row => new CommandCenterTaskSlot(
                row.Id, row.IssueLabel, repo, "", "queue", Face(null, row.AssigneeLogin))),
        ];
    }

    /// <summary>
    /// The standing for a team-card or Apps held-work click. An empty member id is the open agent.
    /// </summary>
    public static TeamStanding? StandingOf(
        IReadOnlyList<TeamStanding> team,
        TeamStanding? open,
        string? memberId)
    {
        var id = memberId is { Length: > 0 } ? memberId : open?.WorkspaceId;
        if (string.IsNullOrEmpty(id))
            return null;
        return team.FirstOrDefault(item => item.WorkspaceId == id)
            ?? (open?.WorkspaceId == id ? open : null);
    }

    /// <summary>
    /// Opens the issue or epic a team member holds, on Tasks. Epic managers open the linked epic
    /// on the Epics tab; everyone else opens the issue they are carrying.
    /// </summary>
    public async Task<bool> OpenHeldWorkAsync(
        TeamStanding standing,
        TaskQueueViewModel? tasks,
        TaskSourceViewModel? source)
    {
        await EnsureSourceAsync(source);
        if (Repositories.Count == 0)
            return false;

        if (standing.Role == TeamRoleKind.EpicManager && standing.TaskNumber is int epicNumber)
        {
            var repository = Repositories[0];
            if (!OpenRepository($"{repository.ModuleId}/{repository.Owner}/{repository.Name}", tasks))
                return false;
            ShowTasksTab("epics");
            await LoadOpenRepositoryAsync(tasks, source);
            var epic = LoadedEpics.FirstOrDefault(item => item.Number == epicNumber);
            if (epic is null)
                return false;
            PushTask(epic.Id);
            return true;
        }

        if (tasks is not null)
            await tasks.ReadAsync();
        var held = (tasks?.Working ?? []).FirstOrDefault(row => row.HeldByWorkspaceId == standing.WorkspaceId);
        if (held is null)
            return false;
        var parts = held.RepositoryLabel.Split('/');
        var match = Repositories.FirstOrDefault(item =>
                parts.Length == 2
                && string.Equals(item.Owner, parts[0], StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, parts[1], StringComparison.OrdinalIgnoreCase))
            ?? Repositories[0];
        if (!OpenRepository($"{match.ModuleId}/{match.Owner}/{match.Name}", tasks))
            return false;
        ShowTasksTab("issues");
        await LoadOpenRepositoryAsync(tasks, source);
        PushTask(held.Id);
        return true;
    }

    public void PushTask(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return;
        var stack = TaskStack.ToList();
        var at = stack.LastIndexOf(id);
        TaskStack = at >= 0 ? stack.Take(at + 1).ToArray() : [.. stack, id];
    }

    public void PopTask()
        => TaskStack = TaskStack.Count == 0 ? [] : TaskStack.Take(TaskStack.Count - 1).ToArray();

    public void CloseTask() => TaskStack = [];

    public async Task EnsureSourceAsync(TaskSourceViewModel? source)
    {
        if (source is null)
            return;
        if (SourceRequested && Repositories.Count > 0)
            return;
        await RefreshSourceAsync(source);
    }

    public async Task RefreshSourceAsync(TaskSourceViewModel? source)
    {
        if (source is null)
            return;
        SourceRequested = true;
        await source.LoadAsync();
        await source.LoadRepositoriesAsync();
        Repositories = source.Repositories;
    }

    public async Task SaveTokenAsync(
        TaskSourceViewModel? source,
        string workspaceId,
        IReadOnlyDictionary<string, string>? fields,
        string? text)
    {
        var (token, endpoint) = CommandCenterScene.TokenSave(fields, text);
        if (source is null || workspaceId.Length == 0 || token.Length == 0)
            return;
        await source.SaveAsync(workspaceId, ForgeTab, endpoint, token);
        Repositories = source.Repositories;
    }

    public async Task ForgetTokenAsync(TaskSourceViewModel? source, string workspaceId)
    {
        if (source is null || workspaceId.Length == 0)
            return;
        await source.ForgetAsync(workspaceId);
        Repositories = source.Repositories;
    }

    public async Task LoadOpenRepositoryAsync(TaskQueueViewModel? tasks, TaskSourceViewModel? source)
    {
        if (tasks is not null)
            await tasks.ReadAsync();
        if (source is null || OpenModule is null || OpenOwner is null || OpenName is null)
        {
            DevPulls = [];
            PmPulls = [];
            Epics = [];
            LoadedEpics = [];
            LoadedPulls = [];
            return;
        }

        var module = OpenModule;
        var owner = OpenOwner;
        var name = OpenName;
        try
        {
            var pulls = await source.PullsAsync(module, owner, name);
            var epics = await source.EpicsAsync(module, owner, name);
            var withTickets = new List<TaskSourceEpic>(epics.Count);
            foreach (var epic in epics)
            {
                IReadOnlyList<TaskSourceTicket> tickets = [];
                try
                {
                    tickets = await source.TicketsAsync(module, owner, name, epic.Number);
                }
                catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
                {
                    tickets = [];
                }

                withTickets.Add(epic with { Tickets = tickets });
            }

            if (OpenModule != module || OpenOwner != owner || OpenName != name)
                return;
            var repo = $"{owner}/{name}";
            LoadedPulls = pulls;
            LoadedEpics = withTickets;
            DevPulls = CommandCenterScene.ReviewRows(pulls, "devReviewer", repo);
            PmPulls = CommandCenterScene.ReviewRows(pulls, "pmReviewer", repo);
            Epics = CommandCenterScene.EpicRows(withTickets, repo);
        }
        catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
        {
            DevPulls = [];
            PmPulls = [];
            Epics = [];
            LoadedEpics = [];
            LoadedPulls = [];
        }
    }

    public CommandCenterTaskDetail? OpenedDetail(TaskQueueViewModel? tasks, IReadOnlyList<TeamStanding> team)
    {
        var id = TaskStack.Count == 0 ? null : TaskStack[^1];
        if (id is null || OpenOwner is null)
            return null;
        var members = Repositories.FirstOrDefault(repository =>
            repository.ModuleId == OpenModule
            && repository.Owner == OpenOwner
            && repository.Name == OpenName)?.Members;
        return CommandCenterTaskSheet.Resolve(
            id,
            $"{OpenOwner}/{OpenName}",
            LoadedEpics,
            LoadedPulls,
            tasks,
            team,
            members);
    }

    public void PickOffered(TaskQueueViewModel? tasks, string? id)
    {
        var row = tasks?.Offered.FirstOrDefault(item => item.Id == id);
        row?.PickCommand.Execute().Subscribe();
    }
}
