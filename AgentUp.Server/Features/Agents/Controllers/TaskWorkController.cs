using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Services;

namespace AgentUp.Server.Features.Agents.Controllers;

/// <summary>The task an agent is on, and how it says it is done. MCP is the only caller.</summary>
public sealed class TaskWorkController(TaskWorkService work)
{
    public Task<TaskBriefDto?> DescribeAsync(string workspaceId, CancellationToken cancellationToken = default)
        => work.DescribeAsync(workspaceId, cancellationToken);

    public Task<TaskSubmissionDto> SubmitWorkAsync(string workspaceId, string? summary, CancellationToken cancellationToken = default)
        => work.SubmitWorkAsync(workspaceId, summary, cancellationToken);

    public Task<TaskSubmissionDto> SubmitReviewAsync(
        string workspaceId,
        string verdict,
        string summary,
        IReadOnlyList<TaskFindingDto>? findings,
        IReadOnlyList<string>? screenshotArtifactIds,
        CancellationToken cancellationToken = default)
        => work.SubmitReviewAsync(workspaceId, verdict, summary, findings, screenshotArtifactIds, cancellationToken);

    public Task<EpicBriefDto?> DescribeEpicAsync(string workspaceId, CancellationToken cancellationToken = default)
        => work.DescribeEpicAsync(workspaceId, cancellationToken);

    public Task<TaskSubmissionDto> CreateTicketAsync(string workspaceId, string title, string body, CancellationToken cancellationToken = default)
        => work.CreateTicketAsync(workspaceId, title, body, cancellationToken);

    public Task<TaskSubmissionDto> SubmitEpicAssessmentAsync(string workspaceId, string assessment, CancellationToken cancellationToken = default)
        => work.SubmitEpicAssessmentAsync(workspaceId, assessment, cancellationToken);
}
