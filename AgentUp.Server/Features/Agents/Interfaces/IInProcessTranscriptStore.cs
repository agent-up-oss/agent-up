using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Interfaces;

/// <summary>
/// The in-process agent's conversation, kept outside the process so a later activation of the
/// same epic (or ticket) can <c>session/load</c> it. ACP coding CLIs keep this themselves.
/// </summary>
public interface IInProcessTranscriptStore
{
    IReadOnlyList<InProcessChatMessage>? Load(string workspaceId, string sessionId);

    void Save(string workspaceId, string sessionId, IReadOnlyList<InProcessChatMessage> history);
}
