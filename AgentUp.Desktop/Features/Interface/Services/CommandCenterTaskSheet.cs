using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.ViewModels;

namespace AgentUp.Desktop.Features.Interface.Services;

/// <summary>
/// The task a row on the repository board stands for, read from what the board already holds. An
/// epic lists its tickets and the epic manager so the sheet can jump to either.
/// </summary>
public static class CommandCenterTaskSheet
{
    public static CommandCenterTaskDetail? Resolve(
        string rowId,
        string repository,
        IReadOnlyList<TaskSourceEpic> epics,
        IReadOnlyList<TaskSourcePull> pulls,
        TaskQueueViewModel? tasks,
        IReadOnlyList<TeamStanding> team,
        IReadOnlyList<TaskSourceMember>? members)
    {
        var queued = tasks?.Tasks ?? [];
        var offered = tasks?.Offered ?? [];
        var openNumbers = queued.Where(task => $"{task.Owner}/{task.Repository}" == repository)
            .Select(task => task.Number)
            .Concat(offered.Select(issue => issue.Number))
            .ToHashSet();
        var managers = Managers(team, members);

        var task = queued.FirstOrDefault(item => item.Id == rowId && $"{item.Owner}/{item.Repository}" == repository);
        if (task is not null)
        {
            var holder = team.FirstOrDefault(standing => standing.WorkspaceId == task.HeldByWorkspaceId)?.DisplayName;
            var stage = task.HeldByWorkspaceId is { Length: > 0 } ? "In progress" : "Queued";
            return Issue(
                $"#{task.Number} · {task.Title}",
                string.Join(" · ", new[] { stage, holder }.Where(part => part is { Length: > 0 })),
                "",
                task.Url,
                task.Number,
                epics);
        }

        var offeredIssue = offered.FirstOrDefault(issue => issue.Id == rowId);
        if (offeredIssue is not null)
        {
            return Issue(
                offeredIssue.IssueLabel,
                string.Join(" · ", new[] { "Open issue", offeredIssue.AssigneeLogin }.Where(part => part is { Length: > 0 })),
                "",
                offeredIssue.Url,
                offeredIssue.Number,
                epics);
        }

        var ticket = epics.SelectMany(epic => epic.Tickets ?? []).FirstOrDefault(item => item.Id == rowId);
        if (ticket is not null)
        {
            var closed = StateOf(ticket, openNumbers.Contains(ticket.Number)) == "closed";
            return Issue(
                $"#{ticket.Number} · {ticket.Title}",
                closed ? "Closed ticket" : string.Join(" · ", new[] { "Open issue", ticket.AssigneeLogin }.Where(part => part is { Length: > 0 })),
                ticket.Body,
                ticket.Url,
                ticket.Number,
                epics);
        }

        var epic = epics.FirstOrDefault(item => item.Id == rowId);
        if (epic is not null)
        {
            return new CommandCenterTaskDetail(
                $"#{epic.Number} · {epic.Title}",
                $"Epic · {epic.ClosedTickets} closed / {epic.OpenTickets} open",
                epic.Body,
                epic.Url,
                "epic",
                TicketLinks(epic.Tickets ?? [], openNumbers),
                null,
                managers);
        }

        var separator = rowId.LastIndexOf(':');
        var pull = separator > 0 ? pulls.FirstOrDefault(item => item.Id == rowId[..separator]) : null;
        if (pull is not null)
        {
            var kind = rowId[(separator + 1)..];
            var review = pull.Reviews.FirstOrDefault(item => item.Kind == kind);
            var standing = review?.Standing == "reviewing" ? "Under review"
                : review?.Standing == "reviewed" ? "Reviewed"
                : "Needs a reviewer";
            return Issue(
                $"#{pull.Number} · {pull.Title}",
                string.Join(" · ", new[] { kind == "pmReviewer" ? "PM review" : "Dev review", standing, review?.Login }.Where(part => part is { Length: > 0 })),
                "",
                pull.Url,
                pull.Number,
                epics);
        }

        return null;
    }

    /// <summary>
    /// The epic managers who can see this repository. Members on the repository who are epic
    /// managers come first; if none of them are, every epic manager on the team is listed so the
    /// epic still names who portions its work.
    /// </summary>
    public static IReadOnlyList<CommandCenterEpicManagerLink> Managers(
        IReadOnlyList<TeamStanding> team,
        IReadOnlyList<TaskSourceMember>? members)
    {
        var managers = team.Where(item => item.Role == TeamRoleKind.EpicManager).ToArray();
        var onRepo = (members ?? [])
            .Where(member => managers.Any(item => item.WorkspaceId == member.WorkspaceId))
            .ToArray();
        return onRepo.Length > 0
            ? onRepo.Select(item => new CommandCenterEpicManagerLink(item.WorkspaceId, item.DisplayName, item.Initials)).ToArray()
            : managers.Select(item => new CommandCenterEpicManagerLink(
                item.WorkspaceId,
                item.DisplayName,
                TaskSourceMember.InitialsFrom(item.DisplayName))).ToArray();
    }

    private static CommandCenterTaskDetail Issue(
        string title,
        string meta,
        string markdown,
        string? url,
        int number,
        IReadOnlyList<TaskSourceEpic> epics)
        => new(
            title,
            meta,
            markdown,
            url,
            "issue",
            [],
            EpicOf(number, epics),
            []);

    private static IReadOnlyList<CommandCenterEpicTicketLink> TicketLinks(
        IReadOnlyList<TaskSourceTicket> tickets,
        HashSet<int> open)
        => tickets
            .Select(ticket => new CommandCenterEpicTicketLink(
                ticket.Id,
                ticket.Number,
                ticket.Title,
                ticket.Url,
                StateOf(ticket, open.Contains(ticket.Number)),
                ticket.AssigneeLogin))
            .OrderBy(ticket => ticket.State == "closed" ? 1 : 0)
            .ThenBy(ticket => ticket.Number)
            .ToArray();

    private static string StateOf(TaskSourceTicket ticket, bool open)
    {
        var named = ticket.State?.ToLowerInvariant();
        if (named == "closed") return "closed";
        if (named == "open") return "open";
        return open ? "open" : "closed";
    }

    private static CommandCenterEpicLink? EpicOf(int number, IReadOnlyList<TaskSourceEpic> epics)
    {
        var epic = epics.FirstOrDefault(item => (item.Tickets ?? []).Any(ticket => ticket.Number == number));
        return epic is null ? null : new CommandCenterEpicLink(epic.Id, epic.Number, epic.Title);
    }
}
