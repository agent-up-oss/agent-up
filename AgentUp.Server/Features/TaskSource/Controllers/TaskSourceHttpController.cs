using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.Forge.DTOs;
using AgentUp.Server.Features.TaskSource.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace AgentUp.Server.Features.TaskSource.Controllers;

[ApiController]
[Route("api/task-source")]
public sealed class TaskSourceHttpController(TaskSourceController source) : ControllerBase
{
    [HttpGet]
    public ActionResult<TaskSourceDto> Get() => Ok(source.Describe());

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SaveTaskSourceTokenRequest request, CancellationToken cancellationToken)
    {
        var outcome = await source.SaveAsync(request, cancellationToken);
        return StatusCode(outcome.StatusCode, outcome.Body);
    }

    [HttpDelete]
    public ActionResult<TaskSourceDto> Clear() => Ok(source.Clear(null));

    [HttpDelete("{workspaceId}")]
    public ActionResult<TaskSourceDto> Forget(string workspaceId) => Ok(source.Clear(workspaceId));

    [HttpGet("repositories")]
    public async Task<ActionResult<IReadOnlyList<TaskSourceRepositoryDto>>> Repositories(CancellationToken cancellationToken)
        => Ok(await source.ListRepositoriesAsync(cancellationToken));

    [HttpGet("issues")]
    public async Task<ActionResult<IReadOnlyList<ForgeIssueDto>>> Issues(
        string moduleId,
        string owner,
        string repository,
        CancellationToken cancellationToken)
    {
        var issues = await source.ListIssuesAsync(moduleId, owner, repository, cancellationToken);
        return Ok(issues.Select(Issue));
    }

    [HttpGet("pulls")]
    public async Task<ActionResult<IReadOnlyList<TaskSourcePullDto>>> Pulls(
        string moduleId,
        string owner,
        string repository,
        CancellationToken cancellationToken)
        => Ok(await source.ListPullsAsync(moduleId, owner, repository, cancellationToken));

    /// <summary>The conversation on one issue or pull request of a named repository, oldest first.</summary>
    [HttpGet("comments")]
    public async Task<ActionResult<IReadOnlyList<ForgeCommentDto>>> Comments(
        string moduleId,
        string owner,
        string repository,
        int number,
        CancellationToken cancellationToken)
    {
        var comments = await source.ListCommentsAsync(moduleId, owner, repository, number, cancellationToken);
        return Ok(comments.Select(comment => new ForgeCommentDto(
            comment.Id,
            comment.Author,
            comment.Body,
            comment.CreatedAt,
            comment.Url)));
    }

    [HttpGet("epics")]
    public async Task<ActionResult<IReadOnlyList<ForgeEpic>>> Epics(
        string moduleId,
        string owner,
        string repository,
        CancellationToken cancellationToken)
        => Ok(await source.ListEpicsAsync(moduleId, owner, repository, cancellationToken));

    /// <summary>The issues hanging off one epic of a named repository, open and closed.</summary>
    [HttpGet("epics/{epicNumber}/tickets")]
    public async Task<ActionResult<IReadOnlyList<ForgeIssueDto>>> Tickets(
        int epicNumber,
        string moduleId,
        string owner,
        string repository,
        CancellationToken cancellationToken)
    {
        var tickets = await source.ListEpicTicketsAsync(moduleId, owner, repository, epicNumber, cancellationToken);
        return Ok(tickets.Select(Issue));
    }

    private static ForgeIssueDto Issue(ForgeIssue issue) => new(
        issue.Id,
        issue.Number,
        issue.Title,
        issue.Body,
        issue.CreatedAt,
        issue.UpdatedAt,
        issue.Url,
        issue.AssigneeLogin,
        issue.Labels?.Select(label => new ForgeLabelDto(label.Name, label.Color)).ToArray() ?? [],
        issue.Author,
        issue.Comments,
        issue.State);
}
