using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.TaskSource.Controllers;

namespace AgentUp.Server.Features.Agents.Services;

/// <summary>
/// Watches merged pull requests and queues an epic assessment when a ticket in that epic landed.
/// The epic manager's ACP session is keyed to the epic, so later merges resume the same conversation.
/// </summary>
public sealed class EpicQueueService(
    IEpicWorkStore store,
    TaskSourceController source,
    IAgentWorkspaceSettingsRepository settings) : IAssignedEpicQueue
{
    public async Task<IReadOnlyList<AssignedIssue>> ListAwaitingAsync(string workspaceId, CancellationToken cancellationToken)
    {
        if (settings.Get(workspaceId).Member != TeamMemberKind.EpicManager)
            return [];
        await SyncAsync(workspaceId, cancellationToken);
        return store.List()
            .Where(item => item.HeldByWorkspaceId is null
                || item.HeldByWorkspaceId.Equals(workspaceId, StringComparison.OrdinalIgnoreCase))
            .Select(ToIssue)
            .ToArray();
    }

    public Task<bool> TryTakeAsync(string workspaceId, string id, CancellationToken cancellationToken)
    {
        var items = store.List().ToList();
        var index = items.FindIndex(item => item.Id == id);
        if (index < 0)
            return Task.FromResult(false);
        var item = items[index];
        if (item.HeldByWorkspaceId is { Length: > 0 }
            && !item.HeldByWorkspaceId.Equals(workspaceId, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);
        items[index] = item with { HeldByWorkspaceId = workspaceId };
        store.Save(items);
        return Task.FromResult(true);
    }

    public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> remaining)
    {
        var keep = remaining.Select(issue => issue.Id).ToHashSet(StringComparer.Ordinal);
        store.Save(store.List()
            .Where(item => keep.Contains(item.Id)
                || (item.HeldByWorkspaceId is { Length: > 0 }
                    && !item.HeldByWorkspaceId.Equals(workspaceId, StringComparison.OrdinalIgnoreCase)))
            .ToArray());
    }

    public AssignedIssue? Held(string workspaceId) =>
        store.List()
            .Where(item => item.HeldByWorkspaceId is not null
                && item.HeldByWorkspaceId.Equals(workspaceId, StringComparison.OrdinalIgnoreCase))
            .Select(ToIssue)
            .FirstOrDefault();

    public void Complete(string id)
    {
        var items = store.List().ToList();
        var item = items.FirstOrDefault(entry => entry.Id == id);
        if (item is null)
            return;
        store.AddReceipt(new EpicAssessmentReceipt(
            item.Owner,
            item.Repository,
            item.EpicNumber,
            item.MergedPullNumber,
            DateTimeOffset.UtcNow));
        store.Save(items.Where(entry => entry.Id != id).ToArray());
    }

    private async Task SyncAsync(string workspaceId, CancellationToken cancellationToken)
    {
        var identity = source.Describe().Identities.FirstOrDefault(item =>
            item.WorkspaceId.Equals(workspaceId, StringComparison.OrdinalIgnoreCase));
        if (identity is not { Connected: true, ModuleId.Length: > 0 })
            return;

        IReadOnlyList<AgentUp.Server.Features.TaskSource.DTOs.TaskSourceRepositoryDto> repositories;
        try
        {
            repositories = await source.ListRepositoriesAsync(cancellationToken);
        }
        catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
        {
            return;
        }

        var existing = store.List().ToList();
        var receipts = store.Receipts();
        foreach (var repository in repositories.Where(item =>
            item.ModuleId.Equals(identity.ModuleId, StringComparison.OrdinalIgnoreCase)))
        {
            IReadOnlyList<ForgeEpic> epics;
            IReadOnlyList<ForgeMergedPullRequest> pulls;
            try
            {
                epics = await source.ListEpicsAsync(identity.ModuleId, repository.Owner, repository.Name, cancellationToken);
                pulls = await source.ListMergedPullsAsync(identity.ModuleId, repository.Owner, repository.Name, cancellationToken);
            }
            catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
            {
                continue;
            }

            var byNumber = epics.ToDictionary(epic => epic.Number);
            foreach (var pull in pulls)
            {
                var epicNumber = pull.MilestoneNumber;
                if (epicNumber is null)
                {
                    var ticket = MergedPullEpicLink.ClosedTicketNumber(pull.Body, pull.HeadRef);
                    if (ticket is { } number)
                    {
                        try
                        {
                            var tickets = await source.ListIssuesAsync(
                                identity.ModuleId,
                                repository.Owner,
                                repository.Name,
                                cancellationToken);
                            epicNumber = tickets.FirstOrDefault(issue => issue.Number == number)?.MilestoneNumber;
                        }
                        catch (Exception failure) when (failure is HttpRequestException or TaskCanceledException)
                        {
                            epicNumber = null;
                        }
                    }
                }

                if (epicNumber is not { } matched || !byNumber.TryGetValue(matched, out var epic))
                    continue;
                if (receipts.Any(receipt =>
                    receipt.Owner.Equals(repository.Owner, StringComparison.OrdinalIgnoreCase)
                    && receipt.Repository.Equals(repository.Name, StringComparison.OrdinalIgnoreCase)
                    && receipt.EpicNumber == matched
                    && receipt.MergedPullNumber == pull.Number))
                    continue;
                var id = $"epic:{repository.Owner}/{repository.Name}#{matched}:pr:{pull.Number}";
                if (existing.Any(item => item.Id == id))
                    continue;
                existing.Add(new EpicWorkItem(
                    id,
                    identity.ModuleId,
                    repository.Owner,
                    repository.Name,
                    matched,
                    epic.Title,
                    Body(epic, pull),
                    epic.Url,
                    pull.Number));
            }
        }

        store.Save(existing);
    }

    private static string Body(ForgeEpic epic, ForgeMergedPullRequest pull)
    {
        var description = epic.Body.Trim();
        var landed = $"A ticket in this epic landed as pull request #{pull.Number}: {pull.Title} ({pull.Url}).";
        return description.Length == 0 ? landed : $"{description}\n\n{landed}";
    }

    private static AssignedIssue ToIssue(EpicWorkItem item) =>
        new(item.Id, item.EpicNumber, item.Title, item.Body, DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow, item.Url);
}
