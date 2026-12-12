using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Fake;

/// <summary>In-memory epic work for tests that do not need the JSON file.</summary>
internal sealed class MemoryEpicWorkStore : IEpicWorkStore
{
    private List<EpicWorkItem> _items = [];
    private List<EpicAssessmentReceipt> _receipts = [];

    public IReadOnlyList<EpicWorkItem> List() => _items;

    public void Save(IReadOnlyList<EpicWorkItem> items) => _items = [.. items];

    public IReadOnlyList<EpicAssessmentReceipt> Receipts() => _receipts;

    public void AddReceipt(EpicAssessmentReceipt receipt)
    {
        _receipts = _receipts
            .Where(item => !(item.Owner == receipt.Owner
                && item.Repository == receipt.Repository
                && item.EpicNumber == receipt.EpicNumber
                && item.MergedPullNumber == receipt.MergedPullNumber
                && item.Outcome == receipt.Outcome && item.ModuleId == receipt.ModuleId && item.SourceOrigin == receipt.SourceOrigin))
            .Append(receipt)
            .ToList();
    }
}
