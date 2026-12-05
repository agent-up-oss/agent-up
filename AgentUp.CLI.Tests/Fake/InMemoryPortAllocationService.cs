using AgentUp.Server.Features.Ports.Interfaces;
using AgentUp.Server.Features.Ports.Models;
using AgentUp.Server.Features.Ports.Services;

namespace AgentUp.CLI.Tests.Fake;

internal sealed class InMemoryPortAllocationService : IPortAllocationService
{
    private readonly Dictionary<string, int> _ranges = new();
    private readonly Queue<int> _freeRanges = new();
    private int _next = 0;

    public Task<int> GetBasePortAsync(string workspaceId) => Task.FromResult(BasePortFor(workspaceId));

    public Task<int> GetConflictFreeBasePortAsync(string workspaceId, int portCount) =>
        GetBasePortAsync(workspaceId);

    public Task<WorkspacePortRange> GetRangeAsync(string workspaceId)
    {
        var basePort = BasePortFor(workspaceId);
        return Task.FromResult(new WorkspacePortRange(basePort, basePort + 99));
    }

    private int BasePortFor(string workspaceId)
    {
        if (!_ranges.TryGetValue(workspaceId, out var idx))
        {
            idx = _freeRanges.Count > 0 ? _freeRanges.Dequeue() : _next++;
            _ranges[workspaceId] = idx;
        }
        return 10000 + idx * 100;
    }

    public Task ReleaseAsync(string workspaceId)
    {
        if (_ranges.Remove(workspaceId, out var idx))
            _freeRanges.Enqueue(idx);
        return Task.CompletedTask;
    }
}
