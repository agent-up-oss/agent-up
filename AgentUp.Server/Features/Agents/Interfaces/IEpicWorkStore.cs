using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Interfaces;

public interface IEpicWorkStore
{
    IReadOnlyList<EpicWorkItem> List();

    void Save(IReadOnlyList<EpicWorkItem> items);

    IReadOnlyList<EpicAssessmentReceipt> Receipts();

    void AddReceipt(EpicAssessmentReceipt receipt);
}
