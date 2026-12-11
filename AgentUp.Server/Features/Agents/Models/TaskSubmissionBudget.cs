namespace AgentUp.Server.Features.Agents.Models;

/// <summary>One initial proposal and at most nine resubmitted revisions.</summary>
public static class TaskSubmissionBudget
{
    public const int Limit = 10;

    public static QueuedTask Rejected(QueuedTask task, string reason) =>
        task.Proposal is { Revision: >= Limit }
            ? task with { Stage = TaskStage.Declined, DeclineReason = $"Submission limit ({Limit}) reached. {reason}" }
            : task with { Stage = TaskStage.ChangesRequested };
}
