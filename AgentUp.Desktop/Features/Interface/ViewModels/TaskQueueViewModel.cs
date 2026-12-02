using System.Collections.ObjectModel;
using System.Reactive;
using AgentUp.Desktop.Features.Interface.Controllers;
using AgentUp.Desktop.Features.Interface.Models;
using ReactiveUI;

namespace AgentUp.Desktop.Features.Interface.ViewModels;

/// <summary>
/// The queue the agents work from, and the issues you can add to it.
///
/// This is the one place the work is decided. An issue on the host is only a candidate; it reaches
/// an agent when it is picked into this list, and it is worked in the order this list holds.
/// </summary>
public sealed class TaskQueueViewModel : ReactiveObject
{
    private readonly TaskQueueController _queue;
    /// <summary>Counts reads so a superseded one can tell it is no longer the newest.</summary>
    private int _reads;

    private bool _isLoading;
    private string? _errorMessage;
    private bool _hasRead;
    private string? _offeringWorkspaceId;
    /// <summary>Where the issues on offer are picked from; null when a chosen repository offered them.</summary>
    private string? _pickFrom;
    private string? _moduleId;
    private string? _owner;
    private string? _repository;
    /// <summary>The whole queue as the Server holds it, which the screen shows in two parts.</summary>
    private IReadOnlyList<QueuedTask> _wholeQueue = [];

    public TaskQueueViewModel(TaskQueueController queue)
    {
        _queue = queue;
        RefreshCommand = ReactiveCommand.CreateFromTask(() => ReadAsync());
    }

    /// <summary>The whole queue as the Server holds it, with each task's stage, proposal and reviews.</summary>
    public IReadOnlyList<QueuedTask> Tasks => _wholeQueue;

    /// <summary>The tasks still waiting to be taken, in the order they will be worked.</summary>
    public ObservableCollection<QueuedTaskRowViewModel> Queue { get; } = [];

    /// <summary>The tasks a workspace has taken off the queue and is working now.</summary>
    public ObservableCollection<WorkingTaskRowViewModel> Working { get; } = [];

    /// <summary>Open issues on the offering workspace's repository that are not queued yet.</summary>
    public ObservableCollection<OfferedIssueRowViewModel> Offered { get; } = [];

    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set => this.RaiseAndSetIfChanged(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => this.RaiseAndSetIfChanged(ref _errorMessage, value);
    }

    public bool HasError => ErrorMessage is { Length: > 0 };

    public bool HasQueue => Queue.Count > 0;

    public bool HasWorking => Working.Count > 0;

    public bool HasOffered => Offered.Count > 0;

    public string EmptyQueueHint => _hasRead
        ? "Nothing is queued, so the agents have nothing to take. Pick an issue below."
        : "Reading the queue…";

    public string EmptyOfferedHint => _offeringWorkspaceId is null
        ? "Open a workspace to see the issues on its repository."
        : "Every open issue on this repository is already queued.";

    /// <summary>
    /// The team, so the issues offered come from a workspace that actually has a repository. Every
    /// workspace here is a worktree of one repository, so the first is enough to ask.
    /// </summary>
    public void Attach(IReadOnlyList<TeamMember> team) =>
        _offeringWorkspaceId = team.FirstOrDefault()?.WorkspaceId;

    /// <summary>
    /// The repository the Tasks page is drilled into. Null returns to offering the open
    /// workspace's own issues, which is what the classic shell still does.
    /// </summary>
    public void SelectRepository(string? moduleId, string? owner, string? repository)
    {
        _moduleId = moduleId;
        _owner = owner;
        _repository = repository;
    }

    public async Task ReadAsync(CancellationToken cancellationToken = default)
    {
        var read = ++_reads;
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var queued = await _queue.ListAsync(cancellationToken);
            var offered = _moduleId is { Length: > 0 } && _owner is { Length: > 0 } && _repository is { Length: > 0 }
                ? await _queue.ListRepositoryAsync(_moduleId, _owner, _repository, cancellationToken)
                : await _queue.ListOfferedAsync(_offeringWorkspaceId, cancellationToken);
            if (read != _reads) return;
            _hasRead = true;
            _pickFrom = offered.PickFrom;
            _moduleId = offered.ModuleId ?? _moduleId;
            _owner = offered.Owner ?? _owner;
            _repository = offered.Repository ?? _repository;
            Apply(queued, offered.Issues);
        }
        catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
        {
            if (read != _reads) return;
            ErrorMessage = failure.Message;
            this.RaisePropertyChanged(nameof(HasError));
        }
        finally
        {
            if (read == _reads) IsLoading = false;
        }
    }

    private void Apply(IReadOnlyList<QueuedTask> queued, IReadOnlyList<OfferedIssue> offered)
    {
        // A task a workspace has taken has left the queue: it is being worked, and the order no
        // longer counts it. It comes back only when the work on it is stopped.
        Queue.Clear();
        foreach (var task in queued.Where(task => task.HeldByWorkspaceId is null))
            Queue.Add(new QueuedTaskRowViewModel(task, this));

        Working.Clear();
        foreach (var task in queued.Where(task => task.HeldByWorkspaceId is not null))
            Working.Add(new WorkingTaskRowViewModel(task, this));

        _wholeQueue = queued;

        // An issue already in the queue is not offered again: picking it twice would change
        // nothing, and showing it invites the click that does nothing.
        var queuedIds = queued.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
        Offered.Clear();
        foreach (var issue in offered.Where(issue => !queuedIds.Contains(issue.Id)))
            Offered.Add(new OfferedIssueRowViewModel(issue, this));

        this.RaisePropertyChanged(nameof(HasQueue));
        this.RaisePropertyChanged(nameof(HasWorking));
        this.RaisePropertyChanged(nameof(HasOffered));
        this.RaisePropertyChanged(nameof(EmptyQueueHint));
        this.RaisePropertyChanged(nameof(EmptyOfferedHint));
    }

    internal async Task PickAsync(OfferedIssue issue)
    {
        // A chosen repository is picked through the token stored for that host. Naming a workspace
        // would send the Server to that workspace's repository, where the issue may not exist.
        if (_moduleId is { Length: > 0 } && _owner is { Length: > 0 } && _repository is { Length: > 0 })
        {
            await Run(token => _queue.EnqueueAsync(null, issue.Id, null, token, _moduleId, _owner, _repository));
            return;
        }

        if (_pickFrom is not null && _pickFrom != _offeringWorkspaceId) return;
        await Run(token => _queue.EnqueueAsync(_pickFrom, issue.Id, null, token));
    }

    internal Task RemoveAsync(QueuedTask task) => Run(token => _queue.RemoveAsync(task, token));

    /// <summary>
    /// Stops work on a task, which puts it back in the queue for whoever asks next.
    /// </summary>
    internal Task StopAsync(QueuedTask task) => Run(token => _queue.ReleaseAsync(task, token));

    /// <summary>
    /// Steps a waiting task one place. The screen lists only what is waiting, so the position is
    /// turned back into a position in the queue the Server holds before it is sent.
    /// </summary>
    internal Task MoveAsync(QueuedTask task, int delta)
    {
        var index = Queue.ToList().FindIndex(row => row.Id == task.Id);
        if (index < 0) return Task.CompletedTask;
        return Run(token => _queue.MoveAsync(task, QueueIndexFor(task, index + delta), token));
    }

    /// <summary>
    /// Where a place among the waiting tasks sits in the whole queue. The task goes immediately
    /// before whichever waiting task holds that place once this one is lifted out, which is how
    /// the Server rewrites the order too.
    /// </summary>
    private int QueueIndexFor(QueuedTask task, int waitingIndex)
    {
        var rest = _wholeQueue.Where(item => item.Id != task.Id).ToList();
        var anchor = rest.Where(item => item.HeldByWorkspaceId is null).ElementAtOrDefault(waitingIndex);
        return anchor is null ? rest.Count : rest.IndexOf(anchor);
    }

    /// <summary>
    /// Runs one change and re-reads. The Server owns the queue, so the list is re-read rather than
    /// edited here: a change that the Server refused must not leave the screen saying it happened.
    /// </summary>
    private async Task Run(Func<CancellationToken, Task> change)
    {
        string? refused = null;
        try
        {
            await change(CancellationToken.None);
        }
        catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
        {
            refused = failure.Message;
        }

        await ReadAsync();

        // After the re-read, not before: the read clears the error it did not cause, so saying
        // why a change was refused first would flash the message and wipe it in the same breath.
        if (refused is null) return;
        ErrorMessage = refused;
        this.RaisePropertyChanged(nameof(HasError));
    }
}

/// <summary>One task waiting to be taken.</summary>
public sealed class QueuedTaskRowViewModel
{
    private readonly QueuedTask _task;

    public QueuedTaskRowViewModel(QueuedTask task, TaskQueueViewModel queue)
    {
        _task = task;
        RemoveCommand = ReactiveCommand.CreateFromTask(() => queue.RemoveAsync(task));
        MoveUpCommand = ReactiveCommand.CreateFromTask(() => queue.MoveAsync(task, -1));
        MoveDownCommand = ReactiveCommand.CreateFromTask(() => queue.MoveAsync(task, 1));
    }

    public string Id => _task.Id;

    public string TaskLabel => $"#{_task.Number} · {_task.Title}";

    public string RepositoryLabel => $"{_task.Owner}/{_task.Repository}";

    /// <summary>The one workspace this queued task is pointed at, when it has an assignee.</summary>
    public string? TargetWorkspaceId => _task.TargetWorkspaceId;

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    public ReactiveCommand<Unit, Unit> MoveUpCommand { get; }

    public ReactiveCommand<Unit, Unit> MoveDownCommand { get; }
}

/// <summary>
/// One task a workspace has taken off the queue and is working.
///
/// There is nothing to reorder here, because the work has started: the only thing left to decide
/// is whether it carries on, and stopping it puts the task back in the queue.
/// </summary>
public sealed class WorkingTaskRowViewModel
{
    private readonly QueuedTask _task;

    public WorkingTaskRowViewModel(QueuedTask task, TaskQueueViewModel queue)
    {
        _task = task;
        StopCommand = ReactiveCommand.CreateFromTask(() => queue.StopAsync(task));
    }

    public string Id => _task.Id;

    public string TaskLabel => $"#{_task.Number} · {_task.Title}";

    public string RepositoryLabel => $"{_task.Owner}/{_task.Repository}";

    /// <summary>The workspace working the task, so the board can name the agent.</summary>
    public string? HeldByWorkspaceId => _task.HeldByWorkspaceId;

    public ReactiveCommand<Unit, Unit> StopCommand { get; }
}

/// <summary>One open issue that is not queued yet.</summary>
public sealed class OfferedIssueRowViewModel
{
    private readonly OfferedIssue _issue;

    public OfferedIssueRowViewModel(OfferedIssue issue, TaskQueueViewModel queue)
    {
        _issue = issue;
        PickCommand = ReactiveCommand.CreateFromTask(() => queue.PickAsync(issue));
    }

    public string Id => _issue.Id;

    public int Number => _issue.Number;

    public string Title => _issue.Title;

    public string Url => _issue.Url;

    public string IssueLabel => $"#{_issue.Number} · {_issue.Title}";

    /// <summary>The host's one assignee login, when the issue names one.</summary>
    public string? AssigneeLogin => _issue.AssigneeLogin;

    public ReactiveCommand<Unit, Unit> PickCommand { get; }
}
