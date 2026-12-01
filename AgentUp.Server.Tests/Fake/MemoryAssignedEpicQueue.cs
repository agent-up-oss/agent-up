using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Fake;

/// <summary>In-memory epic assessments for tests that hold one manager's work without a host.</summary>
internal sealed class MemoryAssignedEpicQueue : IAssignedEpicQueue
{
    private readonly List<AssignedIssue> _items = [];
    private readonly Dictionary<string, string> _holders = new(StringComparer.Ordinal);

    public List<string> Completed { get; } = [];

    public bool RefuseTake { get; set; }

    public void Seed(AssignedIssue issue) => _items.Add(issue);

    public Task<IReadOnlyList<AssignedIssue>> ListAwaitingAsync(string workspaceId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<AssignedIssue>>(_items
            .Where(item => !_holders.TryGetValue(item.Id, out var holder)
                || holder.Equals(workspaceId, StringComparison.OrdinalIgnoreCase))
            .ToArray());

    public Task<bool> TryTakeAsync(string workspaceId, string id, CancellationToken cancellationToken)
    {
        if (RefuseTake)
        {
            _items.RemoveAll(item => item.Id == id);
            return Task.FromResult(false);
        }
        if (_items.All(item => item.Id != id))
            return Task.FromResult(false);
        if (_holders.TryGetValue(id, out var holder)
            && !holder.Equals(workspaceId, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);
        _holders[id] = workspaceId;
        return Task.FromResult(true);
    }

    public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> remaining)
    {
        var keep = remaining.Select(issue => issue.Id).ToHashSet(StringComparer.Ordinal);
        _items.RemoveAll(item =>
            _holders.TryGetValue(item.Id, out var holder)
            && holder.Equals(workspaceId, StringComparison.OrdinalIgnoreCase)
            && !keep.Contains(item.Id));
    }

    public AssignedIssue? Held(string workspaceId) =>
        _items.FirstOrDefault(item =>
            _holders.TryGetValue(item.Id, out var holder)
            && holder.Equals(workspaceId, StringComparison.OrdinalIgnoreCase));

    public void Complete(string id)
    {
        Completed.Add(id);
        _items.RemoveAll(item => item.Id == id);
        _holders.Remove(id);
    }
}
