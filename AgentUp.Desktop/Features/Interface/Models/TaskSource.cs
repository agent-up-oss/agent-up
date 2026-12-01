namespace AgentUp.Desktop.Features.Interface.Models;

/// <summary>
/// One team member, whether a personal access token is stored for them, which host that token
/// talks to, and the origin. The token itself is never here.
/// </summary>
public sealed record TaskSourceIdentity(
    string WorkspaceId,
    string DisplayName,
    string Initials,
    string? ModuleId,
    bool Connected,
    string Detail,
    string? EndpointUrl = null);

/// <summary>The forge connections. The token is never in this document.</summary>
public sealed record TaskSource(IReadOnlyList<TaskSourceIdentity> Identities);

/// <summary>A team member a client can draw as a round banner.</summary>
public sealed record TaskSourceMember(string WorkspaceId, string DisplayName, string Initials)
{
    public static string InitialsFrom(string name)
    {
        var parts = name.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        // The first text element, not the first UTF-16 unit, so a name outside the BMP keeps its letter.
        static string First(string part) => System.Globalization.StringInfo.GetNextTextElement(part).ToUpperInvariant();
        return parts.Length switch
        {
            0 => "",
            1 => First(parts[0]),
            _ => First(parts[0]) + First(parts[1]),
        };
    }
}

/// <summary>A repository any stored token can see, and the team members whose tokens can see it.</summary>
public sealed record TaskSourceRepository(
    string ModuleId,
    string Owner,
    string Name,
    IReadOnlyList<TaskSourceMember>? Members = null);

/// <summary>An open pull request and the review standings the Server inferred from it.</summary>
public sealed record TaskSourcePull(string Id, int Number, string Title, string Url, IReadOnlyList<TaskSourceReview> Reviews);

/// <summary>One issue hanging off an epic, open or already closed.</summary>
public sealed record TaskSourceTicket(
    string Id,
    int Number,
    string Title,
    string Url,
    string Body = "",
    string? AssigneeLogin = null,
    string? State = null,
    string? Author = null,
    int Comments = 0);

/// <summary>An open epic or milestone on the Tasks board's Epics tab.</summary>
public sealed record TaskSourceEpic(
    string Id,
    int Number,
    string Title,
    string Url,
    int OpenTickets,
    int ClosedTickets,
    string Kind = "milestone",
    string Body = "",
    IReadOnlyList<TaskSourceTicket>? Tickets = null);

/// <summary>One kind of review. Standing is waiting, reviewing, or reviewed.</summary>
public sealed record TaskSourceReview(string Kind, string Standing, string? Login, string? Verdict);
