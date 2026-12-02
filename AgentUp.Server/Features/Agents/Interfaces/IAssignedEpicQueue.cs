using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Interfaces;

/// <summary>
/// Epics that need an assessment because a ticket in them just merged. Separate from the author
/// issue queue and the reviewer proposal queue: an epic manager does not pick issues or reviews.
/// </summary>
public interface IAssignedEpicQueue
{
    Task<IReadOnlyList<AssignedIssue>> ListAwaitingAsync(string workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one epic assessment for this manager. False means another manager already holds it.
    /// </summary>
    Task<bool> TryTakeAsync(string workspaceId, string id, CancellationToken cancellationToken);

    void Replace(string workspaceId, IReadOnlyList<AssignedIssue> remaining);

    AssignedIssue? Held(string workspaceId);

    void Complete(string id);
}
