namespace AgentUp.Desktop.Features.Interface.Models;

/// <summary>One task opened from the Tasks board: an issue, a pull, or an epic and its tickets.</summary>
public sealed record CommandCenterTaskDetail(
    string Title,
    string Meta,
    string Markdown,
    string? Url,
    string Kind,
    IReadOnlyList<CommandCenterEpicTicketLink> Tickets,
    CommandCenterEpicLink? Epic,
    IReadOnlyList<CommandCenterEpicManagerLink> Managers);

/// <summary>One ticket listed on an epic, ready to open as a task or on the host.</summary>
public sealed record CommandCenterEpicTicketLink(
    string Id,
    int Number,
    string Title,
    string Url,
    string State,
    string? AssigneeLogin);

/// <summary>The epic a ticket hangs off, so the ticket sheet can open it.</summary>
public sealed record CommandCenterEpicLink(string Id, int Number, string Title);

/// <summary>One epic manager the epic sheet names, so tapping it opens that team member.</summary>
public sealed record CommandCenterEpicManagerLink(string WorkspaceId, string DisplayName, string Initials);
