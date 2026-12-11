namespace AgentUp.Server.Features.Agents.Models;

/// <summary>One initial proposal and at most nine resubmitted revisions.</summary>
public static class TaskSubmissionBudget
{
    public const int Limit = 10;

    public static bool IsKnown(QueuedTask task, string? head) => head is not null
        && (task.SubmittedHeads?.Contains(head, StringComparer.Ordinal) == true || task.Proposal?.Head == head);

    public static QueuedTask Submitted(QueuedTask task, string? head)
    {
        var known = task.SubmittedHeads ?? (task.Proposal?.Head is { } previous ? [previous] : Array.Empty<string>());
        var legacy = task.SubmittedHeads is null ? Math.Max(0, task.SubmissionCount - known.Count) : task.LegacySubmissionCount;
        return task with
        {
            SubmittedHeads = head is null || known.Contains(head, StringComparer.Ordinal) ? known : [.. known, head],
            LegacySubmissionCount = legacy + (head is null ? 1 : 0)
        };
    }

    public static QueuedTask Rejected(QueuedTask task, string reason) =>
        task.SubmissionCount >= Limit
            ? task with { Stage = TaskStage.Declined, DeclineReason = $"Submission limit ({Limit}) reached. {reason}" }
            : task with { Stage = TaskStage.ChangesRequested };
}
