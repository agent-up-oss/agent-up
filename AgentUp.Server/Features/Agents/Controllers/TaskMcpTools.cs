using System.ComponentModel;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Shared.Interfaces;
using ModelContextProtocol.Server;

namespace AgentUp.Server.Features.Agents.Controllers;

/// <summary>
/// The task tools on <c>/mcp/tasks</c>. These are the only writes an agent makes about its task:
/// committing, pushing, opening the proposal, assigning, requesting reviewers and posting the
/// review are the Server's, done on the member's behalf with the member's own credential.
/// </summary>
[McpServerToolType]
public sealed class TaskMcpTools(TaskWorkController work)
{
    [McpServerTool(Name = "get_task", Title = "Read the task you are on")]
    [Description(
        "Read the task you are working on: the issue, its stage, the proposal and revision, every review of the open revision, "
        + "review findings at their file and line, the latest result of each check with a link to its log, the comments, and what to do next. "
        + "Call it first, and again after a revision comes back to you.")]
    public async Task<McpToolResult> GetTask(
        [Description("The workspace you are working in.")]
        string workspaceId,
        CancellationToken cancellationToken = default)
    {
        var task = await work.DescribeAsync(workspaceId, cancellationToken);
        return task is null
            ? new McpToolResult(false, "You hold no task right now.")
            : new McpToolResult(true, $"Issue #{task.Number}: {task.Title} ({task.Stage}). {task.Next}", task);
    }

    [McpServerTool(Name = "submit_work", Title = "Submit your change for review")]
    [Description(
        "Authors only. Call once when the files are changed and the task is done. Agent-Up commits your changes to the task branch, "
        + "pushes it and opens or updates the proposal, then the reviewers are asked. Do not run git commit or git push yourself. "
        + "summary is what you changed and why, in a few sentences; it becomes the commit message and the proposal description.")]
    public async Task<McpToolResult> SubmitWork(
        [Description("The workspace you are working in.")]
        string workspaceId,
        [Description("What you changed and why, in a few sentences.")]
        string summary,
        CancellationToken cancellationToken = default)
    {
        var outcome = await work.SubmitWorkAsync(workspaceId, summary, cancellationToken);
        return new McpToolResult(outcome.Done, outcome.Message, outcome);
    }

    [McpServerTool(Name = "submit_review", Title = "Submit your review")]
    [Description(
        "Reviewers only. Call once with your verdict on the revision you are reviewing; it is posted on the proposal under your account "
        + "and your workspace is stopped. verdict is approve or request_changes. summary is what you checked and what you found. "
        + "findings are problems in the code, each at a file path and line of the change with a comment. "
        + "screenshotArtifactIds are the ids browser_screenshot returned, attached to the review so the author sees what you saw.")]
    public async Task<McpToolResult> SubmitReview(
        [Description("The workspace you are working in.")]
        string workspaceId,
        [Description("approve or request_changes.")]
        string verdict,
        [Description("What you checked and what you found.")]
        string summary,
        [Description("Problems in the code: each a path, a line of the changed file, and a comment.")]
        IReadOnlyList<TaskFindingDto>? findings = null,
        [Description("Screenshot artifact ids from browser_screenshot, at most six.")]
        IReadOnlyList<string>? screenshotArtifactIds = null,
        CancellationToken cancellationToken = default)
    {
        var outcome = await work.SubmitReviewAsync(workspaceId, verdict, summary, findings, screenshotArtifactIds, cancellationToken);
        return new McpToolResult(outcome.Done, outcome.Message, outcome);
    }

    [McpServerTool(Name = "get_epic", Title = "Read the epic you are judging")]
    [Description(
        "Epic managers only. Read the epic you are judging: its description and every ticket hanging off it. "
        + "Call it first after a ticket in the epic lands, then open the running product in the browser.")]
    public async Task<McpToolResult> GetEpic(
        [Description("The workspace you are working in.")]
        string workspaceId,
        CancellationToken cancellationToken = default)
    {
        var epic = await work.DescribeEpicAsync(workspaceId, cancellationToken);
        return epic is null
            ? new McpToolResult(false, "You hold no epic right now.")
            : new McpToolResult(true, $"Epic #{epic.Number}: {epic.Title}. {epic.Next}", epic);
    }

    [McpServerTool(Name = "create_ticket", Title = "Open a follow-up ticket on this epic")]
    [Description(
        "Epic managers only. Open a follow-up ticket on the epic you are judging. Does not end the assessment: "
        + "open every ticket the epic still needs, then call submit_epic_assessment. title is the ticket headline; "
        + "body is what the author should do.")]
    public async Task<McpToolResult> CreateTicket(
        [Description("The workspace you are working in.")]
        string workspaceId,
        [Description("The ticket headline.")]
        string title,
        [Description("What the author should do.")]
        string body = "",
        CancellationToken cancellationToken = default)
    {
        var outcome = await work.CreateTicketAsync(workspaceId, title, body, cancellationToken);
        return new McpToolResult(outcome.Done, outcome.Message, outcome);
    }

    [McpServerTool(Name = "submit_epic_assessment", Title = "Submit your epic assessment")]
    [Description(
        "Epic managers only. Call once when you have judged the epic after a ticket landed. "
        + "assessment is COMPLETE when the epic is fully covered, or MORE_TICKETS when you opened follow-up tickets. "
        + "Your workspace is stopped.")]
    public async Task<McpToolResult> SubmitEpicAssessment(
        [Description("The workspace you are working in.")]
        string workspaceId,
        [Description("COMPLETE or MORE_TICKETS.")]
        string assessment,
        CancellationToken cancellationToken = default)
    {
        var outcome = await work.SubmitEpicAssessmentAsync(workspaceId, assessment, cancellationToken);
        return new McpToolResult(outcome.Done, outcome.Message, outcome);
    }
}
