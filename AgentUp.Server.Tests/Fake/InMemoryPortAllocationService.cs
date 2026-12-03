using AgentUp.Server.Features.Ports.Interfaces;
using AgentUp.Server.Features.Ports.Models;
using AgentUp.Server.Features.Ports.Services;

namespace AgentUp.Server.Tests.Fake;

internal sealed class InMemoryPortAllocationService : IPortAllocationService
{
    private readonly Dictionary<string, int> _ranges = new();
    private readonly Queue<int> _freeRanges = new();
    private int _next = 0;

    public Task<int> GetBasePortAsync(string workspaceId)
    {
        if (!_ranges.TryGetValue(workspaceId, out var idx))
        {
            idx = _freeRanges.Count > 0 ? _freeRanges.Dequeue() : _next++;
            _ranges[workspaceId] = idx;
        }
        return Task.FromResult(10000 + idx * 100);
    }

    public async Task<WorkspacePortRange> GetRangeAsync(string workspaceId)
    {
        var basePort = await GetBasePortAsync(workspaceId);
        return new WorkspacePortRange(basePort, basePort + 99);
    }

    public Task<int> GetConflictFreeBasePortAsync(string workspaceId, int portCount) =>
        GetBasePortAsync(workspaceId);

    public Task ReleaseAsync(string workspaceId)
    {
        if (_ranges.Remove(workspaceId, out var idx))
            _freeRanges.Enqueue(idx);
        return Task.CompletedTask;
    }
}
